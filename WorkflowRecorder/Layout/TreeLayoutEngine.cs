using WorkflowRecorder.Models;

namespace WorkflowRecorder.Layout;

public sealed class TreeLayoutEngine
{
    private readonly ITextMeasurer _measurer;

    public TreeLayoutEngine(ITextMeasurer measurer, LayoutConfig? config = null)
    {
        _measurer = measurer;
        Config = config ?? new LayoutConfig();
    }

    public LayoutConfig Config { get; }

    public DocumentLayoutResult ComputeLayout(
        WorkflowDocument document,
        double viewportWidth,
        double viewportHeight,
        Guid? editingNodeId = null,
        string? editingTextOverride = null)
    {
        double safeViewportW = viewportWidth > 100 ? viewportWidth : 1200;
        double safeViewportH = viewportHeight > 100 ? viewportHeight : 800;

        var rawTimelines = new List<TimelineLayoutResult>(document.Timelines.Count);
        foreach (var timeline in document.Timelines)
        {
            rawTimelines.Add(LayoutSingleTimeline(
                timeline,
                safeViewportW,
                safeViewportH,
                editingNodeId,
                editingTextOverride));
        }

        var resolvedTimelines = ResolveTimelineCollisions(rawTimelines);

        var nodeBoxesById = new Dictionary<Guid, NodeLayoutBox>();
        var allEdges = new List<EdgeRoute>();
        LayoutRect? totalBounds = null;

        foreach (var tl in resolvedTimelines)
        {
            foreach (var box in tl.Nodes)
            {
                nodeBoxesById[box.Node.Id] = box;
            }
            allEdges.AddRange(tl.Edges);
            totalBounds = totalBounds is null ? tl.Bounds : LayoutRect.Union(totalBounds.Value, tl.Bounds);
        }

        return new DocumentLayoutResult
        {
            Timelines = resolvedTimelines,
            NodeBoxesById = nodeBoxesById,
            AllEdges = allEdges,
            TotalBounds = totalBounds ?? new LayoutRect(0, 0, 0, 0)
        };
    }

    public List<(TimelineGraph Timeline, double OldX, double OldY, double NewX, double NewY)> ComputeAutoArrangeMoves(
        DocumentLayoutResult layoutResult)
    {
        var moves = new List<(TimelineGraph, double, double, double, double)>();
        if (layoutResult.Timelines.Count == 0)
            return moves;

        var ordered = layoutResult.Timelines
            .OrderBy(t => t.Timeline.OriginY)
            .ThenBy(t => t.Timeline.OriginX)
            .ToList();

        double alignX = ordered.Min(t => t.Timeline.OriginX);
        double cursorTop = ordered[0].Bounds.Top;

        foreach (var tl in ordered)
        {
            double originOffsetFromTop = tl.EffectiveOriginY - tl.Bounds.Top;
            double newOriginX = alignX;
            double newOriginY = cursorTop + originOffsetFromTop;

            if (Math.Abs(tl.Timeline.OriginX - newOriginX) > 0.5 ||
                Math.Abs(tl.Timeline.OriginY - newOriginY) > 0.5)
            {
                moves.Add((tl.Timeline, tl.Timeline.OriginX, tl.Timeline.OriginY, newOriginX, newOriginY));
            }

            cursorTop += tl.Bounds.Height + Config.TimelineVGap;
        }

        return moves;
    }

    private TimelineLayoutResult LayoutSingleTimeline(
        TimelineGraph timeline,
        double viewportWidth,
        double viewportHeight,
        Guid? editingNodeId,
        string? editingTextOverride)
    {
        var (rootChain, _) = ProjectChain(timeline.Root, isTopMainLine: true, insideCollapsedRegion: false);
        if (rootChain is null || rootChain.Nodes.Count == 0)
        {
            rootChain = new ProjectedChain();
            rootChain.Nodes.Add(new ProjectedNode { Node = timeline.Root });
        }

        var nodeMetrics = new Dictionary<Guid, NodeMeasureInfo>();
        var chainMetrics = new Dictionary<Guid, ChainMeasureInfo>();

        MeasureChainRecursive(
            rootChain,
            isTopMainLine: true,
            viewportWidth,
            viewportHeight,
            editingNodeId,
            editingTextOverride,
            nodeMetrics,
            chainMetrics);

        var boxes = new List<NodeLayoutBox>();
        var edges = new List<EdgeRoute>();

        PlaceChainRecursive(
            rootChain,
            isTopMainLine: true,
            timeline,
            timeline.OriginX,
            timeline.OriginY,
            nodeMetrics,
            chainMetrics,
            boxes,
            edges);

        LayoutRect bounds = boxes[0].Rect;
        for (int i = 1; i < boxes.Count; i++)
        {
            bounds = LayoutRect.Union(bounds, boxes[i].Rect);
        }

        return new TimelineLayoutResult
        {
            Timeline = timeline,
            EffectiveOriginX = timeline.OriginX,
            EffectiveOriginY = timeline.OriginY,
            Bounds = bounds,
            Nodes = boxes,
            Edges = edges
        };
    }

    private static (ProjectedChain? PrimaryChain, List<ProjectedChain> HoistedBranches) ProjectChain(
        WorkflowNode chainHead,
        bool isTopMainLine,
        bool insideCollapsedRegion)
    {
        ProjectedChain? primaryChain = null;
        ProjectedNode? lastVisible = null;
        var hoistedBranches = new List<ProjectedChain>();

        bool horizontalHidden = insideCollapsedRegion;
        bool skippedSinceLastVisible = false;

        var cursor = chainHead;
        while (cursor is not null)
        {
            bool isSelfVisible = !horizontalHidden || cursor.Behavior.SurvivesAncestorCollapse;

            if (isSelfVisible)
            {
                var projNode = new ProjectedNode
                {
                    Node = cursor,
                    IsForcedVisible = horizontalHidden,
                    IncomingHorizontalBypass = lastVisible is not null && skippedSinceLastVisible
                };

                primaryChain ??= new ProjectedChain
                {
                    IncomingBypass = insideCollapsedRegion || skippedSinceLastVisible
                };
                primaryChain.Nodes.Add(projNode);
                lastVisible = projNode;
                skippedSinceLastVisible = false;

                bool branchesHidden = horizontalHidden || cursor.IsCollapsed;
                foreach (var branchHead in cursor.Branches)
                {
                    var (subPrimary, subHoisted) = ProjectChain(
                        branchHead,
                        isTopMainLine: false,
                        insideCollapsedRegion: branchesHidden);

                    if (subPrimary is not null)
                    {
                        if (branchesHidden)
                            subPrimary.IncomingBypass = true;
                        projNode.Branches.Add(subPrimary);
                    }

                    foreach (var hoisted in subHoisted)
                    {
                        hoisted.IncomingBypass = true;
                        projNode.Branches.Add(hoisted);
                    }
                }

                if (!isTopMainLine && cursor.IsCollapsed)
                {
                    horizontalHidden = true;
                    skippedSinceLastVisible = true;
                }
            }
            else
            {
                skippedSinceLastVisible = true;

                foreach (var branchHead in cursor.Branches)
                {
                    var (subPrimary, subHoisted) = ProjectChain(
                        branchHead,
                        isTopMainLine: false,
                        insideCollapsedRegion: true);

                    if (subPrimary is not null)
                    {
                        subPrimary.IncomingBypass = true;
                        if (lastVisible is not null)
                            lastVisible.Branches.Add(subPrimary);
                        else
                            hoistedBranches.Add(subPrimary);
                    }

                    foreach (var hoisted in subHoisted)
                    {
                        hoisted.IncomingBypass = true;
                        if (lastVisible is not null)
                            lastVisible.Branches.Add(hoisted);
                        else
                            hoistedBranches.Add(hoisted);
                    }
                }
            }

            cursor = cursor.MainNext;
        }

        return (primaryChain, hoistedBranches);
    }

    private ChainMeasureInfo MeasureChainRecursive(
        ProjectedChain chain,
        bool isTopMainLine,
        double viewportWidth,
        double viewportHeight,
        Guid? editingNodeId,
        string? editingTextOverride,
        Dictionary<Guid, NodeMeasureInfo> nodeMetrics,
        Dictionary<Guid, ChainMeasureInfo> chainMetrics)
    {
        double hGap = isTopMainLine ? Config.MainHGap : Config.BranchHGap;

        double maxHalfH = 0;
        double maxBranchBlockHeight = 0;
        double nodeCursorX = 0;
        double prevBranchesMaxRight = 0;
        bool hasAnyPrevBranches = false;
        double lastNodeRight = 0;

        foreach (var projNode in chain.Nodes)
        {
            var node = projNode.Node;
            bool isEditing = editingNodeId.HasValue && editingNodeId.Value == node.Id;
            string text = isEditing && editingTextOverride is not null ? editingTextOverride : node.Text;
            var info = MeasureNode(node, text, viewportWidth, viewportHeight, isEditing);

            bool hasBranches = projNode.Branches.Count > 0;
            double maxBranchW = 0;
            double branchesTotalH = 0;

            if (hasBranches)
            {
                for (int i = 0; i < projNode.Branches.Count; i++)
                {
                    var branchChain = projNode.Branches[i];
                    var branchMeasure = MeasureChainRecursive(
                        branchChain,
                        isTopMainLine: false,
                        viewportWidth,
                        viewportHeight,
                        editingNodeId,
                        editingTextOverride,
                        nodeMetrics,
                        chainMetrics);

                    maxBranchW = Math.Max(maxBranchW, branchMeasure.Width);
                    branchesTotalH += branchMeasure.TotalHeight;
                    if (i > 0)
                        branchesTotalH += Config.BranchVGap;
                }
            }

            double localX = hasBranches && hasAnyPrevBranches
                ? Math.Max(nodeCursorX, prevBranchesMaxRight + hGap)
                : nodeCursorX;

            info.LocalX = localX;
            nodeMetrics[node.Id] = info;

            lastNodeRight = localX + info.Width;
            nodeCursorX = lastNodeRight + hGap;
            maxHalfH = Math.Max(maxHalfH, info.Height / 2.0);

            if (hasBranches)
            {
                double thisBranchesRight = localX + Config.MainBranchIndentX + maxBranchW;
                prevBranchesMaxRight = Math.Max(prevBranchesMaxRight, thisBranchesRight);
                maxBranchBlockHeight = Math.Max(maxBranchBlockHeight, branchesTotalH);
                hasAnyPrevBranches = true;
            }
        }

        double totalWidth = Math.Max(lastNodeRight, prevBranchesMaxRight);
        double maxBottomExtent = hasAnyPrevBranches
            ? maxHalfH + Config.MainBranchStartVGap + maxBranchBlockHeight
            : maxHalfH;

        var result = new ChainMeasureInfo
        {
            Width = totalWidth,
            TopExtent = maxHalfH,
            BottomExtent = maxBottomExtent
        };
        chainMetrics[chain.HeadNodeId] = result;
        return result;
    }

    private NodeLayoutBox PlaceChainRecursive(
        ProjectedChain chain,
        bool isTopMainLine,
        TimelineGraph timeline,
        double startX,
        double lineCenterY,
        Dictionary<Guid, NodeMeasureInfo> nodeMetrics,
        Dictionary<Guid, ChainMeasureInfo> chainMetrics,
        List<NodeLayoutBox> boxes,
        List<EdgeRoute> edges)
    {
        var chainInfo = chainMetrics[chain.HeadNodeId];
        double chainRowBottom = lineCenterY + chainInfo.TopExtent;
        NodeLayoutBox? firstBox = null;
        NodeLayoutBox? prevBox = null;

        foreach (var projNode in chain.Nodes)
        {
            var cursor = projNode.Node;
            var info = nodeMetrics[cursor.Id];
            var rect = new LayoutRect(
                startX + info.LocalX,
                lineCenterY - info.Height / 2.0,
                info.Width,
                info.Height);

            var box = new NodeLayoutBox
            {
                Node = cursor,
                Timeline = timeline,
                Rect = rect,
                IsTruncated = info.IsTruncated,
                FullMeasuredWidth = info.FullWidth,
                FullMeasuredHeight = info.FullHeight,
                IsForcedVisibleThroughCollapse = projNode.IsForcedVisible
            };

            boxes.Add(box);
            firstBox ??= box;

            if (prevBox is not null)
            {
                edges.Add(new EdgeRoute
                {
                    FromNodeId = prevBox.Node.Id,
                    ToNodeId = box.Node.Id,
                    Kind = isTopMainLine ? EdgeKind.MainLine : EdgeKind.BranchMainLine,
                    IsCollapsedBypass = projNode.IncomingHorizontalBypass,
                    Points =
                    [
                        new LayoutPoint(prevBox.Rect.Right, lineCenterY),
                        new LayoutPoint(box.Rect.Left, lineCenterY)
                    ]
                });
            }

            if (projNode.Branches.Count > 0)
            {
                double trunkX = Math.Min(rect.Left + Config.MainBranchTrunkOffsetX, rect.CenterX);
                double branchStartX = rect.Left + Config.MainBranchIndentX;
                double branchCursorTop = chainRowBottom + Config.MainBranchStartVGap;

                foreach (var branchChain in projNode.Branches)
                {
                    var branchMeasure = chainMetrics[branchChain.HeadNodeId];
                    double childLineCenterY = branchCursorTop + branchMeasure.TopExtent;

                    var childHeadBox = PlaceChainRecursive(
                        branchChain,
                        isTopMainLine: false,
                        timeline,
                        branchStartX,
                        childLineCenterY,
                        nodeMetrics,
                        chainMetrics,
                        boxes,
                        edges);

                    edges.Add(new EdgeRoute
                    {
                        FromNodeId = cursor.Id,
                        ToNodeId = childHeadBox.Node.Id,
                        Kind = EdgeKind.BranchFork,
                        IsCollapsedBypass = branchChain.IncomingBypass,
                        Points =
                        [
                            new LayoutPoint(trunkX, rect.Bottom),
                            new LayoutPoint(trunkX, childHeadBox.Rect.CenterY),
                            new LayoutPoint(childHeadBox.Rect.Left, childHeadBox.Rect.CenterY)
                        ]
                    });

                    branchCursorTop += branchMeasure.TotalHeight + Config.BranchVGap;
                }
            }

            prevBox = box;
        }

        return firstBox!;
    }

    private NodeMeasureInfo MeasureNode(
        WorkflowNode node,
        string text,
        double viewportWidth,
        double viewportHeight,
        bool isEditing)
    {
        double maxExpandW = Math.Max(Config.MinExpandWidthThreshold, viewportWidth * Config.MaxExpandWidthRatio);
        double maxExpandH = Math.Max(Config.MinExpandHeightThreshold, viewportHeight * Config.MaxExpandHeightRatio);

        var natural = _measurer.MeasureText(text, Config.FontSize, Config.FontFamily, double.PositiveInfinity);
        double naturalBoxW = natural.Width + Config.NodePaddingX;
        double naturalBoxH = natural.Height + Config.NodePaddingY;

        if (!isEditing && node.IsCompactCollapsed)
        {
            double compactW = Math.Clamp(naturalBoxW, 116, 184);
            return new NodeMeasureInfo
            {
                Width = compactW,
                Height = 36,
                FullWidth = Math.Max(Config.MinNodeWidth, naturalBoxW),
                FullHeight = Math.Max(Config.MinNodeHeight, naturalBoxH),
                IsTruncated = false
            };
        }

        double attachmentExtraH = 0;
        double attachmentMinW = 0;
        if (node.Attachments.Count > 0)
        {
            attachmentExtraH = 8 + node.Attachments.Count * 22;
            double maxNameW = 0;
            foreach (var att in node.Attachments)
            {
                var nameSize = _measurer.MeasureText("📎 " + att.DisplayName, 11.5, Config.FontFamily, double.PositiveInfinity);
                maxNameW = Math.Max(maxNameW, Math.Min(260, nameSize.Width + 46));
            }
            attachmentMinW = maxNameW;
        }

        double measuredW;
        double measuredH;
        bool exceedsLimit;

        if (naturalBoxW <= maxExpandW && naturalBoxH <= maxExpandH)
        {
            measuredW = Math.Max(Config.MinNodeWidth, naturalBoxW);
            measuredH = Math.Max(Config.MinNodeHeight, naturalBoxH);
            exceedsLimit = false;
        }
        else
        {
            double wrapTextMaxW = Math.Max(100, maxExpandW - Config.NodePaddingX);
            var wrapped = _measurer.MeasureText(text, Config.FontSize, Config.FontFamily, wrapTextMaxW);
            double wrappedBoxW = Math.Max(Config.MinNodeWidth, Math.Min(maxExpandW, wrapped.Width + Config.NodePaddingX));
            double wrappedBoxH = Math.Max(Config.MinNodeHeight, wrapped.Height + Config.NodePaddingY);

            measuredW = wrappedBoxW;
            measuredH = wrappedBoxH;
            exceedsLimit = wrappedBoxH > maxExpandH;
        }

        if (exceedsLimit && !isEditing)
        {
            return new NodeMeasureInfo
            {
                Width = Math.Max(Config.TruncatedWidth, attachmentMinW),
                Height = Config.TruncatedHeight + attachmentExtraH,
                FullWidth = measuredW,
                FullHeight = measuredH + attachmentExtraH,
                IsTruncated = true
            };
        }

        if (isEditing && exceedsLimit)
        {
            double maxEditW = Math.Max(320, viewportWidth * 0.42);
            double maxEditH = Math.Max(160, viewportHeight * 0.32);
            return new NodeMeasureInfo
            {
                Width = Math.Max(Math.Min(maxEditW, Math.Max(measuredW, 300)), attachmentMinW),
                Height = Math.Min(maxEditH, measuredH) + attachmentExtraH,
                FullWidth = measuredW,
                FullHeight = measuredH + attachmentExtraH,
                IsTruncated = false
            };
        }

        return new NodeMeasureInfo
        {
            Width = Math.Max(measuredW, attachmentMinW),
            Height = measuredH + attachmentExtraH,
            FullWidth = Math.Max(measuredW, attachmentMinW),
            FullHeight = measuredH + attachmentExtraH,
            IsTruncated = false
        };
    }

    private List<TimelineLayoutResult> ResolveTimelineCollisions(List<TimelineLayoutResult> rawTimelines)
    {
        if (rawTimelines.Count <= 1)
            return rawTimelines;

        var bounds = rawTimelines.Select(t => t.Bounds).ToArray();
        ResolveTimelineBounds(bounds);
        for (int i = 0; i < bounds.Length; i++)
        {
            var timeline = rawTimelines[i];
            double dy = bounds[i].Top - timeline.Bounds.Top;
            if (dy != 0)
                rawTimelines[i] = ShiftTimelineResult(timeline, 0, dy);
        }
        return rawTimelines;
    }

    // 拖动预览和最终布局共用同一套避让规则，只需时间线的外接矩形。
    internal void ResolveTimelineBounds(LayoutRect[] bounds)
    {
        if (bounds.Length < 2)
            return;
        var order = Enumerable.Range(0, bounds.Length)
            .OrderBy(i => bounds[i].Top).ThenBy(i => bounds[i].Left).ToArray();

        for (int i = 1; i < order.Length; i++)
        {
            int index = order[i];
            var candidate = bounds[index];
            while (true)
            {
                double top = candidate.Top;
                for (int j = 0; j < i; j++)
                {
                    var other = bounds[order[j]];
                    if (candidate.Intersects(other, Config.TimelineVGap * 0.5))
                        top = Math.Max(top, other.Bottom + Config.TimelineVGap);
                }
                if (top <= candidate.Top)
                    break;
                candidate = candidate with { Y = top };
            }
            if (candidate.Top - bounds[index].Top >= 0.01)
                bounds[index] = candidate;
        }
    }

    private static TimelineLayoutResult ShiftTimelineResult(TimelineLayoutResult source, double dx, double dy)
    {
        var shiftedNodes = source.Nodes
            .Select(n => new NodeLayoutBox
            {
                Node = n.Node,
                Timeline = n.Timeline,
                Rect = n.Rect.Offset(dx, dy),
                IsTruncated = n.IsTruncated,
                FullMeasuredWidth = n.FullMeasuredWidth,
                FullMeasuredHeight = n.FullMeasuredHeight,
                IsForcedVisibleThroughCollapse = n.IsForcedVisibleThroughCollapse
            })
            .ToList();

        var shiftedEdges = source.Edges
            .Select(e => new EdgeRoute
            {
                FromNodeId = e.FromNodeId,
                ToNodeId = e.ToNodeId,
                Kind = e.Kind,
                IsCollapsedBypass = e.IsCollapsedBypass,
                Points = e.Points.Select(p => new LayoutPoint(p.X + dx, p.Y + dy)).ToList()
            })
            .ToList();

        return new TimelineLayoutResult
        {
            Timeline = source.Timeline,
            EffectiveOriginX = source.EffectiveOriginX + dx,
            EffectiveOriginY = source.EffectiveOriginY + dy,
            Bounds = source.Bounds.Offset(dx, dy),
            Nodes = shiftedNodes,
            Edges = shiftedEdges
        };
    }

    private sealed class ProjectedChain
    {
        public List<ProjectedNode> Nodes { get; } = [];
        public bool IncomingBypass { get; set; }
        public Guid HeadNodeId => Nodes[0].Node.Id;
    }

    private sealed class ProjectedNode
    {
        public required WorkflowNode Node { get; init; }
        public bool IsForcedVisible { get; init; }
        public bool IncomingHorizontalBypass { get; set; }
        public List<ProjectedChain> Branches { get; } = [];
    }

    private sealed class NodeMeasureInfo
    {
        public double Width { get; init; }
        public double Height { get; init; }
        public double FullWidth { get; init; }
        public double FullHeight { get; init; }
        public bool IsTruncated { get; init; }
        public double LocalX { get; set; }
    }

    private sealed class ChainMeasureInfo
    {
        public double Width { get; init; }
        public double TopExtent { get; init; }
        public double BottomExtent { get; init; }
        public double TotalHeight => TopExtent + BottomExtent;
    }
}
