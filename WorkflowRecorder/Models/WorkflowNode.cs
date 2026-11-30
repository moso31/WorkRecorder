using System.Text.Json.Serialization;

namespace WorkflowRecorder.Models;

public sealed class WorkflowNode
{
    private WorkflowNode? _mainNext;

    public Guid Id { get; set; } = Guid.NewGuid();

    public NodeKind Kind { get; set; } = NodeKind.Main;

    public NodeType NodeType { get; set; } = NodeType.Normal;

    [JsonIgnore]
    public NodeBehavior Behavior => NodeBehaviorRegistry.Get(NodeType);

    public string Text { get; set; } = string.Empty;

    public bool IsCollapsed { get; set; }

    public LineStatus Status { get; set; } = LineStatus.InProgress;

    [JsonPropertyName("isCompleted")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LegacyIsCompleted
    {
        get => null;
        set
        {
            if (value == true && Status == LineStatus.InProgress)
                Status = LineStatus.Completed;
        }
    }

    [JsonIgnore]
    public bool IsCompleted => Status == LineStatus.Completed;

    public WorkflowNode? MainNext
    {
        get => _mainNext;
        set
        {
            if (value is not null && value.Kind != Kind)
                throw new InvalidOperationException("Line successor must have the same NodeKind as its predecessor.");
            _mainNext = value;
        }
    }

    public List<WorkflowNode> Branches { get; set; } = [];

    public List<FileAttachment> Attachments { get; set; } = [];

    [JsonIgnore]
    public WorkflowNode? Parent { get; internal set; }

    [JsonIgnore]
    public TimelineGraph? OwnerTimeline { get; internal set; }

    [JsonIgnore]
    public bool IsRoot => Parent is null && Kind == NodeKind.Main;

    [JsonIgnore]
    public bool IsLineContinuation => Parent is not null && ReferenceEquals(Parent.MainNext, this);

    [JsonIgnore]
    public bool IsBranchHead => Kind == NodeKind.Branch && Parent is not null && !IsLineContinuation;

    [JsonIgnore]
    public bool IsLineHead => !IsLineContinuation;

    [JsonIgnore]
    public bool CanReorderAmongSiblings => IsBranchHead && Parent is not null && Parent.Branches.Count > 1;

    [JsonIgnore]
    public bool CanCollapse => Behavior.CanCollapse(this);

    [JsonIgnore]
    public bool IsCompactCollapsed => Behavior.IsCompactCollapsed(this);

    [JsonIgnore]
    public bool CanSwitchStatus => Behavior.CanSwitchStatus && GetLineHead().Behavior.CanSwitchStatus;

    public bool IsInsideCollapsedAncestor()
    {
        var current = this;
        while (current.Parent is not null)
        {
            var parent = current.Parent;
            bool isMainNext = ReferenceEquals(parent.MainNext, current);
            if (parent.IsCollapsed && (!isMainNext || parent.Kind == NodeKind.Branch))
                return true;
            current = parent;
        }
        return false;
    }

    public bool IsVisibleInLayout => !IsInsideCollapsedAncestor() || Behavior.SurvivesAncestorCollapse;

    public WorkflowNode? FindNearestVisibleAncestor()
    {
        var current = Parent;
        while (current is not null)
        {
            if (current.IsVisibleInLayout)
                return current;
            current = current.Parent;
        }
        return null;
    }

    public WorkflowNode GetLineHead()
    {
        var current = this;
        while (current.IsLineContinuation && current.Parent is not null)
        {
            current = current.Parent;
        }
        return current;
    }

    public IEnumerable<WorkflowNode> GetLineChain()
    {
        var current = GetLineHead();
        while (current is not null)
        {
            yield return current;
            current = current.MainNext;
        }
    }

    public IEnumerable<WorkflowNode> GetDirectChildLines()
    {
        foreach (var node in GetLineChain())
        {
            foreach (var branch in node.Branches)
            {
                yield return branch;
            }
        }
    }

    public bool HasStatefulDescendantLines()
    {
        foreach (var childLine in GetDirectChildLines())
        {
            if (childLine.Behavior.CanSwitchStatus || childLine.HasStatefulDescendantLines())
                return true;
        }
        return false;
    }

    public int CountIncompleteDescendantLines()
    {
        int count = 0;
        foreach (var childLine in GetDirectChildLines())
        {
            if (childLine.Behavior.CanSwitchStatus && childLine.Status == LineStatus.InProgress)
                count++;
            count += childLine.CountIncompleteDescendantLines();
        }
        return count;
    }

    public int CountOnHoldDescendantLines()
    {
        int count = 0;
        foreach (var childLine in GetDirectChildLines())
        {
            if (childLine.Behavior.CanSwitchStatus && childLine.Status == LineStatus.OnHold)
                count++;
            count += childLine.CountOnHoldDescendantLines();
        }
        return count;
    }

    public bool CanMarkLineCompleted()
    {
        var head = GetLineHead();
        return head.Behavior.CanSwitchStatus && head.CountIncompleteDescendantLines() == 0;
    }

    public (LineStatus NextStatus, bool SkippedCompleted) GetNextCycledStatus()
    {
        var head = GetLineHead();
        return head.Status switch
        {
            LineStatus.InProgress => head.CanMarkLineCompleted()
                ? (LineStatus.Completed, false)
                : (LineStatus.OnHold, true),
            LineStatus.Completed => (LineStatus.OnHold, false),
            LineStatus.OnHold => (LineStatus.InProgress, false),
            _ => (LineStatus.InProgress, false)
        };
    }

    public IEnumerable<WorkflowNode> EnumerateAncestorLineHeads(bool includeSelf)
    {
        var head = GetLineHead();
        if (includeSelf)
            yield return head;

        while (head.Parent is not null)
        {
            head = head.Parent.GetLineHead();
            yield return head;
        }
    }

    public List<(WorkflowNode LineHead, LineStatus OldStatus)> RecalculateAncestorStatuses(bool includeSelf)
    {
        var changes = new List<(WorkflowNode, LineStatus)>();
        foreach (var ancestorHead in EnumerateAncestorLineHeads(includeSelf))
        {
            if (!ancestorHead.Behavior.CanSwitchStatus)
                continue;

            if (!ancestorHead.HasStatefulDescendantLines())
                continue;

            int inProgressCount = ancestorHead.CountIncompleteDescendantLines();
            if (ancestorHead.Status == LineStatus.InProgress && inProgressCount == 0)
            {
                changes.Add((ancestorHead, ancestorHead.Status));
                ancestorHead.Status = LineStatus.Completed;
            }
            else if (ancestorHead.Status == LineStatus.Completed && inProgressCount > 0)
            {
                changes.Add((ancestorHead, ancestorHead.Status));
                ancestorHead.Status = LineStatus.InProgress;
            }
        }
        return changes;
    }

    public void EnforceCompletionConsistency()
    {
        foreach (var childLine in GetDirectChildLines())
        {
            childLine.EnforceCompletionConsistency();
        }

        if (IsLineHead && !Behavior.CanSwitchStatus)
        {
            Status = LineStatus.InProgress;
        }
        else if (IsLineHead && HasStatefulDescendantLines())
        {
            int inProgressCount = CountIncompleteDescendantLines();
            if (Status == LineStatus.Completed && inProgressCount > 0)
            {
                Status = LineStatus.InProgress;
            }
            else if (Status == LineStatus.InProgress && inProgressCount == 0)
            {
                Status = LineStatus.Completed;
            }
        }

        foreach (var node in GetLineChain())
        {
            if (!ReferenceEquals(node, this))
                node.Status = LineStatus.InProgress;
        }
    }

    public void RebuildLinks(TimelineGraph owner, WorkflowNode? parent)
    {
        OwnerTimeline = owner;
        Parent = parent;

        if (_mainNext is not null)
        {
            _mainNext.Kind = Kind;
            _mainNext.RebuildLinks(owner, this);
        }

        foreach (var branch in Branches)
        {
            branch.Kind = NodeKind.Branch;
            branch.RebuildLinks(owner, this);
        }
    }

    public IEnumerable<WorkflowNode> EnumerateAll()
    {
        yield return this;

        if (MainNext is not null)
        {
            foreach (var n in MainNext.EnumerateAll())
                yield return n;
        }

        foreach (var branch in Branches)
        {
            foreach (var n in branch.EnumerateAll())
                yield return n;
        }
    }

    public int CountHiddenBranchNodes()
    {
        int count = 0;
        if (Kind == NodeKind.Branch && MainNext is not null)
        {
            count += MainNext.EnumerateAll().Count(n => !n.Behavior.SurvivesAncestorCollapse);
        }
        foreach (var branch in Branches)
        {
            count += branch.EnumerateAll().Count(n => !n.Behavior.SurvivesAncestorCollapse);
        }
        return count;
    }
}
