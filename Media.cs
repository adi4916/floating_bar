using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace FloatBar;
public partial class Bar
{
    SpotifyService spotify;
    Session session => spotify?.Current;
    int revision, volumeRevision;
    bool playing;
    GlobalSystemMediaTransportControlsSessionTimelineProperties timeline;
    double rate = 1;
    bool canSeek;

    async Task ConnectMedia()
    {
        spotify = new SpotifyService(Dispatcher);
        spotify.SessionChanged += SessionChanged;
        spotify.TrackChanged += ReadTrack;
        spotify.PlaybackChanged += UpdatePlayback;
        spotify.TimelineChanged += ReadTimeline;
        Closed += (_, _) => { revision++; volumeRevision++; spotify.Dispose(); };
        try { await spotify.ConnectAsync(); }
        catch (Exception e) { Unavailable(e); }
    }

    void SessionChanged()
    {
        revision++;
        volumeRevision++;
        Cover.Background = null;
        Volume.IsEnabled = false;
        Track.Text = "Spotify";
        Artist.Text = "";
        if (session == null) expanded = false;
        UpdatePlayback();
        ReadTrack();
        if (expanded) UpdateVolume();
    }

    void ReadTimeline()
    {
        try { timeline = session?.GetTimelineProperties(); }
        catch (System.Runtime.InteropServices.COMException) { timeline = null; }
        RefreshTimeline();
    }

    void UpdatePlayback()
    {
        try
        {
            var info = session?.GetPlaybackInfo();
            var controls = info?.Controls;
            playing = info?.PlaybackStatus == Status.Playing;
            rate = info?.PlaybackRate ?? 1;
            canSeek = controls?.IsPlaybackPositionEnabled == true;
            ReadTimeline();
            Previous.IsEnabled = controls?.IsPreviousEnabled == true;
            Next.IsEnabled = controls?.IsNextEnabled == true;
            PlayIcon.Data = System.Windows.Media.Geometry.Parse(playing ?
                "M0,0 H8 V28 H0 Z M15,0 H23 V28 H15 Z" : "M0,0 L23,14 L0,28 Z");
            System.Windows.Automation.AutomationProperties.SetName(PlayPause, playing ? "Pause" : "Play");
            PlayPause.IsEnabled = controls != null && (controls.IsPlayPauseToggleEnabled ||
                (playing ? controls.IsPauseEnabled : controls.IsPlayEnabled));
            UpdateMini();
        }
        catch (Exception e) { Unavailable(e); }
    }

    void UpdateMini()
    {

        LayoutIsland();
        RefreshTimeline();
    }

    void RefreshTimeline()
    {
        if (!expanded || session == null) return;

        try
        {
            var t = timeline;
            if (t == null) { Timeline.Visibility = Visibility.Hidden; return; }
            double duration = (t.EndTime - t.StartTime).TotalSeconds;
            if (duration <= 0) { Timeline.Visibility = Visibility.Hidden; return; }
            double at = (t.Position - t.StartTime).TotalSeconds;
            double age = (DateTimeOffset.UtcNow - t.LastUpdatedTime).TotalSeconds;
            if (playing && age > 0 && t.LastUpdatedTime > DateTimeOffset.UnixEpoch)
                at += age * rate;
            at = Math.Clamp(at, 0, duration);
            static string Stamp(double seconds) => $"{(int)seconds / 60}:{(int)seconds % 60:00}";
            CurrentTime.Text = Stamp(at);
            Remaining.Text = "−" + Stamp(duration - at);
            Seek.Maximum = duration;
            Seek.IsEnabled = canSeek && t.MaxSeekTime > t.MinSeekTime;
            if (!Seek.IsMouseCaptureWithin && !(Seek.IsMouseOver && System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed)) Seek.Value = at;
            Timeline.Visibility = Visibility.Visible;
        }
        catch (Exception) { /* Live streams may have no usable timeline. */ }
    }

    async void ReadTrack()
    {
        if (session == null) return;
        int id = ++revision;
        Track.Text = "Spotify";
        Artist.Text = "";
        try
        {
            var details = await session.TryGetMediaPropertiesAsync();
            if (id != revision) return;
            Track.Text = string.IsNullOrWhiteSpace(details?.Title) ? "Spotify" : details.Title;
            Artist.Text = details?.Artist ?? "";
            UpdateMini();
            Cover.Background = null;
            if (details?.Thumbnail == null) return;
            using var stream = await details.Thumbnail.OpenReadAsync();
            if (id != revision || stream.Size > 8388608) return;
            using var data = stream.AsStreamForRead();
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 120;
            image.StreamSource = data;
            image.EndInit();
            image.Freeze();
            Cover.Background = new System.Windows.Media.ImageBrush(image) { Stretch = System.Windows.Media.Stretch.UniformToFill };
        }
        catch (Exception e)
        {
            if (id != revision) return;
            Cover.Background = null;
            Track.ToolTip = e.Message;
            UpdateMini();
        }
    }

    async void MediaClick(object sender, RoutedEventArgs args)
    {
        var target = session;
        if (target == null) return;
        Transport.IsEnabled = false;
        try
        {
            bool ok;
            if (sender == Previous) ok = await target.TrySkipPreviousAsync();
            else if (sender == Next) ok = await target.TrySkipNextAsync();
            else if (target.GetPlaybackInfo().Controls.IsPlayPauseToggleEnabled)
                ok = await target.TryTogglePlayPauseAsync();
            else if (playing) ok = await target.TryPauseAsync();
            else ok = await target.TryPlayAsync();
            if (!ok && session == target) Transport.ToolTip = "Spotify declined this control";
            UpdatePlayback();
        }
        catch (Exception e) { Transport.ToolTip = e.Message; }
        finally { Transport.IsEnabled = true; }
    }

    async void UpdateVolume(float? requested = null)
    {
        int id = ++volumeRevision;
        Volume.IsEnabled = false;
        try
        {
            var level = await Task.Run(() => SpotifyVolume.Access(requested));
            if (id != volumeRevision) return;
            Volume.IsEnabled = level.HasValue;
            if (level.HasValue) Volume.Value = level.Value;
        }
        catch (Exception e) { if (id == volumeRevision) Volume.ToolTip = e.Message; }
    }

    void SliderKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key is System.Windows.Input.Key.Left or System.Windows.Input.Key.Right
            or System.Windows.Input.Key.Up or System.Windows.Input.Key.Down
            or System.Windows.Input.Key.Home or System.Windows.Input.Key.End
            or System.Windows.Input.Key.PageUp or System.Windows.Input.Key.PageDown) CommitSlider(sender, e);
    }

    async void CommitSlider(object sender, RoutedEventArgs args)
    {
        if (!expanded || session == null) return;
        if (sender == Volume)
        {
            if (Volume.IsEnabled) UpdateVolume((float)Volume.Value);
            return;
        }
        var target = session;
        var t = timeline;
        if (!Seek.IsEnabled || t == null) return;
        try
        {
            long ticks = (t.StartTime + TimeSpan.FromSeconds(Seek.Value)).Ticks;
            bool ok = await target.TryChangePlaybackPositionAsync(Math.Clamp(ticks, t.MinSeekTime.Ticks, t.MaxSeekTime.Ticks));
            if (target != session) return;
            Seek.ToolTip = ok ? "Playback position" : "Spotify declined the seek request";
            ReadTimeline();
        }
        catch (Exception e) { Seek.ToolTip = e.Message; }
    }

    void Unavailable(Exception e)
    {
        Previous.IsEnabled = Next.IsEnabled = PlayPause.IsEnabled = playing = false;
        Track.Text = "Media unavailable";
        Artist.Text = "Restart FloatBar to reconnect";
        Artist.ToolTip = e.Message;
        Cover.Background = null;
        UpdateMini();
    }
}



