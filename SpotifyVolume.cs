using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace FloatBar;

internal static class SpotifyVolume
{
    // Spotify may render on an output other than the default Windows device.
    static void VisitSessions(Action<AudioSessionControl> visit)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            using (device)
            {
                var sessions = device.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    using var audio = sessions[i];
                    try
                    {
                        int pid = (int)audio.GetProcessID;
                        if (pid <= 0) continue;
                        using var owner = Process.GetProcessById(pid);
                        if (string.Equals(owner.ProcessName, "Spotify", StringComparison.OrdinalIgnoreCase))
                            visit(audio);
                    }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or COMException)
                    { /* Sessions may end during enumeration. */ }
                }
            }
        }
        catch (COMException) { /* Output device disconnected. */ }
    }

    internal static float? Access(float? requested = null)
    {
        float? result = null;
        VisitSessions(audio =>
        {
            var volume = audio.SimpleAudioVolume;
            if (volume == null) return;
            if (requested.HasValue) volume.Volume = requested.Value;
            result ??= volume.Volume;
        });
        return result;
    }
}

