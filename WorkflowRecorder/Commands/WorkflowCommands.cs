using System.IO;
using WorkflowRecorder.Models;
using WorkflowRecorder.Services;

namespace WorkflowRecorder.Commands;

public sealed class AddTimelineCommand : IUndoableCommand
{
    private readonly WorkflowDocument _document;
    private readonly TimelineGraph _timeline;

    public AddTimelineCommand(WorkflowDocument document, double originX, double originY, string initialText = "新建主线节点")
    {
        _document = document;
        _timeline = new TimelineGraph
        {
            OriginX = originX,
            OriginY = originY,
            Root = new WorkflowNode
            {
                Kind = NodeKind.Main,
                Text = initialText
            }
        };
        _timeline.RebuildLinks();
    }

    public TimelineGraph CreatedTimeline => _timeline;

    public string Description => "新增时间线";

    public void Execute()
    {
        if (!_document.Timelines.Contains(_timeline))
            _document.Timelines.Add(_timeline);
        _timeline.RebuildLinks();
    }

    public void Undo()
    {
        _document.Timelines.Remove(_timeline);
    }
}

public sealed class InsertMainNodeCommand : IUndoableCommand
{
    private readonly WorkflowNode _afterNode;
    private readonly WorkflowNode _newNode;
    private readonly List<WorkflowNode> _expandedAncestors = [];
    private WorkflowNode? _previousNext;

    public InsertMainNodeCommand(WorkflowNode afterNode, string? initialText = null)
    {
        _afterNode = afterNode;
        _newNode = new WorkflowNode
        {
            Kind = afterNode.Kind,
            Text = initialText ?? (afterNode.Kind == NodeKind.Main ? "主线节点" : "后续节点")
        };
    }

    public WorkflowNode CreatedNode => _newNode;

    public string Description => _afterNode.Kind == NodeKind.Main
        ? (_afterNode.MainNext is null ? "追加后续节点" : "插入后续节点")
        : (_afterNode.MainNext is null ? "追加后续节点" : "插入后续节点");

    public void Execute()
    {
        _expandedAncestors.Clear();
        foreach (var blocker in CommandHelpers.CollectBlockingCollapsedAncestors(_afterNode, addingBranch: false))
        {
            blocker.IsCollapsed = false;
            _expandedAncestors.Add(blocker);
        }

        _previousNext = _afterNode.MainNext;
        _newNode.MainNext = _previousNext;
        _afterNode.MainNext = _newNode;
        _afterNode.OwnerTimeline?.RebuildLinks();
    }

    public void Undo()
    {
        _afterNode.MainNext = _previousNext;
        _newNode.MainNext = null;
        foreach (var blocker in _expandedAncestors)
        {
            blocker.IsCollapsed = true;
        }
        _expandedAncestors.Clear();
        _afterNode.OwnerTimeline?.RebuildLinks();
    }
}

public sealed class AddBranchNodeCommand : IUndoableCommand
{
    private readonly WorkflowNode _parentNode;
    private readonly WorkflowNode _newBranch;
    private readonly List<WorkflowNode> _expandedAncestors = [];
    private readonly List<WorkflowNode> _demotedAncestors = [];

    public AddBranchNodeCommand(WorkflowNode parentNode, string initialText = "子任务节点")
    {
        _parentNode = parentNode;
        _newBranch = new WorkflowNode
        {
            Kind = NodeKind.Branch,
            Text = initialText
        };
    }

    public WorkflowNode CreatedNode => _newBranch;

    public string Description => "追加子任务节点";

    public void Execute()
    {
        _demotedAncestors.Clear();
        foreach (var ancestorHead in _parentNode.EnumerateAncestorLineHeads(includeSelf: true))
        {
            if (ancestorHead.Behavior.CanSwitchStatus && ancestorHead.Status == LineStatus.Completed)
            {
                _demotedAncestors.Add(ancestorHead);
                ancestorHead.Status = LineStatus.InProgress;
            }
        }

        _expandedAncestors.Clear();
        foreach (var blocker in CommandHelpers.CollectBlockingCollapsedAncestors(_parentNode, addingBranch: true))
        {
            blocker.IsCollapsed = false;
            _expandedAncestors.Add(blocker);
        }

        if (!_parentNode.Branches.Contains(_newBranch))
            _parentNode.Branches.Add(_newBranch);
        _parentNode.OwnerTimeline?.RebuildLinks();
    }

    public void Undo()
    {
        _parentNode.Branches.Remove(_newBranch);
        foreach (var blocker in _expandedAncestors)
        {
            blocker.IsCollapsed = true;
        }
        _expandedAncestors.Clear();
        foreach (var ancestorHead in _demotedAncestors)
        {
            ancestorHead.Status = LineStatus.Completed;
        }
        _parentNode.OwnerTimeline?.RebuildLinks();
    }
}

public sealed class DeleteNodeCommand : IUndoableCommand
{
    private readonly WorkflowDocument _document;
    private readonly WorkflowNode _target;
    private readonly TimelineGraph _timeline;
    private readonly WorkflowNode? _parent;
    private readonly int _timelineIndex;
    private readonly bool _wasLineContinuation;
    private readonly int _branchIndex;
    private readonly WorkflowNode? _detachedMainNext;
    private readonly LineStatus _targetPreviousStatus;
    private List<(WorkflowNode LineHead, LineStatus OldStatus)> _ancestorStatusChanges = [];

    public DeleteNodeCommand(WorkflowDocument document, WorkflowNode target)
    {
        _document = document;
        _target = target;
        _timeline = target.OwnerTimeline
            ?? throw new InvalidOperationException("Target node is not attached to a timeline.");
        _parent = target.Parent;
        _timelineIndex = _document.Timelines.IndexOf(_timeline);
        _wasLineContinuation = _parent is not null && ReferenceEquals(_parent.MainNext, target);
        _branchIndex = _parent is not null && !_wasLineContinuation
            ? _parent.Branches.IndexOf(target)
            : -1;
        _detachedMainNext = target.MainNext;
        _targetPreviousStatus = target.Status;
    }

    public string Description => _target.IsRoot ? "删除时间线" : "删除节点";

    public void Execute()
    {
        _ancestorStatusChanges.Clear();

        if (_target.IsRoot)
        {
            _document.Timelines.Remove(_timeline);
            return;
        }

        if (_parent is null)
            return;

        if (_wasLineContinuation)
        {
            _target.MainNext = null;
            _parent.MainNext = _detachedMainNext;
            _timeline.RebuildLinks();
            _ancestorStatusChanges = _parent.RecalculateAncestorStatuses(includeSelf: true);
            return;
        }

        if (_branchIndex >= 0 && _branchIndex < _parent.Branches.Count && ReferenceEquals(_parent.Branches[_branchIndex], _target))
        {
            _target.MainNext = null;
            if (_detachedMainNext is not null)
            {
                _parent.Branches[_branchIndex] = _detachedMainNext;
                _detachedMainNext.Status = _detachedMainNext.Behavior.CanSwitchStatus
                    ? _targetPreviousStatus
                    : LineStatus.InProgress;
            }
            else
            {
                _parent.Branches.RemoveAt(_branchIndex);
            }

            _timeline.RebuildLinks();
            _ancestorStatusChanges = _parent.RecalculateAncestorStatuses(includeSelf: true);
        }
    }

    public void Undo()
    {
        if (_target.IsRoot)
        {
            int insertIndex = Math.Clamp(_timelineIndex, 0, _document.Timelines.Count);
            if (!_document.Timelines.Contains(_timeline))
                _document.Timelines.Insert(insertIndex, _timeline);
            _timeline.RebuildLinks();
            return;
        }

        if (_parent is null)
            return;

        if (_wasLineContinuation)
        {
            _target.MainNext = _detachedMainNext;
            _parent.MainNext = _target;
            _timeline.RebuildLinks();
            RestoreAncestorStatuses();
            return;
        }

        _target.MainNext = _detachedMainNext;
        _target.Status = _targetPreviousStatus;
        if (_detachedMainNext is not null)
            _detachedMainNext.Status = LineStatus.InProgress;

        if (_detachedMainNext is not null && _branchIndex >= 0 && _branchIndex < _parent.Branches.Count)
        {
            _parent.Branches[_branchIndex] = _target;
        }
        else
        {
            int insertIndex = Math.Clamp(_branchIndex, 0, _parent.Branches.Count);
            if (!_parent.Branches.Contains(_target))
                _parent.Branches.Insert(insertIndex, _target);
        }

        _timeline.RebuildLinks();
        RestoreAncestorStatuses();
    }

    private void RestoreAncestorStatuses()
    {
        for (int i = _ancestorStatusChanges.Count - 1; i >= 0; i--)
        {
            var (lineHead, oldStatus) = _ancestorStatusChanges[i];
            lineHead.Status = oldStatus;
        }
        _ancestorStatusChanges.Clear();
    }
}

public sealed class EditNodeTextCommand : IUndoableCommand
{
    private readonly WorkflowNode _node;
    private readonly string _oldText;
    private readonly string _newText;

    public EditNodeTextCommand(WorkflowNode node, string oldText, string newText)
    {
        _node = node;
        _oldText = oldText;
        _newText = newText;
    }

    public string Description => "编辑节点文字";

    public void Execute()
    {
        _node.Text = _newText;
    }

    public void Undo()
    {
        _node.Text = _oldText;
    }
}

public sealed class ToggleCollapseCommand : IUndoableCommand
{
    private readonly WorkflowNode _node;
    private readonly bool _newCollapsed;

    public ToggleCollapseCommand(WorkflowNode node)
    {
        if (!node.CanCollapse)
            throw new InvalidOperationException($"{node.Behavior.DisplayName}不可折叠。");

        _node = node;
        _newCollapsed = !node.IsCollapsed;
    }

    public string Description => _newCollapsed ? "折叠节点" : "展开节点";

    public void Execute()
    {
        _node.IsCollapsed = _newCollapsed;
    }

    public void Undo()
    {
        _node.IsCollapsed = !_newCollapsed;
    }
}

public sealed class MoveTimelineCommand : IUndoableCommand
{
    private readonly TimelineGraph _timeline;
    private readonly double _oldX;
    private readonly double _oldY;
    private readonly double _newX;
    private readonly double _newY;

    public MoveTimelineCommand(TimelineGraph timeline, double oldX, double oldY, double newX, double newY)
    {
        _timeline = timeline;
        _oldX = oldX;
        _oldY = oldY;
        _newX = newX;
        _newY = newY;
    }

    public string Description => "移动时间线";

    public void Execute()
    {
        _timeline.OriginX = _newX;
        _timeline.OriginY = _newY;
    }

    public void Undo()
    {
        _timeline.OriginX = _oldX;
        _timeline.OriginY = _oldY;
    }
}

public sealed class ArrangeTimelinesCommand : IUndoableCommand
{
    private readonly List<(TimelineGraph Timeline, double OldX, double OldY, double NewX, double NewY)> _moves;

    public ArrangeTimelinesCommand(
        IEnumerable<(TimelineGraph Timeline, double OldX, double OldY, double NewX, double NewY)> moves)
    {
        _moves = moves.ToList();
    }

    public string Description => "自动整理时间线";

    public void Execute()
    {
        foreach (var (timeline, _, _, newX, newY) in _moves)
        {
            timeline.OriginX = newX;
            timeline.OriginY = newY;
        }
    }

    public void Undo()
    {
        foreach (var (timeline, oldX, oldY, _, _) in _moves)
        {
            timeline.OriginX = oldX;
            timeline.OriginY = oldY;
        }
    }
}

public sealed class ReorderBranchCommand : IUndoableCommand
{
    private readonly WorkflowNode _parentNode;
    private readonly int _oldIndex;
    private readonly int _newIndex;

    public ReorderBranchCommand(WorkflowNode parentNode, int oldIndex, int newIndex)
    {
        if (oldIndex < 0 || oldIndex >= parentNode.Branches.Count)
            throw new ArgumentOutOfRangeException(nameof(oldIndex));
        if (newIndex < 0 || newIndex >= parentNode.Branches.Count)
            throw new ArgumentOutOfRangeException(nameof(newIndex));

        _parentNode = parentNode;
        _oldIndex = oldIndex;
        _newIndex = newIndex;
    }

    public string Description => "调整子线顺序";

    public void Execute()
    {
        Move(_oldIndex, _newIndex);
    }

    public void Undo()
    {
        Move(_newIndex, _oldIndex);
    }

    private void Move(int fromIndex, int toIndex)
    {
        if (fromIndex == toIndex)
            return;

        var item = _parentNode.Branches[fromIndex];
        _parentNode.Branches.RemoveAt(fromIndex);
        _parentNode.Branches.Insert(toIndex, item);
        _parentNode.OwnerTimeline?.RebuildLinks();
    }
}

public sealed class SetLineStatusCommand : IUndoableCommand
{
    private readonly WorkflowNode _lineHead;
    private readonly LineStatus _newStatus;
    private readonly LineStatus _oldStatus;
    private List<(WorkflowNode LineHead, LineStatus OldStatus)> _ancestorChanges = [];

    public SetLineStatusCommand(WorkflowNode nodeInLine, LineStatus newStatus)
    {
        if (!nodeInLine.CanSwitchStatus)
            throw new InvalidOperationException($"{nodeInLine.Behavior.DisplayName}不可切换状态。");

        _lineHead = nodeInLine.GetLineHead();
        _newStatus = newStatus;
        _oldStatus = _lineHead.Status;

        if (_newStatus == LineStatus.Completed && !_lineHead.CanMarkLineCompleted())
            throw new InvalidOperationException("存在进行中的子线，无法将当前线标记为已完成。");
    }

    public string Description => _newStatus switch
    {
        LineStatus.Completed => "标记线为已完成",
        LineStatus.OnHold => "标记线为已搁置",
        _ => "标记线为进行中"
    };

    public void Execute()
    {
        _ancestorChanges.Clear();

        if (_newStatus == LineStatus.Completed && !_lineHead.CanMarkLineCompleted())
            throw new InvalidOperationException("存在进行中的子线，无法将当前线标记为已完成。");

        _lineHead.Status = _newStatus;
        _ancestorChanges = _lineHead.RecalculateAncestorStatuses(includeSelf: false);
    }

    public void Undo()
    {
        for (int i = _ancestorChanges.Count - 1; i >= 0; i--)
        {
            var (ancestorHead, oldStatus) = _ancestorChanges[i];
            ancestorHead.Status = oldStatus;
        }
        _ancestorChanges.Clear();
        _lineHead.Status = _oldStatus;
    }
}

public sealed class RenameDocumentCommand : IUndoableCommand
{
    private readonly DocumentSession _session;
    private readonly string _oldTitle;
    private readonly string _newTitle;
    private readonly string? _oldFilePath;
    private readonly string? _newFilePath;

    public RenameDocumentCommand(DocumentSession session, string oldTitle, string newTitle)
    {
        _session = session;
        _oldTitle = oldTitle;
        _newTitle = newTitle;
        _oldFilePath = session.FilePath;

        if (!string.IsNullOrWhiteSpace(_oldFilePath))
        {
            var dir = Path.GetDirectoryName(_oldFilePath);
            var ext = Path.GetExtension(_oldFilePath);
            if (string.IsNullOrWhiteSpace(ext))
                ext = JsonDocumentStore.FileExtension;
            _newFilePath = string.IsNullOrWhiteSpace(dir)
                ? $"{_newTitle}{ext}"
                : Path.Combine(dir, $"{_newTitle}{ext}");
        }
    }

    public string Description => "重命名任务图";

    public void Execute()
    {
        TryRenameDiskFile(_oldFilePath, _newFilePath);
        _session.Document.Title = _newTitle;
        if (!string.IsNullOrWhiteSpace(_newFilePath))
            _session.UpdateFilePathOnly(_newFilePath);
        _session.NotifyTitleChanged();
    }

    public void Undo()
    {
        TryRenameDiskFile(_newFilePath, _oldFilePath);
        _session.Document.Title = _oldTitle;
        if (!string.IsNullOrWhiteSpace(_oldFilePath))
            _session.UpdateFilePathOnly(_oldFilePath);
        _session.NotifyTitleChanged();
    }

    private static void TryRenameDiskFile(string? fromPath, string? toPath)
    {
        if (string.IsNullOrWhiteSpace(fromPath) || string.IsNullOrWhiteSpace(toPath))
            return;

        if (string.Equals(fromPath, toPath, StringComparison.Ordinal))
            return;

        if (!File.Exists(fromPath))
            return;

        bool caseOnlyChange = string.Equals(fromPath, toPath, StringComparison.OrdinalIgnoreCase);
        if (!caseOnlyChange && File.Exists(toPath))
            throw new IOException($"同目录下已存在同名文件：{Path.GetFileName(toPath)}");

        if (caseOnlyChange)
        {
            string tempPath = fromPath + $".rename_{Guid.NewGuid():N}.tmp";
            File.Move(fromPath, tempPath);
            File.Move(tempPath, toPath);
        }
        else
        {
            File.Move(fromPath, toPath);
        }

        RecentFilesStore.ReplacePath(fromPath, toPath);
    }
}

public sealed class AddAttachmentCommand : IUndoableCommand
{
    private readonly WorkflowNode _node;
    private readonly FileAttachment _attachment;

    public AddAttachmentCommand(WorkflowNode node, FileAttachment attachment)
    {
        _node = node;
        _attachment = attachment;
    }

    public string Description => "插入文件链接";

    public void Execute()
    {
        if (!_node.Attachments.Contains(_attachment))
            _node.Attachments.Add(_attachment);
    }

    public void Undo()
    {
        _node.Attachments.Remove(_attachment);
    }
}

public sealed class RemoveAttachmentCommand : IUndoableCommand
{
    private readonly WorkflowNode _node;
    private readonly FileAttachment _attachment;
    private readonly int _index;

    public RemoveAttachmentCommand(WorkflowNode node, FileAttachment attachment)
    {
        _node = node;
        _attachment = attachment;
        _index = node.Attachments.IndexOf(attachment);
    }

    public string Description => "移除文件链接";

    public void Execute()
    {
        _node.Attachments.Remove(_attachment);
    }

    public void Undo()
    {
        if (_node.Attachments.Contains(_attachment))
            return;
        int idx = Math.Clamp(_index, 0, _node.Attachments.Count);
        _node.Attachments.Insert(idx, _attachment);
    }
}

public enum ReparentAttachMode
{
    AsBranch = 0,
    AsLineNext = 1
}

public sealed class ReparentNodeCommand : IUndoableCommand
{
    private readonly WorkflowNode _draggedNode;
    private readonly WorkflowNode _oldParent;
    private readonly TimelineGraph _oldTimeline;
    private readonly bool _oldWasMainNext;
    private readonly int _oldBranchIndex;

    private readonly WorkflowNode _newParent;
    private readonly TimelineGraph _newTimeline;
    private readonly ReparentAttachMode _attachMode;
    private readonly int _targetBranchIndex;
    private readonly bool _newParentWasCollapsed;

    private WorkflowNode? _dragTail;
    private WorkflowNode? _previousNewParentMainNext;
    private readonly List<(WorkflowNode Node, NodeKind Kind, LineStatus Status)> _beforeSnapshot = [];

    public ReparentNodeCommand(
        WorkflowNode draggedNode,
        WorkflowNode newParent,
        ReparentAttachMode attachMode,
        int targetBranchIndex = -1)
    {
        if (draggedNode.IsRoot || draggedNode.Parent is null || draggedNode.OwnerTimeline is null)
            throw new InvalidOperationException("Root node cannot be reparented.");
        if (newParent.OwnerTimeline is null)
            throw new InvalidOperationException("Target parent is not attached to a timeline.");

        foreach (var desc in draggedNode.EnumerateAll())
        {
            if (ReferenceEquals(desc, newParent))
                throw new InvalidOperationException("Cannot attach a subtree onto itself or its own descendant.");
        }

        _draggedNode = draggedNode;
        _oldParent = draggedNode.Parent;
        _oldTimeline = draggedNode.OwnerTimeline;
        _oldWasMainNext = ReferenceEquals(_oldParent.MainNext, draggedNode);
        _oldBranchIndex = _oldWasMainNext ? -1 : _oldParent.Branches.IndexOf(draggedNode);

        _newParent = newParent;
        _newTimeline = newParent.OwnerTimeline;
        _attachMode = attachMode;
        _targetBranchIndex = targetBranchIndex;
        _newParentWasCollapsed = newParent.IsCollapsed;
    }

    public string Description => _attachMode == ReparentAttachMode.AsLineNext
        ? "改接节点为横向延续"
        : (ReferenceEquals(_oldParent, _newParent) && !_oldWasMainNext ? "调整子线顺序" : "移动子树到其他节点");

    public void Execute()
    {
        CaptureSnapshot();

        // 1. 从原父节点摘除被拖子树
        if (_oldWasMainNext)
        {
            _oldParent.MainNext = null;
        }
        else if (_oldBranchIndex >= 0 && _oldBranchIndex < _oldParent.Branches.Count &&
                 ReferenceEquals(_oldParent.Branches[_oldBranchIndex], _draggedNode))
        {
            _oldParent.Branches.RemoveAt(_oldBranchIndex);
        }
        else
        {
            _oldParent.Branches.Remove(_draggedNode);
        }

        // 2. 找到被拖节点水平链尾
        _dragTail = _draggedNode;
        while (_dragTail.MainNext is not null)
        {
            _dragTail = _dragTail.MainNext;
        }

        // 3. 挂接到目标父节点
        _newParent.IsCollapsed = false;
        if (_attachMode == ReparentAttachMode.AsLineNext)
        {
            SetChainKind(_draggedNode, _newParent.Kind);
            _previousNewParentMainNext = _newParent.MainNext;
            _newParent.MainNext = null;
            _dragTail.MainNext = _previousNewParentMainNext;
            _newParent.MainNext = _draggedNode;
        }
        else
        {
            SetChainKind(_draggedNode, NodeKind.Branch);
            int insertIdx = _targetBranchIndex < 0
                ? _newParent.Branches.Count
                : Math.Clamp(_targetBranchIndex, 0, _newParent.Branches.Count);
            _newParent.Branches.Insert(insertIdx, _draggedNode);
        }

        // 4. 重建链接并自动更新两侧完成状态
        _oldTimeline.RebuildLinks();
        if (!ReferenceEquals(_newTimeline, _oldTimeline))
            _newTimeline.RebuildLinks();

        _oldTimeline.Root.EnforceCompletionConsistency();
        if (!ReferenceEquals(_newTimeline, _oldTimeline))
            _newTimeline.Root.EnforceCompletionConsistency();
    }

    public void Undo()
    {
        // 1. 从目标父节点摘除
        if (_attachMode == ReparentAttachMode.AsLineNext)
        {
            _newParent.MainNext = null;
            if (_dragTail is not null)
                _dragTail.MainNext = null;
            _newParent.MainNext = _previousNewParentMainNext;
        }
        else
        {
            _newParent.Branches.Remove(_draggedNode);
        }
        _newParent.IsCollapsed = _newParentWasCollapsed;

        // 2. 还原节点 Kind，再挂回原父节点
        foreach (var (node, kind, _) in _beforeSnapshot)
        {
            node.Kind = kind;
        }

        if (_oldWasMainNext)
        {
            _oldParent.MainNext = _draggedNode;
        }
        else
        {
            int insertIdx = Math.Clamp(_oldBranchIndex, 0, _oldParent.Branches.Count);
            if (!_oldParent.Branches.Contains(_draggedNode))
                _oldParent.Branches.Insert(insertIdx, _draggedNode);
        }

        // 3. 精确还原全部节点的 Kind / Status 与父子指针
        foreach (var (node, kind, status) in _beforeSnapshot)
        {
            node.Kind = kind;
            node.Status = status;
        }

        _oldTimeline.RebuildLinks();
        if (!ReferenceEquals(_newTimeline, _oldTimeline))
            _newTimeline.RebuildLinks();
    }

    private void CaptureSnapshot()
    {
        _beforeSnapshot.Clear();
        var seen = new HashSet<Guid>();
        foreach (var n in _oldTimeline.EnumerateAllNodes())
        {
            if (seen.Add(n.Id))
                _beforeSnapshot.Add((n, n.Kind, n.Status));
        }

        if (!ReferenceEquals(_newTimeline, _oldTimeline))
        {
            foreach (var n in _newTimeline.EnumerateAllNodes())
            {
                if (seen.Add(n.Id))
                    _beforeSnapshot.Add((n, n.Kind, n.Status));
            }
        }
    }

    private static void SetChainKind(WorkflowNode head, NodeKind kind)
    {
        var cursor = head;
        while (cursor is not null)
        {
            cursor.Kind = kind;
            cursor = cursor.MainNext;
        }
    }
}

public sealed class ConvertNodeTypeCommand : IUndoableCommand
{
    private readonly WorkflowNode _node;
    private readonly NodeType _oldType;
    private readonly NodeType _newType;
    private readonly bool _oldIsCollapsed;
    private readonly List<(WorkflowNode Node, LineStatus Status)> _statusSnapshot = [];

    public ConvertNodeTypeCommand(WorkflowNode node, NodeType targetType)
    {
        _node = node;
        _oldType = node.NodeType;
        _newType = targetType;
        _oldIsCollapsed = node.IsCollapsed;
    }

    public string Description => $"转换为{NodeBehaviorRegistry.Get(_newType).DisplayName}";

    public void Execute()
    {
        CaptureStatusSnapshot();

        _node.NodeType = _newType;
        if (!_node.Behavior.CanBeCollapsedSelf)
            _node.IsCollapsed = false;
        if (!_node.Behavior.CanSwitchStatus)
            _node.Status = LineStatus.InProgress;

        _node.OwnerTimeline?.Root.EnforceCompletionConsistency();
    }

    public void Undo()
    {
        _node.NodeType = _oldType;
        _node.IsCollapsed = _oldIsCollapsed;

        foreach (var (node, status) in _statusSnapshot)
        {
            node.Status = status;
        }
        _statusSnapshot.Clear();
    }

    private void CaptureStatusSnapshot()
    {
        _statusSnapshot.Clear();
        if (_node.OwnerTimeline is null)
        {
            _statusSnapshot.Add((_node, _node.Status));
            return;
        }

        foreach (var n in _node.OwnerTimeline.EnumerateAllNodes())
        {
            _statusSnapshot.Add((n, n.Status));
        }
    }
}

internal static class CommandHelpers
{
    public static List<WorkflowNode> CollectBlockingCollapsedAncestors(WorkflowNode target, bool addingBranch)
    {
        var blockers = new List<WorkflowNode>();

        if (target.IsCollapsed && (addingBranch || target.Kind == NodeKind.Branch))
            blockers.Add(target);

        var current = target;
        while (current.Parent is not null)
        {
            var parent = current.Parent;
            bool isMainNext = ReferenceEquals(parent.MainNext, current);
            if (parent.IsCollapsed && (!isMainNext || parent.Kind == NodeKind.Branch))
                blockers.Add(parent);
            current = parent;
        }

        return blockers;
    }
}
