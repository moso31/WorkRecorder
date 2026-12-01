using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using WorkflowRecorder.Commands;
using WorkflowRecorder.Layout;
using WorkflowRecorder.Models;
using IOPath = System.IO.Path;
using IOFile = System.IO.File;
using IODirectory = System.IO.Directory;

namespace WorkflowRecorder.Controls;

public sealed class TimelineViewport : Grid
{
    private static readonly PropertyChangedEventArgs ZoomChanged = new(nameof(CurrentZoom));
    private static readonly SolidColorBrush CanvasBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(248, 250, 252)));
    private static readonly SolidColorBrush MainEdgeBrush = Freeze(new SolidColorBrush(Color.FromRgb(37, 99, 235)));
    private static readonly SolidColorBrush BranchMainEdgeBrush = Freeze(new SolidColorBrush(Color.FromRgb(13, 148, 136)));
    private static readonly SolidColorBrush BranchForkEdgeBrush = Freeze(new SolidColorBrush(Color.FromRgb(100, 116, 139)));
    private static readonly SolidColorBrush ConclusionBypassEdgeBrush = Freeze(new SolidColorBrush(Color.FromRgb(124, 58, 237)));
    private static readonly SolidColorBrush GridDotBrush = Freeze(new SolidColorBrush(Color.FromRgb(203, 213, 225)));
    private readonly TranslateTransform _gridOffset = new();
    private double _gridStep;
    private BitmapSource? _gridRow;

    private readonly Canvas _worldCanvas;
    private readonly Dictionary<TimelineGraph, TimelineLayer> _timelineLayers = [];
    private readonly Canvas _dragFeedbackCanvas;
    private readonly RadialMenuOverlay _radialOverlay;
    private readonly MatrixTransform _worldTransform = new();

    private readonly WpfTextMeasurer _textMeasurer = new();
    private readonly TreeLayoutEngine _layoutEngine;

    private readonly Dictionary<Guid, NodeCard> _nodeCards = new();
    private readonly DispatcherTimer _hoverCloseTimer;

    private DocumentSession? _session;
    private DocumentLayoutResult? _lastLayout;

    private Guid? _editingNodeId;
    private string? _liveEditingText;

    private bool _isPanning;
    private Point _panStartScreen;
    private double _panStartX;
    private double _panStartY;
    private bool _panMoved;

    private TimelineGraph? _draggingTimeline;
    private Point _rootDragStartScreen;

    private sealed class TimelineLayer : Canvas
    {
        public TranslateTransform Offset { get; } = new();
        public Canvas Edges { get; } = new() { IsHitTestVisible = false };

        public TimelineLayer()
        {
            RenderTransform = Offset;
            Children.Add(Edges);
        }
    }

    private readonly record struct SiblingSpan(double Left, double Right, double Top, double Bottom)
    {
        public double MidY => (Top + Bottom) / 2.0;
    }

    private sealed class SubtreeDropTarget
    {
        public required WorkflowNode Parent { get; init; }
        public required ReparentAttachMode Mode { get; init; }
        public int InsertIndex { get; init; } = -1;
        public bool IsNoOp { get; init; }
        public bool IsGapIndicator { get; init; }
        public double IndicatorY { get; init; }
        public double IndicatorMinX { get; init; }
        public double IndicatorMaxX { get; init; }
        public LayoutRect TargetBoxRect { get; init; }
        public required string Label { get; init; }
    }

    private WorkflowNode? _reorderingBranch;
    private HashSet<Guid> _draggedSubtreeIds = [];
    private LayoutRect _reorderInitialCardRect;
    private SubtreeDropTarget? _currentDropTarget;

    public TimelineViewport()
    {
        ClipToBounds = true;
        Background = CanvasBgBrush;
        Focusable = true;

        _layoutEngine = new TreeLayoutEngine(_textMeasurer);

        _worldCanvas = new Canvas
        {
            RenderTransform = _worldTransform,
            ClipToBounds = false
        };

        _dragFeedbackCanvas = new Canvas
        {
            IsHitTestVisible = false,
            ClipToBounds = false
        };

        Panel.SetZIndex(_dragFeedbackCanvas, 1);
        _worldCanvas.Children.Add(_dragFeedbackCanvas);
        Children.Add(_worldCanvas);

        _radialOverlay = new RadialMenuOverlay();
        _hoverCloseTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(170)
        };

        _hoverCloseTimer.Tick += (_, _) =>
        {
            _hoverCloseTimer.Stop();
            if (_radialOverlay.TargetNode is { } target && !_radialOverlay.IsMouseOver &&
                (!_nodeCards.TryGetValue(target.Id, out var card) || !card.IsMouseOver))
                _radialOverlay.Dismiss();
        };

        _radialOverlay.MenuMouseEntered += (_, _) => _hoverCloseTimer.Stop();
        _radialOverlay.MenuMouseLeft += (_, _) => ScheduleHideRadialMenu();
        _radialOverlay.ActionInvoked += OnRadialActionInvoked;
        Children.Add(_radialOverlay);

        Loaded += (_, _) =>
        {
            _textMeasurer.PixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            RebuildLayoutAndRender();
        };
        SizeChanged += (_, _) =>
        {
            if (_session is not null)
                RebuildLayoutAndRender();
        };

        PreviewMouseDown += OnViewportPreviewMouseDown;
        MouseDown += OnViewportMouseDown;
        MouseMove += OnViewportMouseMove;
        MouseUp += OnViewportMouseUp;
        MouseWheel += OnViewportMouseWheel;
    }

    public DocumentSession? Session => _session;

    public double CurrentZoom => _session?.Document.ViewportZoom ?? 1.0;

    internal TimeSpan RadialMenuExpansionDuration
    {
        get => _radialOverlay.ExpansionDuration;
        set => _radialOverlay.ExpansionDuration = value;
    }

    public event EventHandler? ViewportStateChanged;
    public event EventHandler<string>? StatusMessageRequested;

    public void BindSession(DocumentSession? session)
    {
        CommitActiveEdit();
        HideRadialMenuImmediately();

        if (_session is not null)
        {
            _session.SessionChanged -= OnSessionChanged;
        }

        _session = session;
        _draggingTimeline = null;
        _lastLayout = null;
        _nodeCards.Clear();
        foreach (var layer in _timelineLayers.Values)
            _worldCanvas.Children.Remove(layer);
        _timelineLayers.Clear();
        ClearBranchReorderFeedback();
        _editingNodeId = null;
        _liveEditingText = null;

        if (_session is not null)
        {
            _session.SessionChanged += OnSessionChanged;
            ApplyWorldTransformFromDocument();
            RebuildLayoutAndRender();
        }
        InvalidateVisual();
        ViewportStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CommitActiveEdit()
    {
        if (_editingNodeId is Guid id && _nodeCards.TryGetValue(id, out var card) && card.IsEditing)
        {
            card.CommitEdit();
        }
    }

    public void AddTimelineAtViewportCenter()
    {
        if (_session is null)
            return;

        var centerScreen = new Point(ActualWidth > 0 ? ActualWidth * 0.35 : 320, ActualHeight > 0 ? ActualHeight * 0.45 : 260);
        var world = ScreenToWorld(centerScreen);
        AddTimelineAtWorldPoint(world);
    }

    public void AddTimelineAtWorldPoint(Point worldPoint)
    {
        if (_session is null)
            return;

        CommitActiveEdit();
        HideRadialMenuImmediately();

        var cmd = new AddTimelineCommand(_session.Document, worldPoint.X, worldPoint.Y, "新建时间线");
        _session.UndoRedo.Execute(cmd);
        _session.SelectedNodeId = cmd.CreatedTimeline.Root.Id;
        RebuildLayoutAndRender();
        BeginEditNode(cmd.CreatedTimeline.Root.Id, selectAll: true);
    }

    public void AddMainToSelected()
    {
        var node = _session?.SelectedNode;
        if (node is null)
            return;
        InsertMainNode(node);
    }

    public void AddBranchToSelected()
    {
        var node = _session?.SelectedNode;
        if (node is null)
            return;
        AddBranchNode(node);
    }

    public void ToggleCollapseSelected()
    {
        var node = _session?.SelectedNode;
        if (node is null || !node.CanCollapse)
            return;
        ToggleCollapseNode(node);
    }

    public void InsertFilesToSelected()
    {
        var node = _session?.SelectedNode;
        if (node is null)
            return;
        InsertFilesToNode(node);
    }

    public void ToggleCompletionSelected()
    {
        var node = _session?.SelectedNode;
        if (node is null)
            return;
        ToggleCompletionForNode(node);
    }

    public void ConvertSelectedNodeType(NodeType targetType)
    {
        var node = _session?.SelectedNode;
        if (node is null)
            return;
        ConvertNodeType(node, targetType);
    }

    public void ToggleShowCompletionStatus()
    {
        if (_session is null)
            return;
        _session.Document.ShowCompletionStatus = !_session.Document.ShowCompletionStatus;
        RebuildLayoutAndRender();
    }

    public void SetZoom(double targetZoom)
    {
        if (_session is null)
            return;

        HideRadialMenuImmediately();
        double clamped = Math.Clamp(targetZoom, 0.25, 2.5);
        var center = new Point(ActualWidth > 0 ? ActualWidth / 2.0 : 400, ActualHeight > 0 ? ActualHeight / 2.0 : 300);
        var worldBefore = ScreenToWorld(center);

        _session.Document.ViewportZoom = clamped;
        _session.Document.ViewportPanX = center.X - worldBefore.X * clamped;
        _session.Document.ViewportPanY = center.Y - worldBefore.Y * clamped;

        ApplyWorldTransformFromDocument();
        ViewportStateChanged?.Invoke(this, ZoomChanged);
    }

    public void DeleteSelected()
    {
        var node = _session?.SelectedNode;
        if (node is null)
            return;
        DeleteNode(node);
    }

    public void AutoArrangeTimelines()
    {
        if (_session is null)
            return;

        CommitActiveEdit();
        HideRadialMenuImmediately();

        var layout = _layoutEngine.ComputeLayout(_session.Document, ActualWidth, ActualHeight);
        var moves = _layoutEngine.ComputeAutoArrangeMoves(layout);
        if (moves.Count == 0)
            return;

        var cmd = new ArrangeTimelinesCommand(moves);
        _session.UndoRedo.Execute(cmd);
        RebuildLayoutAndRender();
    }

    public void FitToView()
    {
        if (_session is null)
            return;

        RebuildLayoutAndRender();
        if (_lastLayout is null || _lastLayout.Timelines.Count == 0 || ActualWidth <= 20 || ActualHeight <= 20)
        {
            _session.Document.ViewportZoom = 1.0;
            _session.Document.ViewportPanX = 80;
            _session.Document.ViewportPanY = 120;
            ApplyWorldTransformFromDocument();
            ViewportStateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var bounds = _lastLayout.TotalBounds;
        double pad = 80;
        double contentW = Math.Max(bounds.Width + pad * 2, 200);
        double contentH = Math.Max(bounds.Height + pad * 2, 160);

        double zoomX = ActualWidth / contentW;
        double zoomY = ActualHeight / contentH;
        double zoom = Math.Clamp(Math.Min(zoomX, zoomY), 0.35, 1.25);

        double centerWorldX = bounds.CenterX;
        double centerWorldY = bounds.CenterY;

        _session.Document.ViewportZoom = zoom;
        _session.Document.ViewportPanX = ActualWidth / 2.0 - centerWorldX * zoom;
        _session.Document.ViewportPanY = ActualHeight / 2.0 - centerWorldY * zoom;

        ApplyWorldTransformFromDocument();
        HideRadialMenuImmediately();
        ViewportStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void FocusNode(Guid nodeId)
    {
        if (_session is null)
            return;

        var node = _session.Document.FindNode(nodeId);
        if (node is null)
            return;

        CommitActiveEdit();
        HideRadialMenuImmediately();

        var target = node;
        if (!target.IsVisibleInLayout)
        {
            target = target.FindNearestVisibleAncestor();
            if (target is null)
                return;
            StatusMessageRequested?.Invoke(this, "该节点位于已折叠分支内，已定位到其可见上级节点");
        }

        SelectNode(target.Id);

        if (_lastLayout is null)
            RebuildLayoutAndRender();

        if (_lastLayout is not null &&
            _lastLayout.NodeBoxesById.TryGetValue(target.Id, out var box) &&
            ActualWidth > 20 && ActualHeight > 20)
        {
            double zoom = _session.Document.ViewportZoom;
            _session.Document.ViewportPanX = ActualWidth / 2.0 - box.Rect.CenterX * zoom;
            _session.Document.ViewportPanY = ActualHeight / 2.0 - box.Rect.CenterY * zoom;
            ApplyWorldTransformFromDocument();
            UpdateRadialMenuPositionIfVisible();
        }
    }

    public void RefreshVisuals()
    {
        RebuildLayoutAndRender();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_session is null || !double.IsFinite(_gridStep) || _gridStep <= 0)
            return;

        // 只把一行点栅格化，所有行共用这张窄图。平移只更新外层变换。
        var dpi = VisualTreeHelper.GetDpi(this);
        int width = (int)Math.Ceiling((ActualWidth + 2) * dpi.DpiScaleX);
        if (_gridRow is null || _gridRow.PixelWidth != width ||
            _gridRow.DpiX != dpi.PixelsPerInchX || _gridRow.DpiY != dpi.PixelsPerInchY)
            _gridRow = CreateGridRow(width, dpi, _gridStep);

        dc.PushTransform(_gridOffset);
        for (double y = 0; y <= ActualHeight + 1.5; y += _gridStep)
            dc.DrawImage(_gridRow, new Rect(0, y - _gridRow.Height / 2, _gridRow.Width, _gridRow.Height));
        dc.Pop();
    }

    private static BitmapSource CreateGridRow(int width, DpiScale dpi, double step)
    {
        int height = (int)Math.Ceiling(1.5 * dpi.DpiScaleY) + 2;
        var stripe = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var row = new DrawingVisual();
        using (var drawing = row.RenderOpen())
        {
            for (double x = 0; x < stripe.Width; x += step)
                drawing.DrawRectangle(GridDotBrush, null, new Rect(x, stripe.Height / 2 - 0.75, 1.2, 1.5));
        }
        stripe.Render(row);
        stripe.Freeze();
        return stripe;
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        _draggingTimeline = null;
        if (_session is not null && _session.SelectedNodeId is Guid selId)
        {
            var found = _session.Document.FindNode(selId);
            if (found is null)
                _session.SelectedNodeId = null;
            else if (!found.IsVisibleInLayout)
                _session.SelectedNodeId = found.FindNearestVisibleAncestor()?.Id;
        }

        HideRadialMenuImmediately();
        RebuildLayoutAndRender();
        ViewportStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildLayoutAndRender()
    {
        if (_session is null)
            return;

        _lastLayout = _layoutEngine.ComputeLayout(
            _session.Document,
            ActualWidth,
            ActualHeight,
            _editingNodeId,
            _liveEditingText);

        foreach (var timeline in _lastLayout.Timelines)
        {
            if (!_timelineLayers.TryGetValue(timeline.Timeline, out var layer))
            {
                layer = new TimelineLayer();
                _timelineLayers.Add(timeline.Timeline, layer);
                _worldCanvas.Children.Add(layer);
            }
            layer.Offset.X = layer.Offset.Y = 0;
            foreach (var box in timeline.Nodes)
            {
                if (!_nodeCards.TryGetValue(box.Node.Id, out var card))
                {
                    card = CreateNodeCard(box.Node);
                    _nodeCards.Add(box.Node.Id, card);
                }
                if (!ReferenceEquals(card.Parent, layer))
                {
                    (card.Parent as Panel)?.Children.Remove(card);
                    layer.Children.Add(card);
                }
                bool isSelected = _session.SelectedNodeId == box.Node.Id;
                card.UpdateFromLayout(box, isSelected, _session.Document.ShowCompletionStatus);
                Canvas.SetLeft(card, box.Rect.Left);
                Canvas.SetTop(card, box.Rect.Top);
                Panel.SetZIndex(card, card.IsEditing ? 100 : (isSelected ? 20 : 10));
            }
            RenderEdges(layer.Edges, timeline.Edges);
        }

        var staleIds = _nodeCards.Keys.Where(id => !_lastLayout.NodeBoxesById.ContainsKey(id)).ToList();
        foreach (var id in staleIds)
        {
            var card = _nodeCards[id];
            ((Panel)card.Parent).Children.Remove(card);
            _nodeCards.Remove(id);
            if (_editingNodeId == id)
            {
                _editingNodeId = null;
                _liveEditingText = null;
            }
        }

        foreach (var removed in _timelineLayers.Keys.Except(_session.Document.Timelines).ToArray())
        {
            _worldCanvas.Children.Remove(_timelineLayers[removed]);
            _timelineLayers.Remove(removed);
        }
        UpdateRadialMenuPositionIfVisible();
        ViewportStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private NodeCard CreateNodeCard(WorkflowNode node)
    {
        var card = new NodeCard(node, _layoutEngine.Config);

        card.Selected += (_, _) =>
        {
            if (_session is null)
                return;
            if (_editingNodeId is Guid activeId && activeId != node.Id)
                CommitActiveEdit();

            SelectNode(node.Id);
        };

        card.HoverEntered += (_, _) =>
        {
            if (card.IsEditing || _draggingTimeline is not null || _reorderingBranch is not null || _isPanning)
                return;

            _hoverCloseTimer.Stop();
            ShowRadialMenuForNode(node);
        };

        card.HoverLeft += (_, _) =>
        {
            if (ReferenceEquals(_radialOverlay.TargetNode, node))
                ScheduleHideRadialMenu();
        };

        card.EditStarted += (_, _) =>
        {
            _editingNodeId = node.Id;
            _liveEditingText = node.Text;
            HideRadialMenuImmediately();
            RebuildLayoutAndRender();
        };

        card.LiveTextChanged += (_, text) =>
        {
            if (_editingNodeId == node.Id)
            {
                _liveEditingText = text;
                RebuildLayoutAndRender();
            }
        };

        card.EditCommitted += (_, change) =>
        {
            _editingNodeId = null;
            _liveEditingText = null;

            if (_session is not null && change.OldText != change.NewText)
            {
                var cmd = new EditNodeTextCommand(node, change.OldText, change.NewText);
                _session.UndoRedo.Execute(cmd);
            }
            else
            {
                RebuildLayoutAndRender();
            }
        };

        card.EditCancelled += (_, _) =>
        {
            _editingNodeId = null;
            _liveEditingText = null;
            RebuildLayoutAndRender();
        };

        card.ToggleCollapseRequested += (_, _) => ToggleCollapseNode(node);
        card.ToggleCompletionRequested += (_, _) => ToggleCompletionForNode(node);
        card.AttachmentOpenRequested += (_, attachment) => OpenAttachment(attachment);
        card.AttachmentRemoveRequested += (_, attachment) => RemoveAttachmentFromNode(node, attachment);
        card.FilesDropped += (_, files) => AddFilesToNode(node, files);

        card.RootDragStarted += (_, startScreen) =>
        {
            if (node.OwnerTimeline is null)
                return;
            HideRadialMenuImmediately();
            _draggingTimeline = node.OwnerTimeline;
            _rootDragStartScreen = startScreen;
        };

        card.RootDragDelta += (_, currentScreen) =>
        {
            if (_draggingTimeline is not null)
                PreviewTimelineDrag(_draggingTimeline, TimelineDragOffset(currentScreen));
        };

        card.RootDragEnded += (_, endScreen) =>
        {
            if (_draggingTimeline is null || _session is null)
                return;

            var timeline = _draggingTimeline;
            var delta = TimelineDragOffset(endScreen);
            ClearTimelineDrag();
            if (Math.Abs(delta.X) > 1 || Math.Abs(delta.Y) > 1)
            {
                _session.UndoRedo.Execute(new MoveTimelineCommand(timeline, timeline.OriginX, timeline.OriginY,
                    timeline.OriginX + delta.X, timeline.OriginY + delta.Y));
            }
        };

        card.DragCancelled += (_, _) =>
        {
            if (_draggingTimeline is not null)
                ClearTimelineDrag();
            if (ReferenceEquals(_reorderingBranch, node))
                ClearBranchReorderFeedback();
        };

        card.BranchReorderStarted += (_, startScreen) =>
        {
            if (_session is null || _lastLayout is null || node.IsRoot || node.Parent is null)
                return;

            HideRadialMenuImmediately();
            _reorderingBranch = node;
            _draggedSubtreeIds = node.EnumerateAll().Select(n => n.Id).ToHashSet();
            _currentDropTarget = null;
            _reorderInitialCardRect = _lastLayout.NodeBoxesById.TryGetValue(node.Id, out var box)
                ? box.Rect
                : new LayoutRect(0, 0, 140, 48);

            UpdateBranchReorderPreview(startScreen);
        };

        card.BranchReorderDelta += (_, currentScreen) =>
        {
            if (_reorderingBranch is null)
                return;
            UpdateBranchReorderPreview(currentScreen);
        };

        card.BranchReorderEnded += (_, endScreen) =>
        {
            if (_reorderingBranch is null || _session is null)
            {
                ClearBranchReorderFeedback();
                return;
            }

            UpdateBranchReorderPreview(endScreen);

            var dragged = _reorderingBranch;
            var dropTarget = _currentDropTarget;
            ClearBranchReorderFeedback();

            if (dropTarget is not null && !dropTarget.IsNoOp)
            {
                _session.UndoRedo.Execute(new ReparentNodeCommand(
                    dragged,
                    dropTarget.Parent,
                    dropTarget.Mode,
                    dropTarget.InsertIndex));
                _session.SelectedNodeId = dragged.Id;
                StatusMessageRequested?.Invoke(this, dropTarget.Label);
            }
            else
            {
                RebuildLayoutAndRender();
            }
        };

        return card;
    }

    private Vector TimelineDragOffset(Point screenPoint)
    {
        var pixels = screenPoint - _rootDragStartScreen;
        var dpi = VisualTreeHelper.GetDpi(this);
        return new Vector(pixels.X / (dpi.DpiScaleX * CurrentZoom), pixels.Y / (dpi.DpiScaleY * CurrentZoom));
    }

    private void PreviewTimelineDrag(TimelineGraph moving, Vector delta)
    {
        if (_lastLayout is null)
            return;
        var timelines = _lastLayout.Timelines;
        if (timelines.Count == 1)
        {
            var offset = _timelineLayers[moving].Offset;
            offset.X = delta.X;
            offset.Y = delta.Y;
            return;
        }

        var bounds = new LayoutRect[timelines.Count];
        for (int i = 0; i < timelines.Count; i++)
        {
            var t = timelines[i];
            double dx = t.Timeline.OriginX - t.EffectiveOriginX;
            double dy = t.Timeline.OriginY - t.EffectiveOriginY;
            if (ReferenceEquals(t.Timeline, moving))
            {
                dx += delta.X;
                dy += delta.Y;
            }
            bounds[i] = t.Bounds.Offset(dx, dy);
        }
        _layoutEngine.ResolveTimelineBounds(bounds);
        for (int i = 0; i < timelines.Count; i++)
        {
            var t = timelines[i];
            var offset = _timelineLayers[t.Timeline].Offset;
            offset.X = bounds[i].Left - t.Bounds.Left;
            offset.Y = bounds[i].Top - t.Bounds.Top;
        }
    }

    private void ClearTimelineDrag()
    {
        _draggingTimeline = null;
        foreach (var layer in _timelineLayers.Values)
            layer.Offset.X = layer.Offset.Y = 0;
    }

    private List<SiblingSpan> ComputeSiblingSpans(WorkflowNode parent)
    {
        var spans = new List<SiblingSpan>(parent.Branches.Count);
        if (_lastLayout is null)
            return spans;

        foreach (var branch in parent.Branches)
        {
            LayoutRect? union = null;
            foreach (var desc in branch.EnumerateAll())
            {
                if (_lastLayout.NodeBoxesById.TryGetValue(desc.Id, out var b))
                {
                    union = union is null ? b.Rect : LayoutRect.Union(union.Value, b.Rect);
                }
            }

            if (union is LayoutRect rect)
            {
                spans.Add(new SiblingSpan(rect.Left, rect.Right, rect.Top, rect.Bottom));
            }
        }

        return spans;
    }

    private SubtreeDropTarget? FindSubtreeDropTarget(Point worldPoint)
    {
        if (_reorderingBranch is null || _lastLayout is null)
            return null;

        // 1. 优先命中任意外部节点卡片（主体 = 挂为子线；右侧热区 = 接为横向主线/子主线）
        foreach (var box in _lastLayout.NodeBoxesById.Values)
        {
            if (_draggedSubtreeIds.Contains(box.Node.Id))
                continue;

            var r = box.Rect;
            if (worldPoint.Y < r.Top - 6 || worldPoint.Y > r.Bottom + 6)
                continue;

            double rightZoneSplit = r.Right - Math.Min(40.0, r.Width * 0.28);

            if (worldPoint.X >= rightZoneSplit && worldPoint.X <= r.Right + 36.0)
            {
                bool isNoOp = ReferenceEquals(_reorderingBranch.Parent, box.Node)
                    && ReferenceEquals(box.Node.MainNext, _reorderingBranch);
                string lineType = box.Node.Kind == NodeKind.Main ? "主线" : "子主线";
                return new SubtreeDropTarget
                {
                    Parent = box.Node,
                    Mode = ReparentAttachMode.AsLineNext,
                    InsertIndex = -1,
                    IsNoOp = isNoOp,
                    TargetBoxRect = r,
                    Label = isNoOp
                        ? "保持当前位置"
                        : $"→ 接为「{ShortenTitle(box.Node.Text)}」的{lineType}延续"
                };
            }

            if (worldPoint.X >= r.Left - 8.0 && worldPoint.X < rightZoneSplit)
            {
                bool isAlreadyLastBranch = ReferenceEquals(_reorderingBranch.Parent, box.Node)
                    && !_reorderingBranch.IsLineContinuation
                    && box.Node.Branches.Count > 0
                    && ReferenceEquals(box.Node.Branches[^1], _reorderingBranch);
                return new SubtreeDropTarget
                {
                    Parent = box.Node,
                    Mode = ReparentAttachMode.AsBranch,
                    InsertIndex = box.Node.Branches.Count,
                    IsNoOp = isAlreadyLastBranch,
                    TargetBoxRect = r,
                    Label = isAlreadyLastBranch
                        ? "保持当前位置"
                        : $"↳ 挂为「{ShortenTitle(box.Node.Text)}」的子线"
                };
            }
        }

        // 2. 命中任意外部节点下方展开的子线列表缝隙（支持同级排序 & 跨节点精准插槽）
        SubtreeDropTarget? bestGap = null;
        double bestGapDist = double.PositiveInfinity;

        foreach (var box in _lastLayout.NodeBoxesById.Values)
        {
            var candidateParent = box.Node;
            if (_draggedSubtreeIds.Contains(candidateParent.Id))
                continue;
            if (candidateParent.IsCollapsed || candidateParent.Branches.Count == 0)
                continue;

            var spans = ComputeSiblingSpans(candidateParent);
            if (spans.Count == 0)
                continue;

            double minLeft = spans.Min(s => s.Left) - 24;
            double maxRight = spans.Max(s => s.Right) + 24;
            double minTop = spans[0].Top - _layoutEngine.Config.BranchVGap;
            double maxBottom = spans[^1].Bottom + _layoutEngine.Config.BranchVGap;

            if (worldPoint.X < minLeft || worldPoint.X > maxRight ||
                worldPoint.Y < minTop || worldPoint.Y > maxBottom)
            {
                continue;
            }

            int count = spans.Count;
            int insertSlot = count;
            for (int i = 0; i < count; i++)
            {
                if (worldPoint.Y < spans[i].MidY)
                {
                    insertSlot = i;
                    break;
                }
            }

            double indicatorY;
            if (insertSlot == 0)
                indicatorY = spans[0].Top - _layoutEngine.Config.BranchVGap * 0.5;
            else if (insertSlot >= count)
                indicatorY = spans[count - 1].Bottom + _layoutEngine.Config.BranchVGap * 0.5;
            else
                indicatorY = (spans[insertSlot - 1].Bottom + spans[insertSlot].Top) / 2.0;

            double dist = Math.Abs(worldPoint.Y - indicatorY);
            if (dist >= bestGapDist)
                continue;

            bool sameParentBranch = ReferenceEquals(_reorderingBranch.Parent, candidateParent)
                && !_reorderingBranch.IsLineContinuation;
            int oldIdx = sameParentBranch ? candidateParent.Branches.IndexOf(_reorderingBranch) : -1;
            int targetIdx = sameParentBranch && insertSlot > oldIdx ? insertSlot - 1 : insertSlot;
            targetIdx = Math.Clamp(targetIdx, 0, sameParentBranch ? count - 1 : count);
            bool isNoOp = sameParentBranch && targetIdx == oldIdx;

            bestGapDist = dist;
            bestGap = new SubtreeDropTarget
            {
                Parent = candidateParent,
                Mode = ReparentAttachMode.AsBranch,
                InsertIndex = targetIdx,
                IsNoOp = isNoOp,
                IsGapIndicator = true,
                IndicatorY = indicatorY,
                IndicatorMinX = spans.Min(s => s.Left) - 10,
                IndicatorMaxX = Math.Max(spans.Max(s => s.Right), spans.Min(s => s.Left) + 180),
                TargetBoxRect = box.Rect,
                Label = isNoOp
                    ? "保持当前顺序"
                    : (sameParentBranch
                        ? $"⇅ 调整到子线第 {targetIdx + 1} 位"
                        : $"↳ 插入「{ShortenTitle(candidateParent.Text)}」子线第 {targetIdx + 1} 位")
            };
        }

        return bestGap;
    }

    private void UpdateBranchReorderPreview(Point currentScreenPoint)
    {
        _dragFeedbackCanvas.Children.Clear();
        if (_reorderingBranch is null)
            return;

        var worldPoint = ScreenToWorld(PointFromScreen(currentScreenPoint));
        _currentDropTarget = FindSubtreeDropTarget(worldPoint);

        // 自由跟随鼠标的半透明幽灵预览框
        var ghost = new Border
        {
            Width = Math.Min(_reorderInitialCardRect.Width, 240),
            Height = Math.Min(_reorderInitialCardRect.Height, 72),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(120, 239, 246, 255)),
            BorderBrush = _currentDropTarget is { IsNoOp: false }
                ? (_currentDropTarget.Mode == ReparentAttachMode.AsLineNext ? MainEdgeBrush : BranchMainEdgeBrush)
                : BranchForkEdgeBrush,
            BorderThickness = new Thickness(1.8),
            Padding = new Thickness(10, 6, 10, 6),
            Child = new TextBlock
            {
                Text = ShortenTitle(_reorderingBranch.Text, 22),
                FontFamily = new FontFamily(_layoutEngine.Config.FontFamily),
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            }
        };
        Canvas.SetLeft(ghost, worldPoint.X - ghost.Width / 2.0);
        Canvas.SetTop(ghost, worldPoint.Y - ghost.Height / 2.0);
        _dragFeedbackCanvas.Children.Add(ghost);

        if (_currentDropTarget is not null)
        {
            var t = _currentDropTarget;
            var accentBrush = t.IsNoOp
                ? new SolidColorBrush(Color.FromArgb(150, 148, 163, 184))
                : (t.Mode == ReparentAttachMode.AsLineNext ? MainEdgeBrush : BranchMainEdgeBrush);

            if (t.IsGapIndicator)
            {
                var guideLine = new Line
                {
                    X1 = t.IndicatorMinX,
                    Y1 = t.IndicatorY,
                    X2 = t.IndicatorMaxX,
                    Y2 = t.IndicatorY,
                    Stroke = accentBrush,
                    StrokeThickness = t.IsNoOp ? 2.0 : 3.2,
                    StrokeDashArray = t.IsNoOp ? [4, 3] : null,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                _dragFeedbackCanvas.Children.Add(guideLine);

                double dotR = t.IsNoOp ? 3.5 : 4.8;
                var dot = new Ellipse { Width = dotR * 2, Height = dotR * 2, Fill = accentBrush };
                Canvas.SetLeft(dot, t.IndicatorMinX - dotR);
                Canvas.SetTop(dot, t.IndicatorY - dotR);
                _dragFeedbackCanvas.Children.Add(dot);
            }
            else if (t.Mode == ReparentAttachMode.AsLineNext)
            {
                // 高亮目标节点右侧接续竖条与向右箭头
                var r = t.TargetBoxRect;
                var rightBar = new Line
                {
                    X1 = r.Right + 6,
                    Y1 = r.Top + 4,
                    X2 = r.Right + 6,
                    Y2 = r.Bottom - 4,
                    Stroke = accentBrush,
                    StrokeThickness = 3.5,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                _dragFeedbackCanvas.Children.Add(rightBar);

                var arrowLine = new Line
                {
                    X1 = r.Right + 6,
                    Y1 = r.CenterY,
                    X2 = r.Right + 34,
                    Y2 = r.CenterY,
                    Stroke = accentBrush,
                    StrokeThickness = 2.8
                };
                _dragFeedbackCanvas.Children.Add(arrowLine);

                var arrowHead = BuildArrowHead(
                    new LayoutPoint(r.Right + 6, r.CenterY),
                    new LayoutPoint(r.Right + 36, r.CenterY),
                    accentBrush,
                    8.0);
                if (arrowHead is not null)
                    _dragFeedbackCanvas.Children.Add(arrowHead);
            }
            else
            {
                // 高亮目标节点主体边框（挂为子线）
                var r = t.TargetBoxRect;
                var highlight = new Border
                {
                    Width = r.Width + 8,
                    Height = r.Height + 8,
                    CornerRadius = new CornerRadius(12),
                    BorderBrush = accentBrush,
                    BorderThickness = new Thickness(2.8),
                    Background = new SolidColorBrush(Color.FromArgb(28, 13, 148, 136))
                };
                Canvas.SetLeft(highlight, r.Left - 4);
                Canvas.SetTop(highlight, r.Top - 4);
                _dragFeedbackCanvas.Children.Add(highlight);
            }

            // 操作提示胶囊标签
            var tipBadge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                Background = accentBrush,
                Child = new TextBlock
                {
                    Text = t.Label,
                    FontFamily = new FontFamily(_layoutEngine.Config.FontFamily),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White
                }
            };
            Canvas.SetLeft(tipBadge, worldPoint.X + 14);
            Canvas.SetTop(tipBadge, worldPoint.Y - ghost.Height / 2.0 - 26);
            _dragFeedbackCanvas.Children.Add(tipBadge);
        }
        else
        {
            var hintBadge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                Background = new SolidColorBrush(Color.FromArgb(215, 71, 85, 105)),
                Child = new TextBlock
                {
                    Text = "拖到节点主体(挂子线) / 节点右侧(横向延续) / 子线缝隙(调序)",
                    FontFamily = new FontFamily(_layoutEngine.Config.FontFamily),
                    FontSize = 10.5,
                    Foreground = Brushes.White
                }
            };
            Canvas.SetLeft(hintBadge, worldPoint.X + 14);
            Canvas.SetTop(hintBadge, worldPoint.Y - ghost.Height / 2.0 - 26);
            _dragFeedbackCanvas.Children.Add(hintBadge);
        }
    }

    private void ClearBranchReorderFeedback()
    {
        _reorderingBranch = null;
        _draggedSubtreeIds.Clear();
        _currentDropTarget = null;
        _dragFeedbackCanvas.Children.Clear();
    }

    private static string ShortenTitle(string text, int maxLen = 12)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "未命名节点";
        var firstLine = text.Split('\n')[0].Trim();
        return firstLine.Length <= maxLen ? firstLine : firstLine[..maxLen] + "…";
    }

    private static void RenderEdges(Canvas layer, IReadOnlyList<EdgeRoute> edges)
    {
        layer.Children.Clear();

        foreach (var edge in edges)
        {
            if (edge.Points.Count < 2)
                continue;

            var (brush, thickness, arrowSize) = edge.IsCollapsedBypass
                ? (ConclusionBypassEdgeBrush, edge.Kind == EdgeKind.BranchFork ? 1.85 : 2.2, 6.4)
                : edge.Kind switch
                {
                    EdgeKind.MainLine => (MainEdgeBrush, 2.6, 7.6),
                    EdgeKind.BranchMainLine => (BranchMainEdgeBrush, 2.1, 6.6),
                    _ => (BranchForkEdgeBrush, 1.65, 5.8)
                };

            var path = new Path
            {
                Stroke = brush,
                StrokeThickness = thickness,
                StrokeDashArray = edge.IsCollapsedBypass ? [5, 3] : null,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Data = BuildRoundedOrthogonalGeometry(edge.Points, cornerRadius: 9.0)
            };
            layer.Children.Add(path);

            var end = edge.Points[^1];
            var prev = edge.Points[^2];
            var arrow = BuildArrowHead(prev, end, brush, arrowSize);
            if (arrow is not null)
                layer.Children.Add(arrow);
        }
    }

    private static PathGeometry BuildRoundedOrthogonalGeometry(IReadOnlyList<LayoutPoint> pts, double cornerRadius)
    {
        var figure = new PathFigure
        {
            StartPoint = new Point(pts[0].X, pts[0].Y),
            IsClosed = false,
            IsFilled = false
        };

        if (pts.Count == 2)
        {
            figure.Segments.Add(new LineSegment(new Point(pts[1].X, pts[1].Y), true));
            return new PathGeometry([figure]);
        }

        for (int i = 1; i < pts.Count - 1; i++)
        {
            var pPrev = new Point(pts[i - 1].X, pts[i - 1].Y);
            var pCurr = new Point(pts[i].X, pts[i].Y);
            var pNext = new Point(pts[i + 1].X, pts[i + 1].Y);

            Vector vIn = pCurr - pPrev;
            Vector vOut = pNext - pCurr;
            double lenIn = vIn.Length;
            double lenOut = vOut.Length;

            if (lenIn < 0.5 || lenOut < 0.5)
            {
                figure.Segments.Add(new LineSegment(pCurr, true));
                continue;
            }

            double r = Math.Min(cornerRadius, Math.Min(lenIn, lenOut) / 2.0);
            vIn.Normalize();
            vOut.Normalize();

            var cornerStart = pCurr - vIn * r;
            var cornerEnd = pCurr + vOut * r;

            figure.Segments.Add(new LineSegment(cornerStart, true));
            figure.Segments.Add(new QuadraticBezierSegment(pCurr, cornerEnd, true));
        }

        var last = pts[^1];
        figure.Segments.Add(new LineSegment(new Point(last.X, last.Y), true));
        return new PathGeometry([figure]);
    }

    private static Polygon? BuildArrowHead(LayoutPoint from, LayoutPoint to, Brush brush, double size)
    {
        Vector dir = new(to.X - from.X, to.Y - from.Y);
        if (dir.Length < 1.0)
            return null;

        dir.Normalize();
        Vector perp = new(-dir.Y, dir.X);

        var tip = new Point(to.X, to.Y);
        var left = tip - dir * size + perp * (size * 0.48);
        var right = tip - dir * size - perp * (size * 0.48);

        return new Polygon
        {
            Fill = brush,
            Points = [tip, left, right]
        };
    }

    private void ShowRadialMenuForNode(WorkflowNode node)
    {
        if (_lastLayout is null || !_lastLayout.NodeBoxesById.TryGetValue(node.Id, out var box))
            return;

        var card = _nodeCards.GetValueOrDefault(node.Id);
        _radialOverlay.ShowForNode(node, WorldRectToScreen(box.Rect), card?.BorderBrush, RadialContentBounds(card));
    }

    private void UpdateRadialMenuPositionIfVisible()
    {
        if (_radialOverlay.IsMenuVisible && _radialOverlay.TargetNode is WorkflowNode target)
        {
            if (_editingNodeId == target.Id || _lastLayout is null || !_lastLayout.NodeBoxesById.TryGetValue(target.Id, out var box))
            {
                HideRadialMenuImmediately();
                return;
            }
            var card = _nodeCards.GetValueOrDefault(target.Id);
            _radialOverlay.UpdatePlacement(WorldRectToScreen(box.Rect), card?.BorderBrush, RadialContentBounds(card));
        }
    }

    private Rect RadialContentBounds(NodeCard? card)
    {
        // 外露标签参与留白和命中排除，圆心仍取节点本体的中心。
        var bounds = card is null ? Rect.Empty : VisualTreeHelper.GetDescendantBounds(card);
        if (!bounds.IsEmpty)
            bounds.Scale(CurrentZoom, CurrentZoom);
        return bounds;
    }

    private void ScheduleHideRadialMenu()
    {
        if (!_radialOverlay.IsMenuVisible)
            return;
        _hoverCloseTimer.Stop();
        _hoverCloseTimer.Start();
    }

    private void HideRadialMenuImmediately()
    {
        _hoverCloseTimer.Stop();
        _radialOverlay.Hide();
    }

    private void OnRadialActionInvoked(object? sender, RadialMenuInvocation args)
    {
        switch (args.Action)
        {
            case RadialMenuAction.AddMain:
                InsertMainNode(args.Node);
                break;
            case RadialMenuAction.AddBranch:
                AddBranchNode(args.Node);
                break;
            case RadialMenuAction.ConvertNodeType when args.TargetNodeType is NodeType targetType:
                ConvertNodeType(args.Node, targetType);
                break;
            case RadialMenuAction.InsertFile:
                InsertFilesToNode(args.Node);
                break;
            case RadialMenuAction.ToggleCollapse:
                ToggleCollapseNode(args.Node);
                break;
            case RadialMenuAction.Delete:
                DeleteNode(args.Node);
                break;
        }
    }

    private void ConvertNodeType(WorkflowNode node, NodeType targetType)
    {
        if (_session is null || node.NodeType == targetType)
            return;

        CommitActiveEdit();
        HideRadialMenuImmediately();

        _session.UndoRedo.Execute(new ConvertNodeTypeCommand(node, targetType));

        var displayName = NodeBehaviorRegistry.Get(targetType).DisplayName;
        if (!node.IsVisibleInLayout)
        {
            _session.SelectedNodeId = node.FindNearestVisibleAncestor()?.Id;
            StatusMessageRequested?.Invoke(this, $"已转换为{displayName}（因上级已折叠，已自动收起）");
        }
        else
        {
            _session.SelectedNodeId = node.Id;
            StatusMessageRequested?.Invoke(this, $"已转换为{displayName}");
        }

        RebuildLayoutAndRender();
    }

    private void InsertFilesToNode(WorkflowNode node)
    {
        if (_session is null)
            return;

        CommitActiveEdit();
        HideRadialMenuImmediately();

        var dlg = new OpenFileDialog
        {
            Title = "选择要插入超链接的文件",
            Filter = "所有文件 (*.*)|*.*",
            Multiselect = true
        };

        if (dlg.ShowDialog(Window.GetWindow(this)) != true || dlg.FileNames.Length == 0)
            return;

        AddFilesToNode(node, dlg.FileNames);
    }

    private void AddFilesToNode(WorkflowNode node, IEnumerable<string> filePaths)
    {
        if (_session is null)
            return;

        CommitActiveEdit();
        HideRadialMenuImmediately();

        int added = 0;
        foreach (var path in filePaths)
        {
            if (string.IsNullOrWhiteSpace(path))
                continue;

            var attachment = new FileAttachment
            {
                DisplayName = IOPath.GetFileName(path),
                FilePath = path
            };
            _session.UndoRedo.Execute(new AddAttachmentCommand(node, attachment));
            added++;
        }

        if (added > 0)
        {
            _session.SelectedNodeId = node.Id;
            StatusMessageRequested?.Invoke(this, $"已插入 {added} 个文件超链接");
            RebuildLayoutAndRender();
        }
    }

    private void RemoveAttachmentFromNode(WorkflowNode node, FileAttachment attachment)
    {
        if (_session is null)
            return;

        CommitActiveEdit();
        HideRadialMenuImmediately();
        _session.UndoRedo.Execute(new RemoveAttachmentCommand(node, attachment));
        StatusMessageRequested?.Invoke(this, $"已移除文件链接：{attachment.DisplayName}");
        RebuildLayoutAndRender();
    }

    private void OpenAttachment(FileAttachment attachment)
    {
        if (string.IsNullOrWhiteSpace(attachment.FilePath))
            return;

        string resolvedPath = attachment.FilePath;
        if (!IOPath.IsPathRooted(resolvedPath) && _session?.FilePath is string docPath && !string.IsNullOrWhiteSpace(docPath))
        {
            var docDir = IOPath.GetDirectoryName(docPath);
            if (!string.IsNullOrWhiteSpace(docDir))
                resolvedPath = IOPath.GetFullPath(IOPath.Combine(docDir, resolvedPath));
        }

        if (!IOFile.Exists(resolvedPath) && !IODirectory.Exists(resolvedPath))
        {
            StatusMessageRequested?.Invoke(this, $"找不到文件：{resolvedPath}");
            MessageBox.Show(
                Window.GetWindow(this),
                $"无法找到目标文件，可能已被移动或删除：\n{resolvedPath}",
                "打开文件失败",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(resolvedPath)
            {
                UseShellExecute = true
            });
            StatusMessageRequested?.Invoke(this, $"已打开：{attachment.DisplayName}");
        }
        catch (Exception ex)
        {
            StatusMessageRequested?.Invoke(this, $"打开文件失败：{ex.Message}");
            MessageBox.Show(
                Window.GetWindow(this),
                $"打开文件失败：{ex.Message}",
                "打开文件失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void InsertMainNode(WorkflowNode afterNode)
    {
        if (_session is null)
            return;

        CommitActiveEdit();
        HideRadialMenuImmediately();

        var cmd = new InsertMainNodeCommand(afterNode);
        _session.UndoRedo.Execute(cmd);
        _session.SelectedNodeId = cmd.CreatedNode.Id;
        RebuildLayoutAndRender();
        BeginEditNode(cmd.CreatedNode.Id, selectAll: true);
    }

    private void AddBranchNode(WorkflowNode parentNode)
    {
        if (_session is null)
            return;

        CommitActiveEdit();
        HideRadialMenuImmediately();

        var cmd = new AddBranchNodeCommand(parentNode, "子任务节点");
        _session.UndoRedo.Execute(cmd);
        _session.SelectedNodeId = cmd.CreatedNode.Id;
        RebuildLayoutAndRender();
        BeginEditNode(cmd.CreatedNode.Id, selectAll: true);
    }

    private void ToggleCollapseNode(WorkflowNode node)
    {
        if (_session is null || !node.CanCollapse)
            return;

        CommitActiveEdit();
        HideRadialMenuImmediately();

        _session.UndoRedo.Execute(new ToggleCollapseCommand(node));
        RebuildLayoutAndRender();
    }

    private void DeleteNode(WorkflowNode node)
    {
        if (_session is null)
            return;

        CommitActiveEdit();
        HideRadialMenuImmediately();

        var fallbackSelect = node.FindNearestVisibleAncestor()?.Id;
        _session.UndoRedo.Execute(new DeleteNodeCommand(_session.Document, node));
        _session.SelectedNodeId = fallbackSelect;
        RebuildLayoutAndRender();
    }

    private void BeginEditNode(Guid nodeId, bool selectAll)
    {
        if (_nodeCards.TryGetValue(nodeId, out var card))
        {
            card.BeginEdit(selectAll);
        }
    }

    private void ToggleCompletionForNode(WorkflowNode node)
    {
        if (_session is null)
            return;

        if (!node.CanSwitchStatus)
        {
            StatusMessageRequested?.Invoke(this, $"{node.Behavior.DisplayName}不可切换状态");
            return;
        }

        CommitActiveEdit();
        HideRadialMenuImmediately();

        var lineHead = node.GetLineHead();
        var (nextStatus, skippedCompleted) = lineHead.GetNextCycledStatus();

        _session.UndoRedo.Execute(new SetLineStatusCommand(lineHead, nextStatus));

        int onHoldCount = lineHead.CountOnHoldDescendantLines();
        string toast = nextStatus switch
        {
            LineStatus.Completed when onHoldCount > 0 => $"已将该线标记为「已完成，{onHoldCount}项搁置」",
            LineStatus.Completed => "已将该线标记为「已完成」",
            LineStatus.OnHold when skippedCompleted =>
                $"存在 {lineHead.CountIncompleteDescendantLines()} 条进行中子线，跳过「已完成」切换为「已搁置」",
            LineStatus.OnHold => "已将该线标记为「已搁置」",
            _ => "已将该线切换为「进行中」"
        };
        StatusMessageRequested?.Invoke(this, toast);
        RebuildLayoutAndRender();
    }

    private void SelectNode(Guid? id)
    {
        if (_session is null || _session.SelectedNodeId == id)
            return;

        if (_session.SelectedNodeId is Guid previous && _nodeCards.TryGetValue(previous, out var oldCard))
            oldCard.SetSelected(false);
        _session.SelectedNodeId = id;
        if (id is Guid next && _nodeCards.TryGetValue(next, out var newCard))
            newCard.SetSelected(true);
        ViewportStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnViewportPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_session is null)
            return;

        if (e.ChangedButton == MouseButton.Right || e.ChangedButton == MouseButton.Middle)
        {
            if (_editingNodeId.HasValue && e.ChangedButton == MouseButton.Right &&
                IsDescendantOfTextBox(e.OriginalSource as DependencyObject))
            {
                return;
            }

            CommitActiveEdit();
            HideRadialMenuImmediately();
            Focus();

            _isPanning = true;
            _panMoved = false;
            _panStartScreen = e.GetPosition(this);
            _panStartX = _session.Document.ViewportPanX;
            _panStartY = _session.Document.ViewportPanY;
            CaptureMouse();
            Cursor = Cursors.ScrollAll;
            e.Handled = true;
        }
    }

    private void OnViewportMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_session is null)
            return;

        if (e.ChangedButton == MouseButton.Left && ReferenceEquals(e.OriginalSource, this))
        {
            CommitActiveEdit();
            HideRadialMenuImmediately();
            Focus();

            SelectNode(null);
            e.Handled = true;
        }
    }

    private void OnViewportMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPanning || _session is null)
            return;

        var current = e.GetPosition(this);
        Vector delta = current - _panStartScreen;
        if (!_panMoved && delta.Length >= 3.0)
            _panMoved = true;

        if (_panMoved)
        {
            _session.Document.ViewportPanX = _panStartX + delta.X;
            _session.Document.ViewportPanY = _panStartY + delta.Y;
            ApplyWorldTransformFromDocument();
        }
    }

    private void OnViewportMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPanning)
            return;

        _isPanning = false;
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        Cursor = Cursors.Arrow;
        e.Handled = true;
    }

    private void OnViewportMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_session is null)
            return;

        if (_editingNodeId.HasValue && IsDescendantOfTextBox(e.OriginalSource as DependencyObject))
            return;

        e.Handled = true;
        HideRadialMenuImmediately();

        var mousePos = e.GetPosition(this);
        var worldBefore = ScreenToWorld(mousePos);

        double factor = e.Delta > 0 ? 1.12 : 1.0 / 1.12;
        double newZoom = Math.Clamp(_session.Document.ViewportZoom * factor, 0.25, 2.5);

        _session.Document.ViewportZoom = newZoom;
        _session.Document.ViewportPanX = mousePos.X - worldBefore.X * newZoom;
        _session.Document.ViewportPanY = mousePos.Y - worldBefore.Y * newZoom;

        ApplyWorldTransformFromDocument();
        ViewportStateChanged?.Invoke(this, ZoomChanged);
    }

    private void ApplyWorldTransformFromDocument()
    {
        if (_session is null)
            return;

        var doc = _session.Document;
        double zoom = doc.ViewportZoom;
        _worldTransform.Matrix = new Matrix(zoom, 0, 0, zoom, doc.ViewportPanX, doc.ViewportPanY);
        double step = 28 * zoom;
        if (step < 12)
            step = Math.Max(12, step * 2);
        if (_gridStep != step)
        {
            _gridStep = step;
            _gridRow = null;
            InvalidateVisual();
        }
        // 左、上边缘保留部分可见的点，其余位置按一个网格周期平移。
        _gridOffset.X = Phase(doc.ViewportPanX, 1.2);
        _gridOffset.Y = Phase(doc.ViewportPanY, 0.75);

        double Phase(double pan, double margin) => ((pan + margin) % step + step) % step - margin;
    }

    private Point ScreenToWorld(Point screenPoint)
    {
        if (_session is null)
            return screenPoint;

        double zoom = _session.Document.ViewportZoom;
        return new Point(
            (screenPoint.X - _session.Document.ViewportPanX) / zoom,
            (screenPoint.Y - _session.Document.ViewportPanY) / zoom);
    }

    private Rect WorldRectToScreen(LayoutRect rect)
    {
        if (_session is null)
            return new Rect(rect.X, rect.Y, rect.Width, rect.Height);

        double zoom = _session.Document.ViewportZoom;
        double sx = rect.X * zoom + _session.Document.ViewportPanX;
        double sy = rect.Y * zoom + _session.Document.ViewportPanY;
        return new Rect(sx, sy, rect.Width * zoom, rect.Height * zoom);
    }

    private static bool IsDescendantOfTextBox(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is TextBox)
                return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

}
