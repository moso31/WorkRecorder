using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WorkflowRecorder.Commands;
using WorkflowRecorder.Controls;
using WorkflowRecorder.Layout;
using WorkflowRecorder.Models;
using WorkflowRecorder.Services;

namespace WorkflowRecorder.Tests;

internal static partial class Program
{
    [STAThread]
    private static int Main()
    {
        var tests = new (string Name, Action Test)[]
        {
            ("TreeConstraints_BranchSubMainAndKindIsolation", TestBranchSubMainAndKindIsolation),
            ("Commands_InsertMainAndUndoRedo", TestInsertMainAndUndoRedo),
            ("Commands_DeleteMiddleMainPreservesChainAndRestoresBranches", TestDeleteMiddleMainPreservesChain),
            ("Commands_DeleteBranchHeadPromotesSubMainAndUndoRestores", TestDeleteBranchHeadPromotesSubMain),
            ("Commands_ReorderBranchesAndLayoutUpdatesOrder", TestReorderBranchesAndLayout),
            ("Commands_ReparentSubtreeAcrossNodesAndTimelines", TestReparentSubtree),
            ("Commands_CompletionRequiresAllChildrenAndCascades", TestCompletionCascadingAndUndo),
            ("Commands_RenameDocumentAndCleanExtension", TestRenameDocumentAndCleanTitle),
            ("Commands_RenameDocumentSyncsDiskFileAndUndo", TestRenameDiskFileSync),
            ("Layout_BranchCollapseHidesSubMainAndCompactLeaf", TestBranchCollapse),
            ("Attachments_AddRemovePersistAndLayoutGrow", TestAttachments),
            ("Session_InitialPlaceholderDetection", TestInitialPlaceholder),
            ("RealFiles_VkTestCompactLayoutAndUnnamedAutoComplete", TestRealFiles),
            ("Layout_AutoExpandAndTruncateAtViewportThreshold", TestAutoExpandAndTruncate),
            ("Layout_MultiTimelineAndSubMainParallelZeroCrossing", TestZeroOverlapAndZeroCrossing),
            ("Persistence_SaveAndReloadDocumentRoundTrip", TestJsonPersistenceRoundTrip),
            ("UndoRedo_SavePointTracksDirtyAccurately", TestDirtySavePoint),
            ("ConclusionNode_BehaviorConstraintsAndConversionUndoRedo", TestConclusionBehaviorAndConversion),
            ("ConclusionNode_ForcedDisplayPreservesTopologyWhenTreeCollapsed", TestConclusionCollapsedTopology),
            ("ConclusionNode_AddingChildInsideCollapsedTreeAutoExpandsAndUndoRestores", TestConclusionAddChildAutoExpand),
            ("RadialMenu_SubmenuHitTargetsStayAvailableDuringLandingAndReposition", TestRadialMenuHitTargets),
            ("RadialMenu_AnnularSectorsKeepBothArcsAndRoundAllFourCorners", TestRoundedSectors),
            ("RadialMenu_DashedRingAndBothMenuLevelsShareTheNodeCenter", TestConcentricMenu),
            ("RadialMenu_LevelDurationIndependentOfElementCount", TestRadialLevelDuration),
            ("RadialMenu_SecondsSettingsAndLegacyMigration", TestRadialDurationSettings),
            ("NodeCard_CompletedMainLineKeepsBlueCardAndGreenBadge", TestCompletedMainPalette),
            ("Viewport_ReparentedCardFollowsItsTimelineAndUndo", TestViewportTimelineLayers),
            ("Outline_BuildsHierarchyAndFlattensLineChains", TestOutlineHierarchyBuild),
            ("Outline_PanelPreservesCollapseSyncsSelectionAndFocusesViewport", TestOutlinePanelAndViewportFocus)
        };

        int passed = 0;
        foreach (var (name, test) in tests)
        {
            try
            {
                test();
                Console.WriteLine($"[PASS] {name}");
                passed++;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[FAIL] {name}: {ex.Message}");
                return 1;
            }
        }

        Console.WriteLine($"\nAll {passed}/{tests.Length} tests passed.");
        return 0;
    }

    private static void TestRadialMenuHitTargets()
    {
        var menu = new RadialMenuOverlay();
        using var surface = new HwndSource(new HwndSourceParameters("RadialMenuTest")
        {
            Width = 600, Height = 400, WindowStyle = 0
        });
        surface.RootVisual = menu;
        var node = new WorkflowNode { Text = "主线" };
        var rect = new Rect(132, 176, 136, 48);
        menu.ShowForNode(node, rect);
        menu.Measure(new Size(600, 400));
        menu.Arrange(new Rect(0, 0, 600, 400));

        // 节点中心 (200, 200)。在首个动画帧之前，从最终位置进入“转换”扇区。
        var convert = HitAt(310, 164);
        convert.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
        menu.UpdateLayout();
        var current = HitAt(367, 112);
        var conclusion = HitAt(387, 174);
        var invocations = new List<RadialMenuInvocation>();
        menu.ActionInvoked += (_, invocation) => invocations.Add(invocation);
        Click(current);
        Assert(invocations.Count == 0 && menu.IsMenuVisible, "Current node type must stay inactive.");

        rect.Offset(24, 16);
        menu.ShowForNode(node, rect);
        menu.UpdateLayout();
        Assert(ReferenceEquals(conclusion, HitAt(411, 190)),
            "Moving the same node should carry its open submenu and hit targets with it.");
        Click(conclusion);
        Assert(invocations.SequenceEqual([new RadialMenuInvocation(node, RadialMenuAction.ConvertNodeType, NodeType.Conclusion)])
            && !menu.IsMenuVisible, "Clicking a landing button should invoke its action exactly once.");

        UIElement HitAt(double x, double y) => menu.InputHitTest(new Point(x, y)) as UIElement
            ?? throw new InvalidOperationException($"Expected a radial menu target at ({x}, {y}).");

        static void Click(UIElement target) => target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent
        });
    }

    private static void TestViewportTimelineLayers()
    {
        var a = new TimelineGraph { OriginX = 20, OriginY = 90 };
        var b = new TimelineGraph { OriginX = 20, OriginY = 310 };
        var child = new WorkflowNode { Text = "后续节点" };
        a.Root.MainNext = child;
        var doc = new WorkflowDocument { Timelines = [a, b], ViewportPanX = 0, ViewportPanY = 0 };
        var session = new DocumentSession(doc);
        var viewport = new TimelineViewport();
        using var surface = new HwndSource(new HwndSourceParameters("TimelineLayerTest")
        {
            Width = 1000, Height = 600, WindowStyle = 0
        });
        surface.RootVisual = viewport;
        viewport.BindSession(session);
        viewport.Measure(new Size(1000, 600));
        viewport.Arrange(new Rect(0, 0, 1000, 600));
        var engine = new TreeLayoutEngine(new WpfTextMeasurer { PixelsPerDip = VisualTreeHelper.GetDpi(viewport).PixelsPerDip });

        var originalCard = HitCard();
        session.UndoRedo.Execute(new ReparentNodeCommand(child, b.Root, ReparentAttachMode.AsLineNext));
        Assert(ReferenceEquals(HitCard(), originalCard), "Reparented card should be hittable at its new position.");
        session.UndoRedo.Execute(new MoveTimelineCommand(b, b.OriginX, b.OriginY, 140, 100));
        Assert(ReferenceEquals(HitCard(), originalCard), "Card should move with its new timeline after collision resolution.");
        session.UndoRedo.Undo();
        session.UndoRedo.Undo();
        Assert(ReferenceEquals(HitCard(), originalCard), "Undo should return the same card to its original timeline.");

        NodeCard HitCard()
        {
            viewport.UpdateLayout();
            var box = engine.ComputeLayout(doc, viewport.ActualWidth, viewport.ActualHeight).NodeBoxesById[child.Id].Rect;
            var target = viewport.InputHitTest(new Point(box.CenterX, box.CenterY)) as DependencyObject;
            while (target is not null && target is not NodeCard)
                target = VisualTreeHelper.GetParent(target);
            return target is NodeCard card && card.Node == child ? card : throw new InvalidOperationException("Expected the child card.");
        }
    }

    private static void TestBranchSubMainAndKindIsolation()
    {
        var branch = new WorkflowNode { Kind = NodeKind.Branch, Text = "B1" };

        bool threwOnCrossKind = false;
        try
        {
            branch.MainNext = new WorkflowNode { Kind = NodeKind.Main, Text = "TopMain" };
        }
        catch (InvalidOperationException)
        {
            threwOnCrossKind = true;
        }
        Assert(threwOnCrossKind, "Branch node allowed linking a top-level Main node as MainNext.");

        var doc = new WorkflowDocument();
        var mgr = new UndoRedoManager();
        var addTl = new AddTimelineCommand(doc, 0, 100, "M1");
        mgr.Execute(addTl);

        var addBranch = new AddBranchNodeCommand(addTl.CreatedTimeline.Root, "B1");
        mgr.Execute(addBranch);
        var b1 = addBranch.CreatedNode;

        var addSubMain = new InsertMainNodeCommand(b1, "B2");
        mgr.Execute(addSubMain);
        var b2 = addSubMain.CreatedNode;

        Assert(b2.Kind == NodeKind.Branch && b1.MainNext == b2 && b2.IsLineContinuation,
            "Branch sub-main should be a Branch continuation.");

        var insertSubMainMid = new InsertMainNodeCommand(b1, "B1.5");
        mgr.Execute(insertSubMainMid);
        var bMid = insertSubMainMid.CreatedNode;
        Assert(b1.MainNext == bMid && bMid.MainNext == b2, "Inserting into branch sub-main chain failed.");

        Assert(mgr.Undo() && b1.MainNext == b2, "Undo sub-main middle insert failed.");
        Assert(mgr.Redo() && b1.MainNext == bMid && bMid.MainNext == b2, "Redo sub-main middle insert failed.");
    }

    private static void TestDeleteBranchHeadPromotesSubMain()
    {
        var doc = new WorkflowDocument();
        var mgr = new UndoRedoManager();

        var addTl = new AddTimelineCommand(doc, 0, 100, "M1");
        mgr.Execute(addTl);
        var m1 = addTl.CreatedTimeline.Root;

        var addB1 = new AddBranchNodeCommand(m1, "B1");
        mgr.Execute(addB1);
        var b1 = addB1.CreatedNode;

        var addB2 = new InsertMainNodeCommand(b1, "B2");
        mgr.Execute(addB2);
        var b2 = addB2.CreatedNode;

        var addChild = new AddBranchNodeCommand(b1, "B1_Sub");
        mgr.Execute(addChild);
        var b1Sub = addChild.CreatedNode;

        mgr.Execute(new DeleteNodeCommand(doc, b1));
        Assert(m1.Branches.Count == 1 && m1.Branches[0] == b2 && b2.Parent == m1,
            "Deleting branch head did not promote its sub-main successor.");
        Assert(doc.FindNode(b1Sub.Id) is null, "Deleting branch head left orphan sub-branch.");

        mgr.Undo();
        Assert(m1.Branches.Count == 1 && m1.Branches[0] == b1 && b1.MainNext == b2 && b2.Parent == b1,
            "Undo deleting branch head did not restore original branch chain.");
        Assert(b1.Branches.Count == 1 && b1.Branches[0] == b1Sub,
            "Undo deleting branch head did not restore nested branches.");
    }

    private static void TestReorderBranchesAndLayout()
    {
        var doc = new WorkflowDocument();
        var mgr = new UndoRedoManager();
        var engine = new TreeLayoutEngine(new StubTextMeasurer());

        var addTl = new AddTimelineCommand(doc, 0, 100, "主线");
        mgr.Execute(addTl);
        var root = addTl.CreatedTimeline.Root;

        var b1 = new AddBranchNodeCommand(root, "子线1");
        mgr.Execute(b1);
        Assert(!b1.CreatedNode.CanReorderAmongSiblings, "Single branch should not be reorderable.");

        var b2 = new AddBranchNodeCommand(root, "子线2");
        mgr.Execute(b2);
        var b2Next = new InsertMainNodeCommand(b2.CreatedNode, "子线2-主线延续");
        mgr.Execute(b2Next);
        var b3 = new AddBranchNodeCommand(root, "子线3");
        mgr.Execute(b3);

        Assert(b1.CreatedNode.CanReorderAmongSiblings && b2.CreatedNode.CanReorderAmongSiblings,
            "Branch heads with multiple siblings should be reorderable.");
        Assert(!b2Next.CreatedNode.CanReorderAmongSiblings,
            "Branch continuation node should not be reorderable as sibling head.");

        // 把第 3 条子线拖到最上面（index 2 -> 0）
        mgr.Execute(new ReorderBranchCommand(root, 2, 0));
        Assert(root.Branches[0] == b3.CreatedNode && root.Branches[1] == b1.CreatedNode && root.Branches[2] == b2.CreatedNode,
            "ReorderBranchCommand did not update branch order.");

        var layoutAfter = engine.ComputeLayout(doc, 1200, 800);
        double y3 = layoutAfter.NodeBoxesById[b3.CreatedNode.Id].Rect.CenterY;
        double y1 = layoutAfter.NodeBoxesById[b1.CreatedNode.Id].Rect.CenterY;
        double y2 = layoutAfter.NodeBoxesById[b2.CreatedNode.Id].Rect.CenterY;
        double y2Next = layoutAfter.NodeBoxesById[b2Next.CreatedNode.Id].Rect.CenterY;
        Assert(y3 < y1 && y1 < y2, "Layout Y positions did not follow reordered branch sequence.");
        Assert(Math.Abs(y2 - y2Next) < 0.01, "Reordered branch sub-main lost horizontal parallelism.");

        // Undo 还原原顺序
        Assert(mgr.Undo(), "Undo reorder failed.");
        Assert(root.Branches[0] == b1.CreatedNode && root.Branches[1] == b2.CreatedNode && root.Branches[2] == b3.CreatedNode,
            "Undo reorder did not restore original branch order.");

        // Redo 恢复新顺序
        Assert(mgr.Redo(), "Redo reorder failed.");
        Assert(root.Branches[0] == b3.CreatedNode, "Redo reorder did not re-apply order.");
    }

    private static void TestReparentSubtree()
    {
        var doc = new WorkflowDocument();
        var mgr = new UndoRedoManager();
        var engine = new TreeLayoutEngine(new StubTextMeasurer());

        // 时间线 1：M1 -> M2，M1 下有已完成子线 BDone 和进行中子树 BMove(->BMoveNext, 下挂 BMoveChild)
        var tl1Cmd = new AddTimelineCommand(doc, 0, 100, "M1");
        mgr.Execute(tl1Cmd);
        var m1 = tl1Cmd.CreatedTimeline.Root;

        var m2Cmd = new InsertMainNodeCommand(m1, "M2");
        mgr.Execute(m2Cmd);
        var m2 = m2Cmd.CreatedNode;

        var bDoneCmd = new AddBranchNodeCommand(m1, "已完成子线");
        mgr.Execute(bDoneCmd);
        mgr.Execute(new SetLineStatusCommand(bDoneCmd.CreatedNode, LineStatus.Completed));

        var bMoveCmd = new AddBranchNodeCommand(m1, "待迁移子树");
        mgr.Execute(bMoveCmd);
        var bMove = bMoveCmd.CreatedNode;

        var bMoveNextCmd = new InsertMainNodeCommand(bMove, "待迁移子主线");
        mgr.Execute(bMoveNextCmd);
        var bMoveNext = bMoveNextCmd.CreatedNode;

        var bMoveChildCmd = new AddBranchNodeCommand(bMove, "待迁移下级子线");
        mgr.Execute(bMoveChildCmd);
        var bMoveChild = bMoveChildCmd.CreatedNode;

        // 时间线 2：T2Root（已完成）
        var tl2Cmd = new AddTimelineCommand(doc, 0, 360, "T2Root");
        mgr.Execute(tl2Cmd);
        var t2Root = tl2Cmd.CreatedTimeline.Root;
        mgr.Execute(new SetLineStatusCommand(t2Root, LineStatus.Completed));

        // 1. 防环检测：不能把 bMove 挂到自身或自身后代 bMoveChild 上
        bool blockedCycle = false;
        try
        {
            _ = new ReparentNodeCommand(bMove, bMoveChild, ReparentAttachMode.AsBranch);
        }
        catch (InvalidOperationException)
        {
            blockedCycle = true;
        }
        Assert(blockedCycle, "ReparentNodeCommand failed to prevent cycle onto descendant.");

        // 2. 跨时间线把 bMove 整棵子树挂到 t2Root 下作为子线
        mgr.Execute(new ReparentNodeCommand(bMove, t2Root, ReparentAttachMode.AsBranch, 0));
        Assert(!m1.Branches.Contains(bMove) && t2Root.Branches.Contains(bMove),
            "Subtree was not moved across timelines.");
        Assert(bMove.Parent == t2Root && bMove.OwnerTimeline == tl2Cmd.CreatedTimeline
            && bMoveNext.OwnerTimeline == tl2Cmd.CreatedTimeline && bMoveChild.OwnerTimeline == tl2Cmd.CreatedTimeline,
            "OwnerTimeline/Parent links not updated across subtree.");
        Assert(m1.Status == LineStatus.Completed,
            "Source timeline should auto-complete after its only in-progress branch moved out.");
        Assert(t2Root.Status == LineStatus.InProgress,
            "Target timeline should demote to InProgress after receiving an in-progress branch.");

        // 3. 把子线 bMove 改接为顶层主线节点 m1 的横向主线延续（插在 m1 与 m2 之间，链尾 bMoveNext 接 m2）
        mgr.Execute(new ReparentNodeCommand(bMove, m1, ReparentAttachMode.AsLineNext));
        Assert(m1.MainNext == bMove && bMove.MainNext == bMoveNext && bMoveNext.MainNext == m2,
            "Reparent AsLineNext did not splice subtree chain cleanly between m1 and m2.");
        Assert(bMove.Kind == NodeKind.Main && bMoveNext.Kind == NodeKind.Main && bMoveChild.Kind == NodeKind.Branch,
            "NodeKind conversion failed when splicing branch chain onto main line.");

        // 验证改接后布局依然零重叠
        var layout = engine.ComputeLayout(doc, 1280, 800);
        var boxes = layout.NodeBoxesById.Values.ToList();
        for (int i = 0; i < boxes.Count; i++)
        {
            for (int j = i + 1; j < boxes.Count; j++)
            {
                Assert(!boxes[i].Rect.Intersects(boxes[j].Rect, 1.0), "Node overlap after reparent.");
            }
        }

        // 4. 连续两次 Undo 精确还原到最初始结构与状态
        Assert(mgr.Undo(), "Undo AsLineNext reparent failed.");
        Assert(m1.MainNext == m2 && t2Root.Branches.Contains(bMove)
            && bMove.Kind == NodeKind.Branch && bMoveNext.Kind == NodeKind.Branch,
            "Undo AsLineNext did not restore previous branch structure/kinds.");

        Assert(mgr.Undo(), "Undo cross-timeline reparent failed.");
        Assert(m1.Branches.Contains(bMove) && t2Root.Branches.Count == 0
            && m1.Status == LineStatus.InProgress && t2Root.Status == LineStatus.Completed,
            "Undo cross-timeline reparent did not restore original tree and completion statuses.");
    }

    private static void TestCompletionCascadingAndUndo()
    {
        var doc = new WorkflowDocument();
        var mgr = new UndoRedoManager();

        var addTl = new AddTimelineCommand(doc, 0, 100, "主线1");
        mgr.Execute(addTl);
        var root = addTl.CreatedTimeline.Root;

        var addMain2 = new InsertMainNodeCommand(root, "主线2");
        mgr.Execute(addMain2);
        var main2 = addMain2.CreatedNode;

        var addB1 = new AddBranchNodeCommand(root, "子线A");
        mgr.Execute(addB1);
        var b1 = addB1.CreatedNode;

        var addB2 = new AddBranchNodeCommand(main2, "子线B");
        mgr.Execute(addB2);
        var b2 = addB2.CreatedNode;

        var addSub = new AddBranchNodeCommand(b1, "子线A的子线");
        mgr.Execute(addSub);
        var sub = addSub.CreatedNode;

        // 存在未完成子线时，主线和子线A都不可标记为已完成；循环切换应跳过 Completed 切到 OnHold
        Assert(!root.CanMarkLineCompleted(), "Main line should not be completable with incomplete child lines.");
        Assert(!b1.CanMarkLineCompleted(), "Branch A should not be completable with incomplete sub-branch.");
        Assert(sub.CanMarkLineCompleted(), "Leaf sub-branch should be completable.");

        var (cycledRoot, skippedRoot) = root.GetNextCycledStatus();
        Assert(cycledRoot == LineStatus.OnHold && skippedRoot,
            "Cycling in-progress line with incomplete children should skip Completed to OnHold.");

        bool blocked = false;
        try
        {
            _ = new SetLineStatusCommand(root, LineStatus.Completed);
        }
        catch (InvalidOperationException)
        {
            blocked = true;
        }
        Assert(blocked, "SetLineStatusCommand should throw when incomplete children exist.");

        // 逐层从下到上完成/搁置：sub 完成 -> b1 自动变已完成；b2 搁置 -> root 所有子线均已处理（无进行中）自动变已完成（1项搁置）！
        mgr.Execute(new SetLineStatusCommand(sub, LineStatus.Completed));
        Assert(b1.Status == LineStatus.Completed, "Branch A should auto-complete once its only child line is completed.");
        Assert(root.Status == LineStatus.InProgress, "Main line should stay InProgress while branch B is still InProgress.");

        mgr.Execute(new SetLineStatusCommand(b2, LineStatus.OnHold));
        Assert(root.Status == LineStatus.Completed && root.CountOnHoldDescendantLines() == 1,
            "Main line should auto-complete (with 1 OnHold) once all child lines are Completed or OnHold.");

        // 撤销 b2 搁置 -> root 自动恢复回 InProgress
        Assert(mgr.Undo(), "Undo b2 OnHold failed.");
        Assert(b2.Status == LineStatus.InProgress && root.Status == LineStatus.InProgress,
            "Undo b2 OnHold should revert auto-completed Main line back to InProgress.");

        // 重做 b2 搁置，再把 sub 改回 InProgress -> b1 和 root 均自动降级回 InProgress
        Assert(mgr.Redo(), "Redo b2 OnHold failed.");
        mgr.Execute(new SetLineStatusCommand(sub, LineStatus.InProgress));
        Assert(sub.Status == LineStatus.InProgress && b1.Status == LineStatus.InProgress && root.Status == LineStatus.InProgress,
            "Setting leaf line back to InProgress should demote completed ancestors.");
        Assert(root.CountOnHoldDescendantLines() == 1, "OnHold count should remain 1 while b2 is OnHold.");

        // 撤销把 sub 改回进行中 -> 恢复 b1 和 root 为已完成
        Assert(mgr.Undo(), "Undo sub InProgress failed.");
        Assert(sub.Status == LineStatus.Completed && b1.Status == LineStatus.Completed && root.Status == LineStatus.Completed,
            "Undo sub InProgress should restore ancestor Completed statuses.");

        // 给已完成主线追加新子线 -> 自动降级主线为进行中，Undo 还原主线为已完成！
        var addNewBranch = new AddBranchNodeCommand(main2, "新增子线C");
        mgr.Execute(addNewBranch);
        Assert(root.Status == LineStatus.InProgress, "Adding a new branch to completed line must demote it to in-progress.");

        Assert(mgr.Undo(), "Undo adding branch failed.");
        Assert(root.Status == LineStatus.Completed, "Undo adding branch should restore parent line completion.");
    }

    private static void TestRealFiles()
    {
        string workspaceRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string vkPath = Path.Combine(workspaceRoot, "VK test.json");
        string unnamedPath = Path.Combine(workspaceRoot, "未命名任务图 1.json");

        if (File.Exists(vkPath))
        {
            var vkDoc = JsonDocumentStore.LoadFromFile(vkPath);
            var engine = new TreeLayoutEngine(new StubTextMeasurer());
            var layout = engine.ComputeLayout(vkDoc, 1360, 840);

            var colorOsNode = vkDoc.FindNode(Guid.Parse("4c1ce319-6fca-4683-bbfe-1752e76e4b38"));
            var conclusionNode = vkDoc.FindNode(Guid.Parse("29bc435d-12db-4780-bd7b-8dd6ee613764"));
            Assert(colorOsNode is not null && conclusionNode is not null, "VK test target nodes not found.");

            var boxA = layout.NodeBoxesById[colorOsNode!.Id];
            var boxB = layout.NodeBoxesById[conclusionNode!.Id];
            double gap = boxB.Rect.Left - boxA.Rect.Right;
            Assert(Math.Abs(gap - engine.Config.BranchHGap) < 0.5,
                $"Expected compact gap {engine.Config.BranchHGap}px between colorOS and conclusion, got {gap:F1}px.");

            // 验证整张 VK test.json 依然零节点重叠、零穿节点、零连线交叉
            var allBoxes = layout.NodeBoxesById.Values.ToList();
            for (int i = 0; i < allBoxes.Count; i++)
            {
                for (int j = i + 1; j < allBoxes.Count; j++)
                {
                    Assert(!allBoxes[i].Rect.Intersects(allBoxes[j].Rect, margin: 1.0),
                        $"VK test node overlap: '{allBoxes[i].Node.Text}' vs '{allBoxes[j].Node.Text}'.");
                }
            }

            foreach (var edge in layout.AllEdges)
            {
                for (int s = 0; s < edge.Points.Count - 1; s++)
                {
                    foreach (var box in allBoxes)
                    {
                        var shrunk = new LayoutRect(box.Rect.X + 1.5, box.Rect.Y + 1.5, box.Rect.Width - 3.0, box.Rect.Height - 3.0);
                        Assert(!SegmentIntersectsRect(edge.Points[s], edge.Points[s + 1], shrunk),
                            $"VK test edge passes through node '{box.Node.Text}'.");
                    }
                }
            }
        }

        if (File.Exists(unnamedPath))
        {
            var doc = JsonDocumentStore.LoadFromFile(unnamedPath);
            var gpuNode = doc.FindNode(Guid.Parse("78713bdd-373a-4e15-97f2-2ff50b1bdbc8"));
            Assert(gpuNode is not null, "Target node '实测gpu time不明显' not found.");
            Assert(gpuNode!.Status == LineStatus.Completed,
                $"Expected '实测gpu time不明显' to auto-complete, got {gpuNode.Status}.");
            Assert(gpuNode.CountOnHoldDescendantLines() == 1,
                $"Expected 1 OnHold descendant under '实测gpu time不明显', got {gpuNode.CountOnHoldDescendantLines()}.");

            var mainRoot = doc.Timelines[0].Root;
            Assert(mainRoot.Status == LineStatus.InProgress,
                "Main timeline should remain InProgress while HONOR WIN branch is InProgress.");
            Assert(mainRoot.CountOnHoldDescendantLines() == 1,
                "Main timeline should report 1 OnHold descendant.");
        }
    }

    private static void TestRenameDocumentAndCleanTitle()
    {
        var doc = new WorkflowDocument { Title = "任务图1" };
        var session = new DocumentSession(doc);

        session.UndoRedo.Execute(new RenameDocumentCommand(session, "任务图1", "GPU排查"));
        Assert(doc.Title == "GPU排查" && session.IsDirty, "RenameDocumentCommand did not update title/dirty.");

        session.UndoRedo.Undo();
        Assert(doc.Title == "任务图1" && !session.IsDirty, "Undo rename did not restore title/clean state.");

        Assert(JsonDocumentStore.FileExtension == ".json", "Default file extension should be single .json.");
        Assert(DocumentSession.ExtractCleanTitle("C:\\tmp\\任务图1.json") == "任务图1", "Clean title failed for .json.");
        Assert(DocumentSession.ExtractCleanTitle("C:\\tmp\\旧文件.wfdoc.json") == "旧文件", "Clean title failed for legacy .wfdoc.json.");
    }

    private static void TestRenameDiskFileSync()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"wf_rename_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string oldPath = Path.Combine(tempDir, "原名称.json");
        string newPath = Path.Combine(tempDir, "新名称.json");
        try
        {
            var doc = new WorkflowDocument { Title = "原名称" };
            JsonDocumentStore.SaveToFile(doc, oldPath);

            var session = new DocumentSession(doc, oldPath);
            session.UndoRedo.Execute(new RenameDocumentCommand(session, "原名称", "新名称"));

            Assert(!File.Exists(oldPath) && File.Exists(newPath),
                "RenameDocumentCommand did not rename the file on disk.");
            Assert(string.Equals(session.FilePath, newPath, StringComparison.OrdinalIgnoreCase),
                "DocumentSession.FilePath was not updated after rename.");
            Assert(doc.Title == "新名称", "Document.Title was not updated.");

            // 模拟 Ctrl+S 保存不应还原为旧名
            JsonDocumentStore.SaveToFile(session.Document, session.FilePath!);
            session.NotifySaved(session.FilePath!);
            Assert(doc.Title == "新名称" && File.Exists(newPath) && !File.Exists(oldPath),
                "Saving after rename reverted document title or filename.");

            // Undo 应同步把磁盘文件改回原名
            Assert(session.UndoRedo.Undo(), "Undo disk rename failed.");
            Assert(File.Exists(oldPath) && !File.Exists(newPath) && doc.Title == "原名称",
                "Undo rename did not restore file name on disk.");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void TestBranchCollapse()
    {
        var doc = new WorkflowDocument();
        var mgr = new UndoRedoManager();
        var engine = new TreeLayoutEngine(new StubTextMeasurer());

        var addTl = new AddTimelineCommand(doc, 0, 100, "主线");
        mgr.Execute(addTl);
        var root = addTl.CreatedTimeline.Root;

        var addB1 = new AddBranchNodeCommand(root, "子线1");
        mgr.Execute(addB1);
        var b1 = addB1.CreatedNode;

        var addB1Next = new InsertMainNodeCommand(b1, "子线1横向后续");
        mgr.Execute(addB1Next);
        var b1Next = addB1Next.CreatedNode;

        var addLeaf = new AddBranchNodeCommand(root, "叶子子线\n第二行\n第三行");
        mgr.Execute(addLeaf);
        var leaf = addLeaf.CreatedNode;

        Assert(b1.CanCollapse && leaf.CanCollapse, "All branch nodes should support collapsing.");

        // 折叠带横向子主线的子节点 -> 隐藏 MainNext，计数为 1
        mgr.Execute(new ToggleCollapseCommand(b1));
        Assert(b1.CountHiddenBranchNodes() == 1, "Collapsed branch should count hidden MainNext nodes.");
        var collapsedLayout = engine.ComputeLayout(doc, 1200, 800);
        Assert(!collapsedLayout.NodeBoxesById.ContainsKey(b1Next.Id),
            "Layout should hide branch's MainNext when branch is collapsed.");

        // 折叠叶子子节点 -> 紧凑单行高度 36
        var beforeLeafH = collapsedLayout.NodeBoxesById[leaf.Id].Rect.Height;
        mgr.Execute(new ToggleCollapseCommand(leaf));
        Assert(leaf.IsCompactCollapsed, "Leaf branch should enter compact collapsed mode.");
        var compactLayout = engine.ComputeLayout(doc, 1200, 800);
        var afterLeafH = compactLayout.NodeBoxesById[leaf.Id].Rect.Height;
        Assert(afterLeafH < beforeLeafH && Math.Abs(afterLeafH - 36) < 0.1,
            "Leaf branch collapse did not shrink to compact height.");
    }

    private static void TestAttachments()
    {
        var doc = new WorkflowDocument();
        var mgr = new UndoRedoManager();
        var engine = new TreeLayoutEngine(new StubTextMeasurer());

        var addTl = new AddTimelineCommand(doc, 0, 100, "带附件节点");
        mgr.Execute(addTl);
        var root = addTl.CreatedTimeline.Root;

        double heightBefore = engine.ComputeLayout(doc, 1200, 800).NodeBoxesById[root.Id].Rect.Height;

        var att = new FileAttachment { DisplayName = "profile.rdc", FilePath = @"D:\captures\profile.rdc" };
        mgr.Execute(new AddAttachmentCommand(root, att));

        double heightAfter = engine.ComputeLayout(doc, 1200, 800).NodeBoxesById[root.Id].Rect.Height;
        Assert(heightAfter > heightBefore, "Node box height should grow when attachments are added.");

        string json = JsonDocumentStore.Serialize(doc);
        var loaded = JsonDocumentStore.Deserialize(json);
        Assert(loaded.Timelines[0].Root.Attachments.Count == 1
            && loaded.Timelines[0].Root.Attachments[0].FilePath == att.FilePath,
            "Attachments were not preserved through JSON serialization.");

        mgr.Execute(new RemoveAttachmentCommand(root, att));
        Assert(root.Attachments.Count == 0, "RemoveAttachmentCommand did not remove attachment.");
        Assert(mgr.Undo() && root.Attachments.Count == 1, "Undo RemoveAttachmentCommand did not restore attachment.");
    }

    private static void TestInitialPlaceholder()
    {
        var doc = new WorkflowDocument { Title = "任务图1" };
        var session = new DocumentSession(doc) { IsInitialEmptyPlaceholder = true };
        Assert(session.IsUntouchedPlaceholder, "Fresh initial placeholder should be untouched.");

        session.UndoRedo.Execute(new AddTimelineCommand(doc, 0, 0, "X"));
        Assert(!session.IsUntouchedPlaceholder, "Modified initial placeholder should no longer be untouched.");
    }

    private static void TestInsertMainAndUndoRedo()
    {
        var doc = new WorkflowDocument();
        var mgr = new UndoRedoManager();

        var addTl = new AddTimelineCommand(doc, 0, 100, "M1");
        mgr.Execute(addTl);
        var m1 = addTl.CreatedTimeline.Root;

        var addM2 = new InsertMainNodeCommand(m1, "M2");
        mgr.Execute(addM2);
        var m2 = addM2.CreatedNode;

        var insertMid = new InsertMainNodeCommand(m1, "M1.5");
        mgr.Execute(insertMid);
        var mid = insertMid.CreatedNode;

        Assert(m1.MainNext == mid && mid.MainNext == m2 && m2.MainNext is null, "Insert in middle failed.");
        Assert(mid.Parent == m1 && m2.Parent == mid, "Parent links incorrect after middle insert.");

        Assert(mgr.Undo(), "Undo failed.");
        Assert(m1.MainNext == m2 && m2.Parent == m1, "Undo middle insert did not restore chain.");

        Assert(mgr.Redo(), "Redo failed.");
        Assert(m1.MainNext == mid && mid.MainNext == m2, "Redo middle insert did not restore chain.");
    }

    private static void TestDeleteMiddleMainPreservesChain()
    {
        var doc = new WorkflowDocument();
        var mgr = new UndoRedoManager();

        var addTl = new AddTimelineCommand(doc, 0, 100, "M1");
        mgr.Execute(addTl);
        var m1 = addTl.CreatedTimeline.Root;

        var addM2 = new InsertMainNodeCommand(m1, "M2");
        mgr.Execute(addM2);
        var m2 = addM2.CreatedNode;

        var addM3 = new InsertMainNodeCommand(m2, "M3");
        mgr.Execute(addM3);
        var m3 = addM3.CreatedNode;

        var addB = new AddBranchNodeCommand(m2, "B1");
        mgr.Execute(addB);
        var b1 = addB.CreatedNode;

        var delM2 = new DeleteNodeCommand(doc, m2);
        mgr.Execute(delM2);

        Assert(m1.MainNext == m3 && m3.Parent == m1, "Deleting middle main node broke main chain.");
        Assert(doc.FindNode(b1.Id) is null, "Deleting middle main node left orphan branch.");

        Assert(mgr.Undo(), "Undo delete failed.");
        Assert(m1.MainNext == m2 && m2.MainNext == m3, "Undo delete did not restore main chain.");
        Assert(m2.Branches.Count == 1 && m2.Branches[0] == b1 && b1.Parent == m2, "Undo delete did not restore branches.");
    }

    private static void TestAutoExpandAndTruncate()
    {
        var measurer = new StubTextMeasurer();
        var engine = new TreeLayoutEngine(measurer);
        var doc = new WorkflowDocument();
        var tl = new TimelineGraph
        {
            OriginX = 0,
            OriginY = 100,
            Root = new WorkflowNode { Kind = NodeKind.Main, Text = "短文本" }
        };
        tl.RebuildLinks();
        doc.Timelines.Add(tl);

        var shortLayout = engine.ComputeLayout(doc, 1200, 800);
        var shortBox = shortLayout.NodeBoxesById[tl.Root.Id];
        Assert(!shortBox.IsTruncated, "Short text should not truncate.");

        tl.Root.Text = new string('文', 60);
        var mediumLayout = engine.ComputeLayout(doc, 1200, 800);
        var mediumBox = mediumLayout.NodeBoxesById[tl.Root.Id];
        Assert(!mediumBox.IsTruncated, "Medium text should expand without truncating.");
        Assert(mediumBox.Rect.Width > shortBox.Rect.Width || mediumBox.Rect.Height > shortBox.Rect.Height,
            "Medium text box should grow compared to short text.");

        tl.Root.Text = string.Join("\n", Enumerable.Repeat("这是一段非常非常长的工作流程详细说明文本内容", 18));
        var longLayout = engine.ComputeLayout(doc, 1200, 800);
        var longBox = longLayout.NodeBoxesById[tl.Root.Id];
        Assert(longBox.IsTruncated, "Very long text exceeding viewport threshold should auto-truncate.");
        Assert(Math.Abs(longBox.Rect.Width - engine.Config.TruncatedWidth) < 0.1
            && Math.Abs(longBox.Rect.Height - engine.Config.TruncatedHeight) < 0.1,
            "Truncated box did not shrink to compact dimensions.");

        var editingLayout = engine.ComputeLayout(doc, 1200, 800, editingNodeId: tl.Root.Id, editingTextOverride: tl.Root.Text);
        var editBox = editingLayout.NodeBoxesById[tl.Root.Id];
        Assert(!editBox.IsTruncated && editBox.Rect.Height > longBox.Rect.Height,
            "Editing state should expand truncated box instead of staying truncated.");
    }

    private static void TestZeroOverlapAndZeroCrossing()
    {
        var doc = new WorkflowDocument();

        // 构造两条初始坐标很近、且带多层复杂子线的时间线，测试单线内防打架 + 跨时间线防撞车
        var tl1 = BuildComplexTimeline(0, 100);
        var tl2 = BuildComplexTimeline(20, 130);
        doc.Timelines.Add(tl1);
        doc.Timelines.Add(tl2);
        doc.RebuildAllLinks();

        var engine = new TreeLayoutEngine(new StubTextMeasurer());
        var layout = engine.ComputeLayout(doc, 1280, 800);

        var allBoxes = layout.NodeBoxesById.Values.ToList();
        Assert(allBoxes.Count >= 18, "Expected complex graph nodes.");

        // 1. 任意两个节点矩形零重叠
        for (int i = 0; i < allBoxes.Count; i++)
        {
            for (int j = i + 1; j < allBoxes.Count; j++)
            {
                Assert(!allBoxes[i].Rect.Intersects(allBoxes[j].Rect, margin: 1.0),
                    $"Node overlap detected between '{allBoxes[i].Node.Text}' and '{allBoxes[j].Node.Text}'.");
            }
        }

        // 2. 每条顶层主线和每条子线主线均严格水平共线（横向平行），且子线的下级子线在下方
        foreach (var tlResult in layout.Timelines)
        {
            var mainBoxes = tlResult.Nodes.Where(b => b.Node.Kind == NodeKind.Main).ToList();
            double expectedMainY = mainBoxes[0].Rect.CenterY;
            foreach (var mb in mainBoxes)
            {
                Assert(Math.Abs(mb.Rect.CenterY - expectedMainY) < 0.01,
                    $"Main node '{mb.Node.Text}' is not collinear on horizontal main line.");
            }

            foreach (var box in tlResult.Nodes)
            {
                if (box.Node.MainNext is WorkflowNode next)
                {
                    var nextBox = layout.NodeBoxesById[next.Id];
                    Assert(Math.Abs(box.Rect.CenterY - nextBox.Rect.CenterY) < 0.01,
                        $"Line continuation '{box.Node.Text}' -> '{next.Text}' is not horizontally parallel.");
                    Assert(nextBox.Rect.Left > box.Rect.Right,
                        $"Line continuation '{next.Text}' is not to the right of '{box.Node.Text}'.");
                }

                foreach (var childBranch in box.Node.Branches)
                {
                    var childBox = layout.NodeBoxesById[childBranch.Id];
                    Assert(childBox.Rect.Top > box.Rect.Bottom,
                        $"Child branch '{childBranch.Text}' is not below parent '{box.Node.Text}'.");
                }
            }
        }

        // 3. 任意连线线段不穿透任何节点矩形内部
        foreach (var edge in layout.AllEdges)
        {
            for (int s = 0; s < edge.Points.Count - 1; s++)
            {
                var p1 = edge.Points[s];
                var p2 = edge.Points[s + 1];

                foreach (var box in allBoxes)
                {
                    // 允许连线端点贴合起点/终点节点边界，但不能穿入矩形内部
                    var shrunk = new LayoutRect(
                        box.Rect.X + 1.5,
                        box.Rect.Y + 1.5,
                        box.Rect.Width - 3.0,
                        box.Rect.Height - 3.0);

                    Assert(!SegmentIntersectsRect(p1, p2, shrunk),
                        $"Edge {edge.FromNodeId}->{edge.ToNodeId} passes through node '{box.Node.Text}'.");
                }
            }
        }

        // 4. 任意两条非同源共享干线的连线线段不发生十字交叉
        var segments = new List<(EdgeRoute Edge, LayoutPoint A, LayoutPoint B)>();
        foreach (var edge in layout.AllEdges)
        {
            for (int s = 0; s < edge.Points.Count - 1; s++)
            {
                segments.Add((edge, edge.Points[s], edge.Points[s + 1]));
            }
        }

        for (int i = 0; i < segments.Count; i++)
        {
            for (int j = i + 1; j < segments.Count; j++)
            {
                if (segments[i].Edge.FromNodeId == segments[j].Edge.FromNodeId)
                    continue; // 同父节点的树形共享公共干线属于合流树干，不是交叉

                Assert(!OrthogonalSegmentsCross(segments[i].A, segments[i].B, segments[j].A, segments[j].B),
                    $"Edge crossing detected between {segments[i].Edge.FromNodeId}->{segments[i].Edge.ToNodeId} and {segments[j].Edge.FromNodeId}->{segments[j].Edge.ToNodeId}.");
            }
        }
    }

    private static void TestJsonPersistenceRoundTrip()
    {
        var doc = new WorkflowDocument
        {
            Title = "发布流程测试",
            ShowCompletionStatus = false,
            ViewportPanX = 123.5,
            ViewportPanY = -45.25,
            ViewportZoom = 1.15
        };
        var tl = BuildComplexTimeline(40, 200);
        tl.RebuildLinks();
        tl.Root.Branches[1].Status = LineStatus.Completed;
        tl.Root.MainNext!.Branches[0].Status = LineStatus.OnHold;
        doc.Timelines.Add(tl);
        doc.RebuildAllLinks();

        string tempPath = Path.Combine(Path.GetTempPath(), $"wfdoc_test_{Guid.NewGuid():N}.json");
        try
        {
            JsonDocumentStore.SaveToFile(doc, tempPath);
            var loaded = JsonDocumentStore.LoadFromFile(tempPath);

            Assert(loaded.Title == doc.Title, "Document title mismatch.");
            Assert(loaded.ShowCompletionStatus == false, "ShowCompletionStatus mismatch after reload.");
            Assert(Math.Abs(loaded.ViewportPanX - doc.ViewportPanX) < 0.001, "ViewportPanX mismatch.");
            Assert(Math.Abs(loaded.ViewportZoom - doc.ViewportZoom) < 0.001, "ViewportZoom mismatch.");
            Assert(loaded.Timelines.Count == 1, "Timelines count mismatch.");
            Assert(loaded.TotalNodeCount == doc.TotalNodeCount, "TotalNodeCount mismatch after reload.");

            var loadedRoot = loaded.Timelines[0].Root;
            Assert(loadedRoot.MainNext is not null && loadedRoot.MainNext.Parent == loadedRoot,
                "Parent links not rebuilt on load.");
            Assert(loadedRoot.Branches[1].Status == LineStatus.Completed, "Leaf branch Completed status not preserved on load.");
            Assert(loadedRoot.MainNext!.Branches[0].Status == LineStatus.OnHold, "Leaf branch OnHold status not preserved on load.");
            Assert(loadedRoot.CountOnHoldDescendantLines() == 1, "OnHold count not preserved after reload.");

            // 验证兼容旧版仅有 isCompleted:true 的 JSON
            var legacyDoc = JsonDocumentStore.Deserialize("""
            {
              "title": "旧版文档",
              "timelines": [
                {
                  "originX": 0,
                  "originY": 0,
                  "root": { "kind": "main", "text": "旧已完成线", "isCompleted": true, "branches": [] }
                }
              ]
            }
            """);
            Assert(legacyDoc.Timelines[0].Root.Status == LineStatus.Completed,
                "Legacy isCompleted:true JSON failed to map to LineStatus.Completed.");

            var loadedFirstBranch = loadedRoot.Branches[0];
            Assert(loadedFirstBranch.MainNext is not null
                && loadedFirstBranch.MainNext.Kind == NodeKind.Branch
                && loadedFirstBranch.MainNext.Parent == loadedFirstBranch,
                "Branch sub-main chain not preserved on load.");
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    private static void TestDirtySavePoint()
    {
        var doc = new WorkflowDocument();
        var session = new DocumentSession(doc);
        Assert(!session.IsDirty, "Fresh document should not be dirty.");

        var cmd = new AddTimelineCommand(doc, 0, 0, "A");
        session.UndoRedo.Execute(cmd);
        Assert(session.IsDirty, "Document should be dirty after edit.");

        session.UndoRedo.Undo();
        Assert(!session.IsDirty, "Document should return to clean when undone to save point.");

        session.UndoRedo.Redo();
        session.NotifySaved("C:\\fake\\demo.wfdoc.json");
        Assert(!session.IsDirty, "Document should be clean after save.");
    }

    private static void TestConclusionBehaviorAndConversion()
    {
        var doc = new WorkflowDocument();
        var mgr = new UndoRedoManager();

        var addTl = new AddTimelineCommand(doc, 0, 100, "主线任务");
        mgr.Execute(addTl);
        var root = addTl.CreatedTimeline.Root;

        var addB1 = new AddBranchNodeCommand(root, "可折叠普通子任务");
        mgr.Execute(addB1);
        var b1 = addB1.CreatedNode;

        // 折叠普通子任务后再转换为结论节点 -> 应自动展开、不可折叠、不可切状态、不自动让父节点标完成
        mgr.Execute(new ToggleCollapseCommand(b1));
        Assert(b1.IsCollapsed, "Normal branch should be collapsed before conversion.");

        mgr.Execute(new ConvertNodeTypeCommand(b1, NodeType.Conclusion));
        Assert(b1.NodeType == NodeType.Conclusion, "Node did not convert to Conclusion.");
        Assert(!b1.IsCollapsed, "Conclusion node must not stay collapsed.");
        Assert(!b1.CanCollapse, "Conclusion node must report CanCollapse == false.");
        Assert(!b1.CanSwitchStatus, "Conclusion node must report CanSwitchStatus == false.");
        Assert(b1.Behavior.SurvivesAncestorCollapse, "Conclusion node behavior must survive ancestor collapse.");
        Assert(b1.Behavior.CanEditText && b1.Behavior.CanAttachFiles, "Conclusion node must allow editing text and attaching files.");
        Assert(root.Status == LineStatus.InProgress, "Parent with only conclusion child should not auto-complete.");
        Assert(root.CanMarkLineCompleted(), "Conclusion child must not block parent from being manually marked Completed.");

        // 结论节点不允许折叠和切状态
        bool blockedCollapse = false;
        try { _ = new ToggleCollapseCommand(b1); } catch (InvalidOperationException) { blockedCollapse = true; }
        Assert(blockedCollapse, "ToggleCollapseCommand should throw on Conclusion node.");

        bool blockedStatus = false;
        try { _ = new SetLineStatusCommand(b1, LineStatus.Completed); } catch (InvalidOperationException) { blockedStatus = true; }
        Assert(blockedStatus, "SetLineStatusCommand should throw on Conclusion node.");

        // 结论节点允许编辑文本和插入附件
        mgr.Execute(new EditNodeTextCommand(b1, b1.Text, "最终结论：Vulkan 帧耗时下降 12%"));
        mgr.Execute(new AddAttachmentCommand(b1, new FileAttachment { DisplayName = "report.xlsx", FilePath = @"D:\report.xlsx" }));
        Assert(b1.Text.Contains("最终结论") && b1.Attachments.Count == 1, "Conclusion node should support text edit and file attachment.");

        // JSON 持久化往返（且即使被人为写入 isCollapsed:true 也会在反序列化时纠偏）
        string json = JsonDocumentStore.Serialize(doc);
        var reloaded = JsonDocumentStore.Deserialize(json);
        var reloadedB1 = reloaded.FindNode(b1.Id)!;
        Assert(reloadedB1.NodeType == NodeType.Conclusion && !reloadedB1.IsCollapsed,
            "Conclusion node type did not survive JSON round-trip.");

        var dirtyJson = json.Replace("\"isCollapsed\": false", "\"isCollapsed\": true");
        var sanitized = JsonDocumentStore.Deserialize(dirtyJson);
        Assert(!sanitized.FindNode(b1.Id)!.IsCollapsed,
            "SanitizeNode must force Conclusion node IsCollapsed to false.");

        // 连续 Undo 回到折叠的普通节点
        Assert(mgr.Undo(), "Undo attachment failed.");
        Assert(mgr.Undo(), "Undo text edit failed.");
        Assert(mgr.Undo(), "Undo ConvertNodeTypeCommand failed.");
        Assert(b1.NodeType == NodeType.Normal && b1.IsCollapsed,
            "Undo ConvertNodeTypeCommand did not restore Normal type and collapsed state.");
    }

    private static void TestConclusionCollapsedTopology()
    {
        var doc = new WorkflowDocument();
        var mgr = new UndoRedoManager();
        var engine = new TreeLayoutEngine(new StubTextMeasurer());

        // 构造树：
        // M1(collapsed) -> M2
        //  └─ N1 -> C1 -> N2 -> C2
        //      │          └─ C4
        //      └─ N3 -> C5
        //          └─ N4 -> C6
        var addTl = new AddTimelineCommand(doc, 0, 100, "M1");
        mgr.Execute(addTl);
        var m1 = addTl.CreatedTimeline.Root;

        var m2 = new InsertMainNodeCommand(m1, "M2");
        mgr.Execute(m2);

        var n1Cmd = new AddBranchNodeCommand(m1, "N1");
        mgr.Execute(n1Cmd);
        var n1 = n1Cmd.CreatedNode;

        var c1Cmd = new InsertMainNodeCommand(n1, "C1");
        mgr.Execute(c1Cmd);
        var c1 = c1Cmd.CreatedNode;
        mgr.Execute(new ConvertNodeTypeCommand(c1, NodeType.Conclusion));

        var n2Cmd = new InsertMainNodeCommand(c1, "N2");
        mgr.Execute(n2Cmd);
        var n2 = n2Cmd.CreatedNode;

        var c2Cmd = new InsertMainNodeCommand(n2, "C2");
        mgr.Execute(c2Cmd);
        var c2 = c2Cmd.CreatedNode;
        mgr.Execute(new ConvertNodeTypeCommand(c2, NodeType.Conclusion));

        var c4Cmd = new AddBranchNodeCommand(n2, "C4");
        mgr.Execute(c4Cmd);
        var c4 = c4Cmd.CreatedNode;
        mgr.Execute(new ConvertNodeTypeCommand(c4, NodeType.Conclusion));

        var n3Cmd = new AddBranchNodeCommand(n1, "N3");
        mgr.Execute(n3Cmd);
        var n3 = n3Cmd.CreatedNode;

        var c5Cmd = new InsertMainNodeCommand(n3, "C5");
        mgr.Execute(c5Cmd);
        var c5 = c5Cmd.CreatedNode;
        mgr.Execute(new ConvertNodeTypeCommand(c5, NodeType.Conclusion));

        var n4Cmd = new AddBranchNodeCommand(n3, "N4");
        mgr.Execute(n4Cmd);
        var n4 = n4Cmd.CreatedNode;

        var c6Cmd = new InsertMainNodeCommand(n4, "C6");
        mgr.Execute(c6Cmd);
        var c6 = c6Cmd.CreatedNode;
        mgr.Execute(new ConvertNodeTypeCommand(c6, NodeType.Conclusion));

        // 折叠 M1
        mgr.Execute(new ToggleCollapseCommand(m1));
        Assert(m1.CountHiddenBranchNodes() == 4,
            $"Expected 4 hidden normal nodes (N1..N4), got {m1.CountHiddenBranchNodes()}.");

        var layout = engine.ComputeLayout(doc, 1360, 840);

        // 所有普通中间节点必须隐藏
        Assert(!layout.NodeBoxesById.ContainsKey(n1.Id)
            && !layout.NodeBoxesById.ContainsKey(n2.Id)
            && !layout.NodeBoxesById.ContainsKey(n3.Id)
            && !layout.NodeBoxesById.ContainsKey(n4.Id),
            "Normal nodes inside collapsed tree must remain hidden.");

        // 所有结论节点必须强制显示且保持 Conclusion 类型
        var conclusions = new[] { c1, c2, c4, c5, c6 };
        foreach (var c in conclusions)
        {
            Assert(c.NodeType == NodeType.Conclusion, $"Node {c.Text} lost Conclusion type.");
            Assert(layout.NodeBoxesById.TryGetValue(c.Id, out var cBox), $"Conclusion node {c.Text} was hidden by collapse.");
            Assert(cBox!.IsForcedVisibleThroughCollapse, $"Conclusion node {c.Text} should be flagged IsForcedVisibleThroughCollapse.");
        }

        // 验证相对拓扑：
        // 1) C1 和 C2 同行水平共线，且 C2 在 C1 右侧，连线为穿透横向边
        var boxC1 = layout.NodeBoxesById[c1.Id];
        var boxC2 = layout.NodeBoxesById[c2.Id];
        var boxC4 = layout.NodeBoxesById[c4.Id];
        var boxC5 = layout.NodeBoxesById[c5.Id];
        var boxC6 = layout.NodeBoxesById[c6.Id];

        Assert(Math.Abs(boxC1.Rect.CenterY - boxC2.Rect.CenterY) < 0.01 && boxC2.Rect.Left > boxC1.Rect.Right,
            "C1 -> C2 lost horizontal relative topology after collapse.");
        Assert(layout.AllEdges.Any(e => e.FromNodeId == c1.Id && e.ToNodeId == c2.Id && e.IsCollapsedBypass),
            "Expected collapsed bypass horizontal edge from C1 to C2.");

        // 2) C4 挂在 C1 下方（最近可见祖先是 C1）
        Assert(boxC4.Rect.Top > boxC1.Rect.Bottom && boxC4.Rect.Left > boxC1.Rect.Left,
            "C4 should be placed as branch under its nearest visible ancestor C1.");
        Assert(layout.AllEdges.Any(e => e.FromNodeId == c1.Id && e.ToNodeId == c4.Id && e.Kind == EdgeKind.BranchFork && e.IsCollapsedBypass),
            "Expected collapsed bypass fork edge from C1 to C4.");

        // 3) C5 和 C6 互不为祖先，均直连 M1 且 C5 在 C6 上方
        Assert(layout.AllEdges.Any(e => e.FromNodeId == m1.Id && e.ToNodeId == c5.Id && e.IsCollapsedBypass),
            "Expected collapsed bypass fork edge from M1 to C5.");
        Assert(layout.AllEdges.Any(e => e.FromNodeId == m1.Id && e.ToNodeId == c6.Id && e.IsCollapsedBypass),
            "Expected collapsed bypass fork edge from M1 to C6.");
        Assert(boxC5.Rect.Bottom < boxC6.Rect.Top, "C5 should appear above C6 preserving original tree order.");

        // 4) 零节点重叠、零穿节点
        var allBoxes = layout.NodeBoxesById.Values.ToList();
        for (int i = 0; i < allBoxes.Count; i++)
        {
            for (int j = i + 1; j < allBoxes.Count; j++)
            {
                Assert(!allBoxes[i].Rect.Intersects(allBoxes[j].Rect, 1.0),
                    $"Overlap detected in collapsed conclusion projection: {allBoxes[i].Node.Text} vs {allBoxes[j].Node.Text}");
            }
        }

        // 5) 额外测试：折叠普通分支节点 B1，其横向链 B1(collapsed) -> H1 -> HC1 -> H2 -> HC2
        mgr.Execute(new ToggleCollapseCommand(m1)); // 先展开 M1
        var b1Cmd = new AddBranchNodeCommand(m2.CreatedNode, "B1");
        mgr.Execute(b1Cmd);
        var b1 = b1Cmd.CreatedNode;
        var h1 = new InsertMainNodeCommand(b1, "H1"); mgr.Execute(h1);
        var hc1 = new InsertMainNodeCommand(h1.CreatedNode, "HC1"); mgr.Execute(hc1);
        mgr.Execute(new ConvertNodeTypeCommand(hc1.CreatedNode, NodeType.Conclusion));
        var h2 = new InsertMainNodeCommand(hc1.CreatedNode, "H2"); mgr.Execute(h2);
        var hc2 = new InsertMainNodeCommand(h2.CreatedNode, "HC2"); mgr.Execute(hc2);
        mgr.Execute(new ConvertNodeTypeCommand(hc2.CreatedNode, NodeType.Conclusion));

        mgr.Execute(new ToggleCollapseCommand(b1));
        var branchCollapsedLayout = engine.ComputeLayout(doc, 1360, 840);
        Assert(!branchCollapsedLayout.NodeBoxesById.ContainsKey(h1.CreatedNode.Id)
            && !branchCollapsedLayout.NodeBoxesById.ContainsKey(h2.CreatedNode.Id),
            "Intermediate normal horizontal nodes should hide when branch head collapses.");
        var boxB1 = branchCollapsedLayout.NodeBoxesById[b1.Id];
        var boxHC1 = branchCollapsedLayout.NodeBoxesById[hc1.CreatedNode.Id];
        var boxHC2 = branchCollapsedLayout.NodeBoxesById[hc2.CreatedNode.Id];
        Assert(Math.Abs(boxB1.Rect.CenterY - boxHC1.Rect.CenterY) < 0.01
            && Math.Abs(boxHC1.Rect.CenterY - boxHC2.Rect.CenterY) < 0.01
            && boxB1.Rect.Right < boxHC1.Rect.Left && boxHC1.Rect.Right < boxHC2.Rect.Left,
            "Collapsed branch horizontal conclusions should remain horizontally aligned: B1 ==> HC1 ==> HC2.");
    }

    private static void TestConclusionAddChildAutoExpand()
    {
        var doc = new WorkflowDocument();
        var mgr = new UndoRedoManager();
        var engine = new TreeLayoutEngine(new StubTextMeasurer());

        var tl = new AddTimelineCommand(doc, 0, 100, "Root");
        mgr.Execute(tl);
        var root = tl.CreatedTimeline.Root;

        var mid = new AddBranchNodeCommand(root, "Mid");
        mgr.Execute(mid);
        var conc = new AddBranchNodeCommand(mid.CreatedNode, "Conc");
        mgr.Execute(conc);
        mgr.Execute(new ConvertNodeTypeCommand(conc.CreatedNode, NodeType.Conclusion));

        mgr.Execute(new ToggleCollapseCommand(root));
        Assert(root.IsCollapsed, "Root should be collapsed.");

        // 在被折叠树内的结论节点上新增子任务 -> 自动展开 root，使新节点可见；Undo 后 root 恢复折叠
        var newChild = new AddBranchNodeCommand(conc.CreatedNode, "NewNormalChild");
        mgr.Execute(newChild);
        Assert(!root.IsCollapsed, "Adding child under forced-visible conclusion should auto-expand blocking collapsed ancestor.");
        var layoutAfter = engine.ComputeLayout(doc, 1200, 800);
        Assert(layoutAfter.NodeBoxesById.ContainsKey(newChild.CreatedNode.Id),
            "Newly added child should be visible in layout.");

        Assert(mgr.Undo(), "Undo AddBranchNodeCommand failed.");
        Assert(root.IsCollapsed, "Undo should restore ancestor collapsed state.");
    }

    private static TimelineGraph BuildComplexTimeline(double ox, double oy)
    {
        var m1 = new WorkflowNode { Kind = NodeKind.Main, Text = "阶段一：需求梳理与原型确认" };
        var m2 = new WorkflowNode { Kind = NodeKind.Main, Text = "阶段二：核心开发与架构实现" };
        var m3 = new WorkflowNode { Kind = NodeKind.Main, Text = "阶段三：联调验收上线" };
        m1.MainNext = m2;
        m2.MainNext = m3;

        var b11 = new WorkflowNode { Kind = NodeKind.Branch, Text = "子任务 A：调研竞品" };
        var b11Next = new WorkflowNode { Kind = NodeKind.Branch, Text = "子任务 A-2：横向延续主线步骤" };
        var b11Next2 = new WorkflowNode { Kind = NodeKind.Branch, Text = "子任务 A-3：结论归档\n包含多行文本测试高度对齐" };
        b11.MainNext = b11Next;
        b11Next.MainNext = b11Next2;

        var b111 = new WorkflowNode { Kind = NodeKind.Branch, Text = "二级子任务 A1：输出报告" };
        var b111Next = new WorkflowNode { Kind = NodeKind.Branch, Text = "二级子任务 A1-2：横向评审" };
        b111.MainNext = b111Next;
        var b112 = new WorkflowNode { Kind = NodeKind.Branch, Text = "二级子任务 A2：风险清单" };
        b11.Branches.Add(b111);
        b11.Branches.Add(b112);

        var b11NextChild = new WorkflowNode { Kind = NodeKind.Branch, Text = "A-2 的下级子线分支" };
        b11Next.Branches.Add(b11NextChild);

        var b12 = new WorkflowNode { Kind = NodeKind.Branch, Text = "子任务 B：准备测试数据" };
        m1.Branches.Add(b11);
        m1.Branches.Add(b12);

        var b21 = new WorkflowNode { Kind = NodeKind.Branch, Text = "并行分支 1：数据层序列化模块开发" };
        var b22 = new WorkflowNode { Kind = NodeKind.Branch, Text = "并行分支 2：UI 径向菜单交互动画调优" };
        var b22Next = new WorkflowNode { Kind = NodeKind.Branch, Text = "并行分支 2-2：防闪退桥接验收" };
        b22.MainNext = b22Next;
        var b221 = new WorkflowNode { Kind = NodeKind.Branch, Text = "三级细化：边界命中区测试" };
        b22.Branches.Add(b221);
        m2.Branches.Add(b21);
        m2.Branches.Add(b22);

        return new TimelineGraph
        {
            OriginX = ox,
            OriginY = oy,
            Root = m1
        };
    }

    private static bool SegmentIntersectsRect(LayoutPoint a, LayoutPoint b, LayoutRect r)
    {
        double minX = Math.Min(a.X, b.X);
        double maxX = Math.Max(a.X, b.X);
        double minY = Math.Min(a.Y, b.Y);
        double maxY = Math.Max(a.Y, b.Y);

        if (maxX < r.Left || minX > r.Right || maxY < r.Top || minY > r.Bottom)
            return false;

        if (Math.Abs(a.X - b.X) < 0.01)
            return a.X > r.Left && a.X < r.Right && maxY > r.Top && minY < r.Bottom;

        if (Math.Abs(a.Y - b.Y) < 0.01)
            return a.Y > r.Top && a.Y < r.Bottom && maxX > r.Left && minX < r.Right;

        return true;
    }

    private static bool OrthogonalSegmentsCross(LayoutPoint a1, LayoutPoint a2, LayoutPoint b1, LayoutPoint b2)
    {
        bool aHoriz = Math.Abs(a1.Y - a2.Y) < 0.01;
        bool bHoriz = Math.Abs(b1.Y - b2.Y) < 0.01;
        if (aHoriz == bHoriz)
            return false;

        var (h1, h2, v1, v2) = aHoriz ? (a1, a2, b1, b2) : (b1, b2, a1, a2);
        double hxMin = Math.Min(h1.X, h2.X);
        double hxMax = Math.Max(h1.X, h2.X);
        double vyMin = Math.Min(v1.Y, v2.Y);
        double vyMax = Math.Max(v1.Y, v2.Y);

        return v1.X > hxMin + 0.5 && v1.X < hxMax - 0.5
            && h1.Y > vyMin + 0.5 && h1.Y < vyMax - 0.5;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private sealed class StubTextMeasurer : ITextMeasurer
    {
        public LayoutSize MeasureText(string text, double fontSize, string fontFamily, double maxWidth)
        {
            if (string.IsNullOrEmpty(text))
                return new LayoutSize(56, 20);

            double charW = fontSize * 0.9;
            double lineH = fontSize * 1.45;

            var rawLines = text.Split('\n');
            double maxLineW = 0;
            int totalLines = 0;

            foreach (var raw in rawLines)
            {
                double lineW = Math.Max(1, raw.Length) * charW;
                if (double.IsInfinity(maxWidth) || lineW <= maxWidth)
                {
                    maxLineW = Math.Max(maxLineW, lineW);
                    totalLines += 1;
                }
                else
                {
                    int wrappedLines = (int)Math.Ceiling(lineW / maxWidth);
                    maxLineW = Math.Max(maxLineW, maxWidth);
                    totalLines += wrappedLines;
                }
            }

            return new LayoutSize(maxLineW, totalLines * lineH);
        }
    }
}
