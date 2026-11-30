namespace WorkflowRecorder.Models;

public abstract class NodeBehavior
{
    public abstract NodeType Type { get; }

    public abstract string DisplayName { get; }

    public virtual string? TypeBadgeText => null;

    public virtual bool CanEditText => true;

    public virtual bool CanAttachFiles => true;

    public virtual bool CanSwitchStatus => true;

    public virtual bool CanBeCollapsedSelf => true;

    public virtual bool SurvivesAncestorCollapse => false;

    public virtual bool CanCollapse(WorkflowNode node)
        => CanBeCollapsedSelf && (node.Kind == NodeKind.Branch || node.Branches.Count > 0);

    public virtual bool IsCompactCollapsed(WorkflowNode node)
        => CanBeCollapsedSelf && node.Kind == NodeKind.Branch && node.IsCollapsed
           && node.Branches.Count == 0 && node.MainNext is null;
}

public sealed class NormalNodeBehavior : NodeBehavior
{
    public static NormalNodeBehavior Instance { get; } = new();

    private NormalNodeBehavior()
    {
    }

    public override NodeType Type => NodeType.Normal;

    public override string DisplayName => "普通节点";
}

public sealed class ConclusionNodeBehavior : NodeBehavior
{
    public static ConclusionNodeBehavior Instance { get; } = new();

    private ConclusionNodeBehavior()
    {
    }

    public override NodeType Type => NodeType.Conclusion;

    public override string DisplayName => "结论节点";

    public override string TypeBadgeText => "★ 结论";

    public override bool CanSwitchStatus => false;

    public override bool CanBeCollapsedSelf => false;

    public override bool SurvivesAncestorCollapse => true;
}

public static class NodeBehaviorRegistry
{
    private static readonly IReadOnlyList<NodeBehavior> AllBehaviors =
    [
        NormalNodeBehavior.Instance,
        ConclusionNodeBehavior.Instance
    ];

    public static IReadOnlyList<NodeBehavior> All => AllBehaviors;

    public static NodeBehavior Get(NodeType type) => type switch
    {
        NodeType.Conclusion => ConclusionNodeBehavior.Instance,
        _ => NormalNodeBehavior.Instance
    };
}
