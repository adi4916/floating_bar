using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace FloatBar;

public partial class Bar
{
    const int HorizontalWheel = 0x020E;
    int scrollDistance;
    long lastScroll;
    bool switchedDuringScroll;
    TouchDevice firstFinger, secondFinger;
    Point touchStart;
    bool touchSwitched;

    bool CanSwitchActivities => playing && voice.Connected && !closed;

    void InitializeSwipes()
    {
        SourceInitialized += (_, _) =>
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source.AddHook(HandleHorizontalScroll);
            Closed += (_, _) => source.RemoveHook(HandleHorizontalScroll);
        };
        Pill.PreviewTouchDown += StartSwipe;
        Pill.PreviewTouchMove += MoveSwipe;
        Pill.PreviewTouchUp += EndSwipe;
        Pill.LostTouchCapture += (_, e) =>
        {
            if (e.OriginalSource == Pill && (e.TouchDevice == firstFinger || e.TouchDevice == secondFinger))
                ReleaseSwipe();
        };
    }

    IntPtr HandleHorizontalScroll(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != HorizontalWheel || !CanSwitchActivities || Mouse.Captured != null) return IntPtr.Zero;
        long coords = lParam.ToInt64();
        var point = Pill.PointFromScreen(new Point((short)coords, (short)(coords >> 16)));
        if (!clip.FillContains(point)) return IntPtr.Zero;

        // Precision touchpads deliver small wheel deltas, including inertia after fingers lift.
        int delta = (short)(wParam.ToInt64() >> 16);
        if (delta == 0) return IntPtr.Zero;
        handled = true;
        AccumulateScroll(delta, Environment.TickCount64);
        return IntPtr.Zero;
    }

    void AccumulateScroll(int delta, long now)
    {
        if (now - lastScroll > 200)
        {
            scrollDistance = 0;
            switchedDuringScroll = false;
        }
        lastScroll = now;
        if (switchedDuringScroll) return;
        scrollDistance += delta;
        if (Math.Abs(scrollDistance) < 60) return;
        // Natural scrolling moves the viewport right as the fingers travel left.
        bool left = (scrollDistance > 0) != ReverseSwipe.IsChecked;
        switchedDuringScroll = SwitchActivity(left);
    }

    bool SwitchActivity(bool left)
    {
        if (!CanSwitchActivities || left == (state == IslandState.Discord)) return false;
        preferVoiceUntil = 0;
        manualVoice = left;
        expanded = false;
        WakeIsland();
        LayoutIsland();
        return true;
    }

    void StartSwipe(object sender, TouchEventArgs e)
    {
        if (!CanSwitchActivities || secondFinger != null) return;
        if (firstFinger == null || !firstFinger.IsActive)
        {
            firstFinger = e.TouchDevice;
            return;
        }
        if (firstFinger == e.TouchDevice) return;
        secondFinger = e.TouchDevice;
        dragOrigin = null;
        e.Handled = true;
        if (!firstFinger.Capture(Pill) || !secondFinger.Capture(Pill))
        {
            ReleaseSwipe();
            return;
        }
        touchStart = TouchCenter();
    }

    Point TouchCenter()
    {
        var a = firstFinger.GetTouchPoint(this).Position;
        var b = secondFinger.GetTouchPoint(this).Position;
        return new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
    }

    void MoveSwipe(object sender, TouchEventArgs e)
    {
        if (secondFinger == null) return;
        e.Handled = true;
        if (touchSwitched) return;
        var movement = TouchCenter() - touchStart;
        if (Math.Abs(movement.X) >= 24 && Math.Abs(movement.X) > Math.Abs(movement.Y) * 1.5)
            touchSwitched = SwitchActivity(movement.X < 0);
    }

    void EndSwipe(object sender, TouchEventArgs e)
    {
        if (e.TouchDevice != firstFinger && e.TouchDevice != secondFinger) return;
        if (secondFinger != null) e.Handled = true;
        ReleaseSwipe();
    }

    void ReleaseSwipe()
    {
        var a = firstFinger;
        var b = secondFinger;
        firstFinger = secondFinger = null;
        touchSwitched = false;
        if (a?.Captured == Pill) a.Capture(null);
        if (b?.Captured == Pill) b.Capture(null);
    }
}
