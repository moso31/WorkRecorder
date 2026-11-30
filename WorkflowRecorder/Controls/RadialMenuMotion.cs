using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WorkflowRecorder.Services;

namespace WorkflowRecorder.Controls;

internal sealed class RadialMenuMotion
{
    private static readonly BackEase LandingEase = new() { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 };
    private static readonly CubicEase FadeEase = new() { EasingMode = EasingMode.EaseOut };
    private readonly Dictionary<int, ParallelTimeline> _levelTimelines = [];
    private TimeSpan _expansionDuration = TimeSpan.FromSeconds(DeveloperSettings.DefaultExpansionSeconds);

    static RadialMenuMotion()
    {
        LandingEase.Freeze();
        FadeEase.Freeze();
    }

    public TimeSpan ExpansionDuration
    {
        get => _expansionDuration;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            if (_expansionDuration == value)
                return;
            _expansionDuration = value;
            _levelTimelines.Clear();
        }
    }

    public ClockGroup CreateExpansion(int elementCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elementCount, 1);
        if (!_levelTimelines.TryGetValue(elementCount, out var timeline))
        {
            timeline = BuildLevelTimeline(elementCount);
            timeline.Freeze();
            _levelTimelines.Add(elementCount, timeline);
        }
        return timeline.CreateClock();
    }

    private ParallelTimeline BuildLevelTimeline(int elementCount)
    {
        var level = new ParallelTimeline { Duration = ExpansionDuration, FillBehavior = FillBehavior.Stop };
        // 各元素在前 1/3 时段依次起步。最后一个元素的落位时刻恰好等于整级时长。
        long spread = elementCount == 1 ? 0 : ExpansionDuration.Ticks / 3;
        var landing = TimeSpan.FromTicks(ExpansionDuration.Ticks - spread);
        var fade = TimeSpan.FromTicks(landing.Ticks * 3 / 5);
        for (int i = 0; i < elementCount; i++)
        {
            var delay = elementCount == 1 ? TimeSpan.Zero : TimeSpan.FromTicks(spread * i / (elementCount - 1));
            level.Children.Add(new ParallelTimeline
            {
                FillBehavior = FillBehavior.Stop,
                Children =
                [
                    Track(0.84, 1, delay, landing, LandingEase),
                    Track(-6, 0, delay, landing, LandingEase, additive: true),
                    Track(-6, 0, delay, landing, LandingEase),
                    Track(0, 1, delay, fade, FadeEase)
                ]
            });
        }
        return level;
    }

    private static DoubleAnimationUsingKeyFrames Track(double from, double to, TimeSpan delay, TimeSpan length,
        IEasingFunction ease, bool additive = false)
    {
        var end = delay + length;
        var track = new DoubleAnimationUsingKeyFrames
        {
            Duration = end, FillBehavior = FillBehavior.Stop, IsAdditive = additive
        };
        track.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.Zero));
        if (delay > TimeSpan.Zero)
            track.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, delay));
        track.KeyFrames.Add(new EasingDoubleKeyFrame(to, end, ease));
        return track;
    }

    public static void AttachLanding(UIElement face, Point hinge, double radialAngle, ClockGroup elementClock)
    {
        // 沿半径缩短投影、绕内缘轻转，文字和按钮同步落位。
        var fold = new ScaleTransform(1, 1, hinge.X, hinge.Y);
        var roll = new RotateTransform(radialAngle, hinge.X, hinge.Y);
        var lift = new TranslateTransform();
        var pose = new TransformGroup();
        pose.Children.Add(new RotateTransform(-radialAngle, hinge.X, hinge.Y));
        pose.Children.Add(fold);
        pose.Children.Add(roll);
        pose.Children.Add(lift);
        face.RenderTransform = pose;

        var tracks = elementClock.Children;
        fold.ApplyAnimationClock(ScaleTransform.ScaleXProperty, (AnimationClock)tracks[0]);
        roll.ApplyAnimationClock(RotateTransform.AngleProperty, (AnimationClock)tracks[1]);
        lift.ApplyAnimationClock(TranslateTransform.YProperty, (AnimationClock)tracks[2]);
        face.ApplyAnimationClock(UIElement.OpacityProperty, (AnimationClock)tracks[3]);
    }

    public static DoubleAnimation Transition(double from, double to, int durationMs) =>
        new(from, to, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = FadeEase,
            FillBehavior = FillBehavior.Stop
        };

    public static void Tint(SolidColorBrush brush, Color target)
    {
        var animation = new ColorAnimation(brush.Color, target, TimeSpan.FromMilliseconds(90))
        {
            EasingFunction = FadeEase,
            FillBehavior = FillBehavior.Stop
        };
        brush.Color = target;
        brush.BeginAnimation(SolidColorBrush.ColorProperty, animation);
    }
}
