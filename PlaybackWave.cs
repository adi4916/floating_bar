using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FloatBar;

public sealed class PlaybackWave : FrameworkElement
{
    static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(
        "Phase", typeof(double), typeof(PlaybackWave),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    bool playing, animating;

    public PlaybackWave() => Unloaded += (_, _) => SetPlaying(false);

    public void SetPlaying(bool active, bool allowReducedMotion = false)
    {
        bool animate = active && (allowReducedMotion || SystemParameters.ClientAreaAnimation);
        if (active == playing && animate == animating) return;
        playing = active;
        animating = animate;
        DoubleAnimation loop = null;
        if (animate)
        {
            loop = new DoubleAnimation(0, Math.Tau, TimeSpan.FromSeconds(1.1))
            {
                RepeatBehavior = RepeatBehavior.Forever
            };
            Timeline.SetDesiredFrameRate(loop, 30);
        }
        BeginAnimation(PhaseProperty, loop);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        const int bars = 7;
        double step = ActualWidth / bars;
        double phase = (double)GetValue(PhaseProperty);
        for (int i = 0; i < bars; i++)
        {
            double crest = (1 + Math.Cos(phase - i * Math.Tau / bars)) / 2;
            double height = playing ? 4 + crest * Math.Max(0, ActualHeight - 4) : 3;
            var rect = new Rect((i + 0.5) * step - 1.3, (ActualHeight - height) / 2, 2.6, height);
            dc.DrawRoundedRectangle(Brushes.White, null, rect, 1.3, 1.3);
        }
    }
}

