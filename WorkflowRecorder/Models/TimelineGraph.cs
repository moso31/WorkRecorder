namespace WorkflowRecorder.Models;

public sealed class TimelineGraph
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public double OriginX { get; set; }

    public double OriginY { get; set; }

    public WorkflowNode Root { get; set; } = new()
    {
        Kind = NodeKind.Main,
        Text = "新建任务主线"
    };

    public void RebuildLinks()
    {
        Root.Kind = NodeKind.Main;
        Root.RebuildLinks(this, null);
    }

    public WorkflowNode? FindNode(Guid id)
    {
        foreach (var node in Root.EnumerateAll())
        {
            if (node.Id == id)
                return node;
        }
        return null;
    }

    public IEnumerable<WorkflowNode> EnumerateAllNodes() => Root.EnumerateAll();
}
