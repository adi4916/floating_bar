using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Input;

namespace FloatBar;

internal record VoiceInfo(bool Connected, string Name, bool? Muted);
internal enum VoiceAction { ToggleMute, Disconnect }

internal static class DiscordVoice
{
    internal static readonly string ConfigPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FloatBar", "discord-keybinds.json");
    internal record Bindings(string ToggleMute = "", string Disconnect = "");

    internal static void CreateConfig()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
        if (!File.Exists(ConfigPath))
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(new Bindings(), new JsonSerializerOptions { WriteIndented = true }));
    }

    static AutomationElement Button(AutomationElement root, params string[] names)
    {
        var name = names.Select(n => (Condition)new PropertyCondition(AutomationElement.NameProperty, n,
            PropertyConditionFlags.IgnoreCase)).ToArray();
        return root.FindFirst(TreeScope.Descendants, new AndCondition(
            new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.CheckBox)),
            new PropertyCondition(AutomationElement.IsEnabledProperty, true),
            name.Length == 1 ? name[0] : new OrCondition(name)));
    }

    // Scope name lookup to the connection panel. Discord's window title can describe an unrelated chat.
    static string ChannelName(AutomationElement disconnect)
    {
        var panel = disconnect;
        for (int i = 0; i < 5; i++)
        {
            panel = TreeWalker.ControlViewWalker.GetParent(panel);
            if (panel == null || panel.Current.ControlType == ControlType.Document) break;
            var connected = panel.FindFirst(TreeScope.Descendants, new PropertyCondition(
                AutomationElement.NameProperty, "Voice Connected", PropertyConditionFlags.IgnoreCase));
            if (connected == null) continue;
            var links = panel.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink));
            if (links.Count == 1) return links[0].Current.Name;
            var sibling = TreeWalker.ControlViewWalker.GetNextSibling(connected);
            if (sibling != null && (sibling.Current.ControlType == ControlType.Text ||
                sibling.Current.ControlType == ControlType.Hyperlink)) return sibling.Current.Name;
            break;
        }
        return null;
    }

    static (VoiceInfo Voice, AutomationElement Control) Inspect(VoiceAction? action)
    {
        var processes = Process.GetProcessesByName("Discord");
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    if (process.MainWindowHandle == IntPtr.Zero) continue;
                    var root = AutomationElement.FromHandle(process.MainWindowHandle);
                    var leave = Button(root, "Disconnect", "Disconnect (call)", "Leave Call", "End Call");
                    if (leave == null) continue;
                    var mic = Button(root, "Mute", "Unmute", "Mute microphone", "Unmute microphone");
                    string name = action == null ? ChannelName(leave) : null;
                    return (new VoiceInfo(true, name, ReadMute(mic)), action == VoiceAction.Disconnect ? leave : mic);
                }
                catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException or System.ComponentModel.Win32Exception) { }
            }
        }
        finally { foreach (var process in processes) process.Dispose(); }
        return (new VoiceInfo(false, null, null), null);
    }

    internal static VoiceInfo Read() => Inspect(null).Voice;

    static bool? ReadMute(AutomationElement mic)
    {
        if (mic == null) return null;
        if (mic.TryGetCurrentPattern(TogglePattern.Pattern, out var pattern))
        {
            var state = ((TogglePattern)pattern).Current.ToggleState;
            return state == ToggleState.Indeterminate ? null : state == ToggleState.On;
        }
        return mic.Current.Name.ToLowerInvariant() switch
        {
            "unmute" or "unmute microphone" => true,
            "mute" or "mute microphone" => false,
            _ => null
        };
    }

    internal static async System.Threading.Tasks.Task<(string Feedback, bool? Muted)> ToggleMuteAsync()
    {
        var (before, mic) = Inspect(VoiceAction.ToggleMute);
        var feedback = Perform(VoiceAction.ToggleMute, mic);
        if (feedback != null) return (feedback, null);

        // Discord updates the accessibility tree after Invoke returns. Only send the command once.
        foreach (int delay in new[] { 30, 50, 80, 120, 180, 260 })
        {
            await System.Threading.Tasks.Task.Delay(delay);
            try
            {
                if (mic == null) mic = Inspect(VoiceAction.ToggleMute).Control;
                var muted = ReadMute(mic);
                if (muted.HasValue && muted != before.Muted) return (null, muted);
                if (delay >= 120) mic = null;
            }
            catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException)
            {
                mic = null;
            }
        }
        return ("Mute change unconfirmed", null);
    }

    internal static string Disconnect() => Perform(VoiceAction.Disconnect, Inspect(VoiceAction.Disconnect).Control);

    static string Perform(VoiceAction action, AutomationElement control)
    {
        if (control != null)
        {
            if (control.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke))
            {
                ((InvokePattern)invoke).Invoke();
                return null;
            }
            if (action == VoiceAction.ToggleMute && control.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle))
            {
                ((TogglePattern)toggle).Toggle();
                return null;
            }
        }
        var clients = Process.GetProcessesByName("Discord");
        foreach (var client in clients) client.Dispose();
        if (clients.Length == 0) return "Open Discord desktop";
        CreateConfig();
        var bindings = JsonSerializer.Deserialize<Bindings>(File.ReadAllText(ConfigPath));
        string chord = action == VoiceAction.ToggleMute ? bindings?.ToggleMute : bindings?.Disconnect;
        if (string.IsNullOrWhiteSpace(chord))
            return action == VoiceAction.Disconnect ? "Disconnect control unavailable" : "Set a matching Discord mute keybind";
        if (new KeyGestureConverter().ConvertFromInvariantString(chord) is not KeyGesture gesture ||
            gesture.Modifiers == ModifierKeys.None || gesture.Modifiers.HasFlag(ModifierKeys.Windows))
            return "Use a Ctrl, Alt or Shift key combination";
        var keys = new System.Collections.Generic.List<ushort>();
        if (gesture.Modifiers.HasFlag(ModifierKeys.Control)) keys.Add(0x11);
        if (gesture.Modifiers.HasFlag(ModifierKeys.Alt)) keys.Add(0x12);
        if (gesture.Modifiers.HasFlag(ModifierKeys.Shift)) keys.Add(0x10);
        keys.Add((ushort)KeyInterop.VirtualKeyFromKey(gesture.Key));
        if (keys.Any(k => GetAsyncKeyState(k) < 0)) return "Release the shortcut keys and retry";
        var input = keys.Select(k => Input.Key(k, false)).Concat(keys.AsEnumerable().Reverse().Select(k => Input.Key(k, true))).ToArray();
        return SendInput((uint)input.Length, input, Marshal.SizeOf<Input>()) == input.Length
            ? "Discord shortcut sent" : "Shortcut unavailable";
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Input
    {
        public uint Type;
        public Payload Data;
        public static Input Key(ushort key, bool up) => new() { Type = 1, Data = new Payload { Keyboard = new Keyboard { VirtualKey = key, Flags = up ? 2u : 0u } } };
    }
    [StructLayout(LayoutKind.Explicit)]
    struct Payload
    {
        [FieldOffset(0)] public Keyboard Keyboard;
        [FieldOffset(0)] public Mouse Mouse;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Keyboard { public ushort VirtualKey, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Mouse { public int X,Y; public uint Data, Flags, Time; public UIntPtr Extra; }
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
}

