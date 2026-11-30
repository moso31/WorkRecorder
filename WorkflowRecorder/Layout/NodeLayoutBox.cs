using WorkflowRecorder.Models;

namespace WorkflowRecorder.Layout;

public readonly record struct LayoutPoint(double X, double Y);

public readonly record struct LayoutSize(double Width, double Height);

public readonly record struct LayoutRect(double X, double Y, double Width, double Height)
{
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + Width / 2.0;
    public double CenterY => Y + Height / 2.0;

    public LayoutRect Offset(double dx, double dy) => new(X + dx, Y + dy, Width, Height);

    public bool Intersects(LayoutRect other, double margin = 0)
    {
        return Left - margin < other.Right
            && Right + margin > other.Left
            && Top - margin < other.Bottom
            && Bottom + margin > other.Top;
    }

    public static LayoutRect Union(LayoutRect a, LayoutRect b)
    {
        double left = Math.Min(a.Left, b.Left);
        double top = Math.Min(a.Top, b.Top);
        double right = Math.Max(a.Right, b.Right);
        double bottom = Math.Max(a.Bottom, b.Bottom);
        return new LayoutRect(left, top, right - left, bottom - top);
    }
}

public interface ITextMeasurer
{
    LayoutSize MeasureText(string text, double fontSize, string fontFamily, double maxWidth);
}

public sealed class NodeLayoutBox
{
    public required WorkflowNode Node { get; init; }
    public required TimelineGraph Timeline { get; init; }
    public required LayoutRect Rect { get; init; }
    public required bool IsTruncated { get; init; }
    public required double FullMeasuredWidth { get; init; }
    public required double FullMeasuredHeight { get; init; }
    public bool IsForcedVisibleThroughCollapse { get; init; }
}

public enum EdgeKind
{
    MainLine = 0,
    BranchMainLine = 1,
    BranchFork = 2
}

public sealed class EdgeRoute
{
    public required Guid FromNodeId { get; init; }
    public required Guid ToNodeId { get; init; }
    public required EdgeKind Kind { get; init; }
    public bool IsMainLine => Kind == EdgeKind.MainLine;
    public bool IsCollapsedBypass { get; init; }
    public required IReadOnlyList<LayoutPoint> Points { get; init; }
}

public sealed class TimelineLayoutResult
{
    public required TimelineGraph Timeline { get; init; }
    public required double EffectiveOriginX { get; init; }
    public required double EffectiveOriginY { get; init; }
    public required LayoutRect Bounds { get; init; }
    public required IReadOnlyList<NodeLayoutBox> Nodes { get; init; }
    public required IReadOnlyList<EdgeRoute> Edges { get; init; }
}

public sealed class DocumentLayoutResult
{
    public required IReadOnlyList<TimelineLayoutResult> Timelines { get; init; }
    public required IReadOnlyDictionary<Guid, NodeLayoutBox> NodeBoxesById { get; init; }
    public required IReadOnlyList<EdgeRoute> AllEdges { get; init; }
    public required LayoutRect TotalBounds { get; init; }
}
