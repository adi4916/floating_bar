# FloatBar

FloatBar is a movable, always-on-top Windows overlay for controlling Spotify and Discord while gaming. Built with C#, WPF, and .NET 10.

- View album art and playback progress, skip tracks, seek, and adjust Spotify volume.
- Mute or unmute your microphone and leave Discord calls.
- Swipe left with two fingers over the bar for Discord and right for Spotify when both are active.

## Run locally

On Windows 10 version 1809 or later, install the .NET 10 SDK and run this command in the project folder.

```powershell
dotnet run
```

Use the Spotify and Discord desktop apps. Discord controls depend on the accessibility labels exposed by the client. If needed, right-click the bar and choose **Edit Discord keybinds** to match your Discord shortcuts.
