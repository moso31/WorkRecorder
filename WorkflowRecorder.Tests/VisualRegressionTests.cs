using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WorkflowRecorder.Commands;
using WorkflowRecorder.Controls;
using WorkflowRecorder.Layout;
using WorkflowRecorder.Models;
using WorkflowRecorder.Services;
using Ellipse = System.Windows.Shapes.Ellipse;
using ShapePath = System.Windows.Shapes.Path;

namespace WorkflowRecorder.Tests;

internal static partial class Program
{
    private static void TestRoundedSectors()
    {
        const double corner = NodeCard.DefaultCornerRadius;
        foreach (double radius in new[] { 46.0, 80.0, 270.0 })
        foreach (int count in new[] { 4, 5 })
        {
            var roots = RadialMenuLayout.RootSectors(radius, count);
            foreach (var sector in roots.Concat(roots.Take(2).SelectMany(p => RadialMenuLayout.SubmenuSectors(p, 2))))
            {
                var rounded = sector.CreateGeometry(corner);
                var sharp = sector.CreateGeometry(0);
                var arcs = PathGeometry.CreateFromGeometry(rounded).Figures.Single().Segments.OfType<ArcSegment>().ToList();
                Assert(arcs.Count(a => a.Size == new Size(corner, corner)) == 4, "Each annular corner must have a circular fillet.");
                Assert(arcs.Any(a => a.Size.Width == sector.OuterRadius && a.SweepDirection == SweepDirection.Clockwise) &&
                       arcs.Any(a => a.Size.Width == sector.InnerRadius && a.SweepDirection == SweepDirection.Counterclockwise),
                       "The two long edges must remain concentric circular arcs.");
                Assert(rounded.FillContains(sector.LabelCenter) && !rounded.FillContains(new Point()) &&
                       !rounded.FillContains(RadialSector.Polar(sector.InnerRadius - 1, sector.MidAngle)) &&
                       !rounded.FillContains(RadialSector.Polar(sector.OuterRadius + 1, sector.MidAngle)),
                       "The sector should fill only its own radial band.");
                foreach (double edge in new[] { sector.InnerRadius + 0.5, sector.OuterRadius - 0.5 })
                foreach (double angle in new[] { sector.StartAngle + 0.1, sector.EndAngle - 0.1 })
                {
                    var nearCorner = RadialSector.Polar(edge, angle);
                    Assert(sharp.FillContains(nearCorner, 0.01, ToleranceType.Absolute) &&
                           !rounded.FillContains(nearCorner, 0.01, ToleranceType.Absolute), "The fillet must remove the sharp tip.");
                }
            }
        }
        foreach (var narrow in new[] { new RadialSector(70, 72, -12, 12), new RadialSector(70, 100, -1, 1) })
        {
            var filleted = narrow.CreateGeometry(corner);
            Assert(filleted.FillContains(narrow.LabelCenter) && filleted.GetArea() < narrow.CreateGeometry(0).GetArea(),
                "Fillets must fit a thin band or a narrow sweep without crossing.");
        }
    }

    private static void TestConcentricMenu()
    {
        using var host = new HwndSource(new HwndSourceParameters("ConcentricMenu") { Width = 1000, Height = 680, WindowStyle = 0 });
        var viewport = new TimelineViewport();
        host.RootVisual = viewport;
        foreach (double zoom in new[] { 0.5, 1.0, 2.0 })
        {
            var graph = new TimelineGraph { OriginX = 140, OriginY = 230 };
            if (zoom == 1)
                graph.Root.Branches.Add(new WorkflowNode { Kind = NodeKind.Branch, Status = LineStatus.Completed });
            graph.Root.Status = LineStatus.Completed;
            viewport.BindSession(new DocumentSession(new WorkflowDocument
                { Timelines = [graph], ViewportZoom = zoom, ViewportPanX = 0, ViewportPanY = 0 }));
            viewport.Measure(new Size(1000, 680));
            viewport.Arrange(new Rect(0, 0, 1000, 680));
            viewport.UpdateLayout();
            var card = Descendants(viewport).OfType<NodeCard>().Single(c => c.Node == graph.Root);
            Hover(card);
            viewport.UpdateLayout();
            var menu = Descendants(viewport).OfType<RadialMenuOverlay>().Single();
            var layer = (Canvas)menu.Children[0];
            var ring = layer.Children.OfType<Ellipse>().Single();
            var origin = layer.TranslatePoint(new Point(), viewport);
            var nodeCenter = card.TranslatePoint(new Point(card.ActualWidth / 2, card.ActualHeight / 2), viewport);
            Assert((origin - nodeCenter).Length < 0.01 && ring.Width == ring.Height && ring.StrokeDashArray.Count >= 2
                && Math.Abs(Canvas.GetLeft(ring) + ring.Width / 2) < 0.01 && Math.Abs(Canvas.GetTop(ring) + ring.Height / 2) < 0.01,
                "The dashed circle and both layers must be centered on the card body.");
            var badge = Descendants(card).OfType<Border>().Single(b => b.Child is TextBlock { Text: "✓ 已完成" });
            var badgePoint = badge.TranslatePoint(new Point(badge.ActualWidth / 2, 2), viewport);
            var badgeHit = viewport.InputHitTest(badgePoint);
            Assert(ReferenceEquals(badgeHit, badge) || ReferenceEquals(badgeHit, badge.Child), "The badge must be clickable in the menu's hole.");

            var roots = RadialMenuLayout.RootSectors((ring.Width - ring.StrokeThickness) / 2, graph.Root.CanCollapse ? 5 : 4);
            var primaryHits = CheckTargets(layer, roots);
            Hover(primaryHits[1]);
            viewport.UpdateLayout();
            var submenu = layer.Children.OfType<Canvas>().Single(c => c.IsHitTestVisible);
            CheckTargets(submenu, RadialMenuLayout.SubmenuSectors(roots[1], 2));
            var gap = RadialSector.Polar(roots[1].OuterRadius + 2.5, roots[1].MidAngle);
            Assert(viewport.InputHitTest(layer.TranslatePoint(gap, viewport)) is ShapePath { Cursor: null },
                "The gap between rings should keep the menu open without invoking an action.");

            List<ShapePath> CheckTargets(Canvas owner, RadialSector[] sectors)
            {
                var faces = owner.Children.OfType<Canvas>().Where(c => !c.IsHitTestVisible).ToArray();
                Assert(faces.Length == sectors.Length, "Unexpected number of annular buttons.");
                var hits = new List<ShapePath>();
                for (int i = 0; i < sectors.Length; i++)
                {
                    var surface = faces[i].Children.OfType<ShapePath>().Single();
                    var hit = viewport.InputHitTest(owner.TranslatePoint(sectors[i].LabelCenter, viewport)) as ShapePath;
                    Assert(hit is not null && ReferenceEquals(surface.Data, hit.Data), "Landing faces and fixed targets must use the same filleted outline.");
                    var cut = RadialSector.Polar(sectors[i].InnerRadius + 0.25, sectors[i].StartAngle + 0.1);
                    Assert(!ReferenceEquals(hit, viewport.InputHitTest(owner.TranslatePoint(cut, viewport))), "A rounded-off corner accepted a click.");
                    hits.Add(hit!);
                }
                return hits;
            }
        }
        static void Hover(UIElement element) =>
            element.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
    }

    private static void TestRadialLevelDuration()
    {
        var motion = new RadialMenuMotion();
        foreach (int milliseconds in new[] { 25, 500, 2500 })
        {
            var total = TimeSpan.FromMilliseconds(milliseconds);
            motion.ExpansionDuration = total;
            // 主环含圆环及 4 或 5 个按钮，子环有 2 个按钮，同时覆盖单元素的边界。
            foreach (int count in new[] { 5, 6, 2, 1 })
            {
                var level = motion.CreateExpansion(count);
                Assert(level.Timeline.Duration.TimeSpan == total, $"Wrong duration for {count} elements.");
                TimeSpan previousEnd = TimeSpan.Zero;
                foreach (ClockGroup element in level.Children)
                {
                    var scale = (DoubleAnimationUsingKeyFrames)element.Children[0].Timeline;
                    var end = scale.KeyFrames[^1].KeyTime.TimeSpan;
                    Assert(end > previousEnd && end <= total, "Elements should land in order within the level duration.");
                    previousEnd = end;
                }
                Assert(previousEnd == total, "The last element must use the full configured duration.");

                var face = new Border();
                var lastElement = (ClockGroup)level.Children[count - 1];
                RadialMenuMotion.AttachLanding(face, new Point(20, 15), 35, lastElement);
                var pose = (TransformGroup)face.RenderTransform;
                var fold = pose.Children.OfType<ScaleTransform>().Single();
                var roll = pose.Children.OfType<RotateTransform>().Last();
                var controller = level.Controller!;
                controller.Begin();
                controller.SeekAlignedToLastTick(TimeSpan.Zero, TimeSeekOrigin.BeginTime);
                Assert(face.Opacity == 0 && fold.ScaleX < 1 && roll.Angle < 35, "Landing must start faded and tilted.");
                controller.SeekAlignedToLastTick(total / 2, TimeSeekOrigin.BeginTime);
                Assert(face.Opacity > 0 && fold.ScaleX != 1, "The final element must still be moving halfway through.");
                controller.SeekAlignedToLastTick(total, TimeSeekOrigin.BeginTime);
                Assert(face.Opacity == 1 && fold.ScaleX == 1 && roll.Angle == 35, "The final pose must be level at the deadline.");
                controller.Remove();
            }
        }
    }

    private static void TestRadialDurationSettings()
    {
        static double Read(string json) => DeveloperSettings.Parse(json).RadialExpansionSeconds;
        Assert(Read("{}") == 0.5 && Read("""{"RadialExpansionSeconds":0}""") == 0.5,
            "Missing or invalid settings should default to half a second.");
        Assert(Read("""{"RadialExpansionSeconds":1.5,"RadialAnimationSpeedPercent":34}""") == 1.5,
            "The seconds value must take precedence over a legacy speed.");
        Assert(Read("""{"RadialAnimationSpeedPercent":34}""") == 0.725, "Legacy speed should preserve the old primary ring duration.");
        Assert(Read("""{"RadialAnimationSpeedPercent":1000}""") == 0.025 &&
               Read("""{"RadialAnimationSpeedPercent":10}""") == 2.5, "Both legacy slider endpoints must migrate.");
    }

    private static void TestCompletedMainPalette()
    {
        var timeline = new TimelineGraph();
        var next = new WorkflowNode { Text = "后续主线" };
        var branch = new WorkflowNode { Kind = NodeKind.Branch, Text = "分支" };
        timeline.Root.MainNext = next;
        timeline.Root.Branches.Add(branch);
        var doc = new WorkflowDocument { Timelines = [timeline] };
        doc.RebuildAllLinks();
        new SetLineStatusCommand(branch, LineStatus.Completed).Execute();
        Assert(timeline.Root.Status == LineStatus.Completed, "Completing the last branch should complete its main line.");

        var engine = new TreeLayoutEngine(new StubTextMeasurer());
        var boxes = engine.ComputeLayout(doc, 1000, 600).NodeBoxesById;
        var blue = Color.FromRgb(37, 99, 235);
        var green = Color.FromRgb(22, 163, 74);
        foreach (var node in new[] { timeline.Root, next, branch })
        {
            var card = new NodeCard(node, engine.Config);
            var accent = ((Grid)card.Child).Children.OfType<Border>().Single();
            foreach (bool selected in new[] { false, true })
            {
                card.UpdateFromLayout(boxes[node.Id], selected, showCompletionStatus: true);
                var border = node.Kind == NodeKind.Main ? blue : green;
                var body = node.Kind == NodeKind.Branch ? Color.FromRgb(240, 253, 244)
                    : selected ? Color.FromRgb(239, 246, 255) : Colors.White;
                Assert(ColorOf(card.BorderBrush) == border && ColorOf(accent.Background) == border && ColorOf(card.Background) == body,
                    $"Wrong completed card colors for {node.Text}, selected={selected}.");

                var badges = Descendants(card).OfType<Border>()
                    .Where(b => b.Child is TextBlock { Text: "✓ 已完成" } && b.Visibility == Visibility.Visible).ToList();
                Assert(badges.Count == (node.IsLineHead ? 1 : 0), "Only the line head should show the completion badge.");
                if (node.IsLineHead)
                {
                    var badge = badges.Single();
                    Assert(ColorOf(badge.BorderBrush) == green && ColorOf(badge.Background) == Color.FromRgb(220, 252, 231)
                        && ColorOf(((TextBlock)badge.Child).Foreground) == Color.FromRgb(21, 128, 61), "The completion badge must stay green.");
                }
            }
        }

        static Color ColorOf(Brush brush) => ((SolidColorBrush)brush).Color;
    }

    private static void TestOutlineHierarchyBuild()
    {
        var t1 = new TimelineGraph { OriginX = 0, OriginY = 0 };
        t1.Root.Text = "M1";
        var m2 = new WorkflowNode { Kind = NodeKind.Main, Text = "M2" };
        t1.Root.MainNext = m2;

        var b1 = new WorkflowNode { Kind = NodeKind.Branch, Text = "B1" };
        var b1Next = new WorkflowNode { Kind = NodeKind.Branch, Text = "B1_Next" };
        var b1Sub = new WorkflowNode { Kind = NodeKind.Branch, Text = "B1_Sub" };
        b1.MainNext = b1Next;
        b1.Branches.Add(b1Sub);

        var b2 = new WorkflowNode { Kind = NodeKind.Branch, Text = "B2" };
        t1.Root.Branches.Add(b1);
        t1.Root.Branches.Add(b2);

        var t2 = new TimelineGraph { OriginX = 0, OriginY = 300 };
        t2.Root.Text = "T2_Root";

        var doc = new WorkflowDocument { Timelines = [t1, t2] };
        doc.RebuildAllLinks();

        var entries = WorkflowOutlinePanel.BuildEntries(doc);
        Assert(entries.Count == 2, "Expected one outline root per timeline.");
        Assert(entries[0].IsTimelineGroup && entries[0].TimelineIndex == 1 && entries[0].DescendantNodeCount == 6,
            "Timeline 1 group metadata mismatch.");
        Assert(entries[0].Children.Select(c => c.TargetNode).SequenceEqual([t1.Root, m2]),
            "Main line steps must appear as siblings under timeline group.");
        Assert(entries[0].Children[0].Children.Select(c => c.TargetNode).SequenceEqual([b1, b1Next, b2]),
            "Branch continuation must sit inline after branch head while siblings stay ordered.");
        Assert(entries[0].Children[0].Children[0].Children.Select(c => c.TargetNode).SequenceEqual([b1Sub]),
            "Nested sub-branch must attach under its parent branch node.");
        Assert(entries[1].IsTimelineGroup && entries[1].Children.Select(c => c.TargetNode).SequenceEqual([t2.Root]),
            "Timeline 2 group structure mismatch.");
    }

    private static void TestOutlinePanelAndViewportFocus()
    {
        var timeline = new TimelineGraph { OriginX = 40, OriginY = 60 };
        timeline.Root.Text = "起点";
        var mainNext = new WorkflowNode { Kind = NodeKind.Main, Text = "主线后续" };
        timeline.Root.MainNext = mainNext;
        var branch = new WorkflowNode { Kind = NodeKind.Branch, Text = "子任务" };
        var nested = new WorkflowNode { Kind = NodeKind.Branch, Text = "孙任务" };
        branch.Branches.Add(nested);
        timeline.Root.Branches.Add(branch);

        var doc = new WorkflowDocument { Timelines = [timeline], ViewportPanX = 0, ViewportPanY = 0, ViewportZoom = 1.0 };
        var session = new DocumentSession(doc);

        var panel = new WorkflowOutlinePanel();
        var viewport = new TimelineViewport();
        using var host = new HwndSource(new HwndSourceParameters("OutlinePanelTest") { Width = 1200, Height = 700, WindowStyle = 0 });
        var rootGrid = new Grid();
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(panel, 0);
        Grid.SetColumn(viewport, 1);
        rootGrid.Children.Add(panel);
        rootGrid.Children.Add(viewport);
        host.RootVisual = rootGrid;

        var activatedIds = new List<Guid>();
        panel.NodeActivated += (_, id) =>
        {
            activatedIds.Add(id);
            viewport.FocusNode(id);
        };

        viewport.BindSession(session);
        panel.Rebuild(session);
        rootGrid.Measure(new Size(1200, 700));
        rootGrid.Arrange(new Rect(0, 0, 1200, 700));
        rootGrid.UpdateLayout();

        var treeView = Descendants(panel).OfType<TreeView>().Single();
        var timelineItem = (TreeViewItem)treeView.Items[0];
        var rootNodeItem = (TreeViewItem)timelineItem.Items[0];
        var mainNextItem = (TreeViewItem)timelineItem.Items[1];
        var branchItem = (TreeViewItem)rootNodeItem.Items[0];
        var nestedItem = (TreeViewItem)branchItem.Items[0];

        // 手动折叠 branchItem，Rebuild 后应保持折叠状态
        branchItem.IsExpanded = false;
        panel.Rebuild(session);
        timelineItem = (TreeViewItem)treeView.Items[0];
        rootNodeItem = (TreeViewItem)timelineItem.Items[0];
        branchItem = (TreeViewItem)rootNodeItem.Items[0];
        Assert(!branchItem.IsExpanded, "Manual outline collapse state must survive Rebuild.");

        // 同步选中深层节点时自动展开其大纲祖先并高亮
        panel.SyncSelection(nested.Id);
        nestedItem = (TreeViewItem)branchItem.Items[0];
        Assert(branchItem.IsExpanded && nestedItem.IsSelected,
            "SyncSelection must expand outline ancestors and highlight target node.");

        // 选中大纲中的 mainNextItem 应触发 NodeActivated 并使视口选中且居中定位
        mainNextItem = (TreeViewItem)timelineItem.Items[1];
        mainNextItem.IsSelected = true;
        Assert(activatedIds.Count == 1 && activatedIds[0] == mainNext.Id,
            "Selecting an outline item should activate the corresponding node.");
        Assert(session.SelectedNodeId == mainNext.Id, "FocusNode should select the activated node.");

        var engine = new TreeLayoutEngine(new WpfTextMeasurer { PixelsPerDip = VisualTreeHelper.GetDpi(viewport).PixelsPerDip });
        var targetBox = engine.ComputeLayout(doc, viewport.ActualWidth, viewport.ActualHeight).NodeBoxesById[mainNext.Id].Rect;
        double expectedPanX = viewport.ActualWidth / 2.0 - targetBox.CenterX * doc.ViewportZoom;
        double expectedPanY = viewport.ActualHeight / 2.0 - targetBox.CenterY * doc.ViewportZoom;
        Assert(Math.Abs(doc.ViewportPanX - expectedPanX) < 1.0 && Math.Abs(doc.ViewportPanY - expectedPanY) < 1.0,
            "FocusNode must center the target node in the viewport.");

        // 当画布中 branch 折叠隐藏 nested 时，点击大纲里的 nested 应安全回退定位到可见上级 branch
        session.UndoRedo.Execute(new ToggleCollapseCommand(branch));
        string? statusMsg = null;
        viewport.StatusMessageRequested += (_, msg) => statusMsg = msg;
        viewport.FocusNode(nested.Id);
        Assert(session.SelectedNodeId == branch.Id && !string.IsNullOrEmpty(statusMsg),
            "Focusing a node hidden under a collapsed canvas branch must fall back to nearest visible ancestor.");
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject visual)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
        {
            var child = VisualTreeHelper.GetChild(visual, i);
            yield return child;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }
}
