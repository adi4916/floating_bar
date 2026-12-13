using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace FloatBar;

public partial class Bar : Window
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer brands = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly DispatcherTimer voiceCheck = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly RectangleGeometry clip = new();
    VoiceInfo voice = new(false, null, null);
    bool expanded, manualVoice, discordBrand, closed, readingVoice, sendingVoice, played;
    string voiceFeedback;
    int voiceRevision;
    IslandState? state;
    enum IslandState { Idle, SpotifyCompact, SpotifyExpanded, Discord }

    public Bar()
    {
        InitializeComponent();
        Width = Math.Max(284, Math.Max(IdleSize.Width, Math.Max(CompactSize.Width, ExpandedSize.Width))) + 20;
        Height = Math.Max(IdleSize.Height, Math.Max(CompactSize.Height, ExpandedSize.Height)) + 10;
        Rect area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + 8;
        Layers.Clip = clip;
        Pill.SizeChanged += (_, _) =>
        {
            double radius = Math.Min(Pill.ActualHeight / 2, 32);
            Pill.CornerRadius = new CornerRadius(radius);
            clip.Rect = new Rect(0, 0, Pill.ActualWidth, Pill.ActualHeight);
            clip.RadiusX = clip.RadiusY = radius;
        };
        timer.Tick += (_, _) => RefreshTimeline();
        brands.Tick += (_, _) => RotateBrand();
        voiceCheck.Tick += async (_, _) => await RefreshVoice();
        InitializeInteractions();
        LayoutIsland();
        Loaded += async (_, _) =>
        {
            voiceCheck.Start();
            await Task.WhenAll(RefreshVoice(), ConnectMedia());
        };
        Closed += (_, _) => { closed = true; timer.Stop(); brands.Stop(); voiceCheck.Stop(); inactivity.Stop(); Wave.SetPlaying(false); };
    }

    Size IdleSize => (Size)FindResource("IdleSize");
    Size CompactSize => (Size)FindResource("CompactSize");
    Size ExpandedSize => (Size)FindResource("ExpandedSize");

    void LayoutIsland()
    {
        if (session == null) played = false;
        if (playing) played = true;
        var next = manualVoice || (voice.Connected && !playing && !expanded) ? IslandState.Discord :
            expanded ? IslandState.SpotifyExpanded : playing || played ? IslandState.SpotifyCompact : IslandState.Idle;
        bool idle = next == IslandState.Idle, player = next == IslandState.SpotifyExpanded;
        bool compact = next == IslandState.SpotifyCompact, call = next == IslandState.Discord;
        timer.IsEnabled = player && playing;
        brands.IsEnabled = idle;
        VoiceLink.Visibility = compact && voice.Connected ? Visibility.Visible : Visibility.Collapsed;
        CompactCover.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        Wave.Margin = new Thickness(0, 0, voice.Connected ? 42 : 14, 0);
        Wave.SetPlaying(compact && playing, AllowWaveMotion.IsChecked);
        Tween(AlbumBackdrop, OpacityProperty, compact || player ? 0.26 : 0, 260);
        if (next == state) return;
        bool first = state == null;
        state = next;
        UpdatePillOpacity();
        var size = call ? new Size(284,52) : player ? ExpandedSize : compact ? CompactSize : IdleSize;
        int duration = first ? 0 : player ? 350 : 290;
        Tween(Pill, WidthProperty, size.Width, duration);
        Tween(Pill, HeightProperty, size.Height, duration);
        Fade(Idle, idle, first);
        Fade(Player, player, first);
        Fade(VoicePanel, call, first);
        Compact.Visibility = Visibility.Visible;
        Compact.IsHitTestVisible = Compact.Focusable = idle || compact;
        Mini.Visibility = Visibility.Visible;
        Tween(Mini, OpacityProperty, compact ? 1 : 0, first ? 0 : 160);
    }

    void Fade(FrameworkElement layer, bool visible, bool first)
    {
        layer.IsHitTestVisible = visible && layer != Idle;
        layer.IsEnabled = visible;
        Tween(layer, OpacityProperty, visible ? 1 : 0, first ? 0 : visible ? 260 : 125);
    }

    static void Tween(FrameworkElement element, DependencyProperty property, double target, int milliseconds)
    {
        if ((double)element.GetAnimationBaseValue(property) == target) return;
        double from = (double)element.GetValue(property);
        element.BeginAnimation(property, null);
        element.SetValue(property, target);
        if (milliseconds == 0 || !SystemParameters.ClientAreaAnimation || from == target) return;
        element.BeginAnimation(property, new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop
        });
    }

    void WaveMotionChanged(object sender, RoutedEventArgs e) => LayoutIsland();

    void RotateBrand()
    {
        if (Mouse.LeftButton == MouseButtonState.Pressed && Pill.IsMouseOver) return;
        discordBrand = !discordBrand;
        Tween(SpotifyBrand, OpacityProperty, discordBrand ? 0 : 1, 420);
        Tween(DiscordBrand, OpacityProperty, discordBrand ? 1 : 0, 420);
    }

    async Task RefreshVoice()
    {
        if (closed || readingVoice || sendingVoice) return;
        int revision = voiceRevision;
        readingVoice = true;
        try
        {
            VoiceInfo result;
            try { result = await Task.Run(DiscordVoice.Read); }
            catch (Exception ex) when (ex is System.Windows.Automation.ElementNotAvailableException or
                System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
            { result = new VoiceInfo(false, null, null); }
            if (closed || sendingVoice || revision != voiceRevision) return;
            if (voice.Connected && !result.Connected) manualVoice = false;
            if (result != voice) voiceFeedback = null;
            if (result.Connected && Environment.TickCount64 < preferVoiceUntil)
            {
                manualVoice = true;
                expanded = false;
                preferVoiceUntil = 0;
            }
            voice = result;
            RenderVoice();
            LayoutIsland();
        }
        finally { readingVoice = false; }
    }

    void RenderVoice()
    {
        VoiceTitle.Text = string.IsNullOrWhiteSpace(voice.Name) ? "Discord voice" : voice.Name;
        string status = voice.Muted switch
        {
            true => "Microphone muted",
            false => "Microphone active",
            null => voice.Connected ? "Voice connected" : "Discord shortcuts"
        };
        VoiceDetail.Text = voiceFeedback ?? status;
        VoiceDetail.ToolTip = VoiceDetail.Text;
        bool? muted = voiceFeedback == null ? voice.Muted : null;
        MicIcon.Stroke = muted switch { true => Brushes.Salmon, false => Brushes.LightGreen, null => Brushes.White };
        VoiceDetail.Foreground = MicIcon.Stroke;
        Tween(MutedSlash, OpacityProperty, muted == true ? 1 : 0, 100);
    }

    async Task VoiceCommand(VoiceAction action)
    {
        if (sendingVoice) return;
        voiceRevision++;
        sendingVoice = true;
        bool mute = action == VoiceAction.ToggleMute;
        voiceFeedback = mute ? "Changing microphone…" : "Disconnecting…";
        RenderVoice();
        try
        {
            if (mute)
            {
                var result = await Task.Run(DiscordVoice.ToggleMuteAsync);
                voiceFeedback = result.Feedback;
                voice = voice with { Muted = result.Muted };
            }
            else voiceFeedback = await Task.Run(DiscordVoice.Disconnect);
        }
        catch (Exception) { voiceFeedback = "Check Discord and your keybinds"; }
        finally { sendingVoice = false; }
        if (closed) return;
        RenderVoice();
        if (!mute) await RefreshVoice();
    }

    async void MuteClick(object sender, RoutedEventArgs e) => await VoiceCommand(VoiceAction.ToggleMute);
    async void EndClick(object sender, RoutedEventArgs e) => await VoiceCommand(VoiceAction.Disconnect);

    void OpenVoice(object sender, RoutedEventArgs e)
    {
        manualVoice = true;
        expanded = false;
        voiceFeedback = null;
        RenderVoice();
        LayoutIsland();
    }

    void EditBindings(object sender, RoutedEventArgs e)
    {
        try
        {
            DiscordVoice.CreateConfig();
            var editor = new ProcessStartInfo("notepad.exe") { UseShellExecute = false };
            editor.ArgumentList.Add(DiscordVoice.ConfigPath);
            Process.Start(editor)?.Dispose();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Discord keybinds"); }
    }

    void DismissVoice(object sender, RoutedEventArgs e)
    {
        manualVoice = false;
        preferVoiceUntil = 0;
        SetOpen(session != null && !playing && voice.Connected);
    }

    void SetOpen(bool open)
    {
        expanded = open && session != null;
        if (expanded) UpdateVolume();
        LayoutIsland();
        RefreshTimeline();
    }

    void Toggle(object sender, RoutedEventArgs e)
    {
        if (state != IslandState.Idle) SetOpen(!expanded);
        else if (discordBrand) OpenDiscord(sender, e);
        else OpenSpotify(sender, e);
    }
    void CollapseBar(object sender, EventArgs e) => SetOpen(false);
    void ExitClick(object sender, RoutedEventArgs e) => Close();
    void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { manualVoice = false; SetOpen(false); }
    }
}




