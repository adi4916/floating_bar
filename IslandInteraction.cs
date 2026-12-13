using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace FloatBar;

public partial class Bar
{
    readonly DispatcherTimer inactivity = new() { Interval = TimeSpan.FromSeconds(20) };
    bool inactive;
    Point? dragOrigin;
    long preferVoiceUntil;

    void InitializeInteractions()
    {
        InitializeSwipes();
        inactivity.Tick += (_, _) =>
        {
            inactivity.Stop();
            inactive = true;
            UpdatePillOpacity();
        };
        Loaded += (_, _) => WakeIsland();
        Pill.MouseEnter += (_, _) => WakeIsland();
        Pill.PreviewMouseMove += MovePointer;
        Pill.PreviewMouseDown += (_, _) => WakeIsland();
        Pill.PreviewMouseWheel += (_, _) => WakeIsland();
        PreviewKeyDown += (_, _) => WakeIsland();
        Pill.PreviewMouseLeftButtonDown += (_, e) =>
        {
            dragOrigin = CanDrag(e.OriginalSource as DependencyObject) ? e.GetPosition(this) : null;
        };
        PreviewMouseLeftButtonUp += (_, _) => dragOrigin = null;
        Pill.ContextMenu.Opened += (_, _) => { WakeIsland(); inactivity.Stop(); };
        Pill.ContextMenu.Closed += (_, _) => WakeIsland();
    }

    void UpdatePillOpacity()
    {
        double opacity = state == IslandState.Discord ? 0.2 : inactive ? 0.5 : 1;
        Tween(Pill, OpacityProperty, opacity, 200);
    }

    void WakeIsland()
    {
        if (closed) return;
        inactivity.Stop();
        inactive = false;
        UpdatePillOpacity();
        inactivity.Start();
    }

    bool CanDrag(DependencyObject target)
    {
        while (target is Visual && target != Pill)
        {
            if (target is Slider) return false;
            if (target is Button) return target == Compact || target == CompactCover || target == SongHeader || target == CallTitle;
            target = VisualTreeHelper.GetParent(target);
        }
        return target == Pill;
    }

    void MovePointer(object sender, MouseEventArgs e)
    {
        WakeIsland();
        if (e.LeftButton != MouseButtonState.Pressed) { dragOrigin = null; return; }
        if (dragOrigin is not Point start) return;
        var delta = e.GetPosition(this) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        dragOrigin = null;
        Mouse.Capture(null);
        e.Handled = true;
        if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove();
        WakeIsland();
    }

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr handle, int command);

    bool OpenDesktop(string app, string protocol)
    {
        var clients = Process.GetProcessesByName(app);
        try
        {
            foreach (var process in clients)
            {
                var handle = process.MainWindowHandle;
                if (handle == IntPtr.Zero) continue;
                if (IsIconic(handle)) ShowWindowAsync(handle, 9);
                if (SetForegroundWindow(handle)) return true;
            }
        }
        catch (InvalidOperationException) { /* A desktop client can restart during activation. */ }
        finally { foreach (var process in clients) process.Dispose(); }

        try
        {
            Process.Start(new ProcessStartInfo(protocol) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Win32Exception)
        {
            MessageBox.Show(this, $"Windows could not open {app}. Check that its desktop app is installed.", "FloatBar");
            return false;
        }
    }

    void OpenSpotify(object sender, RoutedEventArgs e) => OpenDesktop("Spotify", "spotify:");

    async void OpenDiscord(object sender, RoutedEventArgs e)
    {
        if (!OpenDesktop("Discord", "discord://-/")) return;
        preferVoiceUntil = Environment.TickCount64 + 15000;
        manualVoice = voice.Connected;
        SetOpen(false);
        await RefreshVoice();
    }
}

