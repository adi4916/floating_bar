using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace FloatBar;

internal sealed class SpotifyService(Dispatcher dispatcher) : IDisposable
{
    Manager manager;
    bool disposed;
    internal Session Current { get; private set; }
    internal event Action SessionChanged, TrackChanged, PlaybackChanged, TimelineChanged;

    internal static bool IsSpotify(string id) =>
        string.Equals(id, "Spotify.exe", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(id, "Spotify", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(id, "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", StringComparison.OrdinalIgnoreCase) ||
        (id != null && System.IO.Path.IsPathFullyQualified(id) &&
         string.Equals(System.IO.Path.GetFileName(id), "Spotify.exe", StringComparison.OrdinalIgnoreCase));

    internal async Task ConnectAsync()
    {
        var result = await Manager.RequestAsync();
        if (disposed) return;
        manager = result;
        manager.SessionsChanged += SessionsChanged;
        Select();
    }

    void Select()
    {
        if (disposed) return;
        Session selected;
        try { selected = manager.GetSessions().FirstOrDefault(s => IsSpotify(s.SourceAppUserModelId)); }
        catch (System.Runtime.InteropServices.COMException) { selected = null; }
        if (selected == Current) return;
        Detach();
        Current = selected;
        if (Current != null)
        {
            Current.MediaPropertiesChanged += Metadata;
            Current.PlaybackInfoChanged += Playback;
            Current.TimelinePropertiesChanged += Timeline;
        }
        SessionChanged?.Invoke();
    }

    void SessionsChanged(Manager sender, SessionsChangedEventArgs args) => dispatcher.InvokeAsync(Select);
    void Notify(Session sender, Action handler) => dispatcher.InvokeAsync(() =>
    {
        if (!disposed && sender == Current) handler?.Invoke();
    });
    void Metadata(Session sender, MediaPropertiesChangedEventArgs args) => Notify(sender, TrackChanged);
    void Playback(Session sender, PlaybackInfoChangedEventArgs args) => Notify(sender, PlaybackChanged);
    void Timeline(Session sender, TimelinePropertiesChangedEventArgs args) => Notify(sender, TimelineChanged);

    void Detach()
    {
        if (Current == null) return;
        Current.MediaPropertiesChanged -= Metadata;
        Current.PlaybackInfoChanged -= Playback;
        Current.TimelinePropertiesChanged -= Timeline;
        Current = null;
    }

    public void Dispose()
    {
        disposed = true;
        if (manager != null) manager.SessionsChanged -= SessionsChanged;
        Detach();
    }
}
