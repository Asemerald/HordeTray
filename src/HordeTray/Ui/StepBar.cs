using System.Windows;
using System.Windows.Media;
using HordeTray.Monitoring;

namespace HordeTray.Ui;

/// <summary>One segment per build step, colored by result: shows how far a job is and where it broke.</summary>
public sealed class StepBar : FrameworkElement
{
    private const double Gap = 2;
    private const double MinSegment = 3;

    // From least to most important: when steps must share a segment, the most important one shows.
    private static readonly StepStatus[] s_importance =
        [StepStatus.Skipped, StepStatus.Success, StepStatus.Pending, StepStatus.Running, StepStatus.Warnings, StepStatus.Failure];

    public static readonly DependencyProperty StepsProperty = DependencyProperty.Register(
        nameof(Steps), typeof(IReadOnlyList<StepStatus>), typeof(StepBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<StepStatus>? Steps
    {
        get => (IReadOnlyList<StepStatus>?)GetValue(StepsProperty);
        set => SetValue(StepsProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (ActualWidth <= 0)
        {
            return;
        }
        IReadOnlyList<StepStatus> segments = Fit(Steps is { Count: > 0 } steps ? steps : [StepStatus.Pending],
            Math.Max(1, (int)((ActualWidth + Gap) / (MinSegment + Gap))));
        double width = (ActualWidth - Gap * (segments.Count - 1)) / segments.Count;
        for (int i = 0; i < segments.Count; i++)
        {
            Rect rect = new(i * (width + Gap), 0, width, ActualHeight);
            drawingContext.DrawRoundedRectangle((Brush)FindResource("Step" + segments[i]), null, rect, 1.5, 1.5);
        }
    }

    /// <summary>Merges neighbours when there are more steps than room.</summary>
    public static IReadOnlyList<StepStatus> Fit(IReadOnlyList<StepStatus> steps, int maxSegments)
    {
        if (steps.Count <= maxSegments)
        {
            return steps;
        }
        StepStatus[] segments = new StepStatus[maxSegments];
        for (int i = 0; i < maxSegments; i++)
        {
            int from = i * steps.Count / maxSegments;
            int to = (i + 1) * steps.Count / maxSegments;
            segments[i] = steps.Skip(from).Take(to - from).MaxBy(s => Array.IndexOf(s_importance, s));
        }
        return segments;
    }
}
