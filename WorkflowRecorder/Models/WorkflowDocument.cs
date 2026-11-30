namespace WorkflowRecorder.Models;

public sealed class WorkflowDocument
{
    public string SchemaVersion { get; set; } = "1.0";

    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title { get; set; } = "任务图";

    public bool ShowCompletionStatus { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    public double ViewportPanX { get; set; } = 80;

    public double ViewportPanY { get; set; } = 120;

    public double ViewportZoom { get; set; } = 1.0;

    public List<TimelineGraph> Timelines { get; set; } = [];

    public void RebuildAllLinks()
    {
        foreach (var timeline in Timelines)
        {
            timeline.RebuildLinks();
            timeline.Root.EnforceCompletionConsistency();
        }
    }

    public WorkflowNode? FindNode(Guid nodeId)
    {
        foreach (var timeline in Timelines)
        {
            var found = timeline.FindNode(nodeId);
            if (found is not null)
                return found;
        }
        return null;
    }

    public int TotalNodeCount => Timelines.Sum(t => t.EnumerateAllNodes().Count());
}
