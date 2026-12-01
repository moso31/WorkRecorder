using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WorkflowRecorder.Models;

namespace WorkflowRecorder.Controls;

public sealed class OutlineEntry
{
    public required Guid Key { get; init; }

    public required WorkflowNode TargetNode { get; init; }

    public bool IsTimelineGroup { get; init; }

    public int TimelineIndex { get; init; }

    public int DescendantNodeCount { get; init; }

    public List<OutlineEntry> Children { get; } = [];
}

public sealed class WorkflowOutlinePanel : Grid
{
    private static readonly FontFamily UiFont = new("Microsoft YaHei UI");
    private static readonly SolidColorBrush HeaderBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(248, 250, 252)));
    private static readonly SolidColorBrush HeaderBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(203, 213, 225)));
    private static readonly SolidColorBrush TitleBrush = Freeze(new SolidColorBrush(Color.FromRgb(30, 41, 59)));
    private static readonly SolidColorBrush SubtleTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(100, 116, 139)));
    private static readonly SolidColorBrush MutedTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(148, 163, 184)));
    private static readonly SolidColorBrush CountBadgeBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(226, 232, 240)));
    private static readonly SolidColorBrush MainAccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(37, 99, 235)));
    private static readonly SolidColorBrush BranchAccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(13, 148, 136)));
    private static readonly SolidColorBrush ConclusionBrush = Freeze(new SolidColorBrush(Color.FromRgb(124, 58, 237)));
    private static readonly SolidColorBrush CompletedBrush = Freeze(new SolidColorBrush(Color.FromRgb(22, 163, 74)));
    private static readonly SolidColorBrush OnHoldBrush = Freeze(new SolidColorBrush(Color.FromRgb(217, 119, 6)));
    private static readonly SolidColorBrush CollapsedTagBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(241, 245, 249)));

    private readonly TextBlock _countBadgeText;
    private readonly Button _expandAllButton;
    private readonly Button _collapseAllButton;
    private readonly TreeView _treeView;
    private readonly TextBlock _emptyHint;

    private readonly Dictionary<Guid, TreeViewItem> _itemsByNodeId = [];
    private readonly Dictionary<Guid, TreeViewItem> _itemsByKey = [];
    private readonly HashSet<Guid> _collapsedKeys = [];

    private bool _isRebuilding;
    private bool _isSyncingSelection;

    public WorkflowOutlinePanel()
    {
        Background = Brushes.White;
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var headerBorder = new Border
        {
            Background = HeaderBgBrush,
            BorderBrush = HeaderBorderBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 0, 8, 0)
        };

        var headerDock = new DockPanel { LastChildFill = true };

        var actionPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(actionPanel, Dock.Right);

        _expandAllButton = CreateHeaderActionButton("展开", "展开大纲中的所有节点");
        _expandAllButton.Click += (_, _) => SetAllExpanded(true);

        _collapseAllButton = CreateHeaderActionButton("折叠", "折叠大纲中的所有节点");
        _collapseAllButton.Margin = new Thickness(2, 0, 0, 0);
        _collapseAllButton.Click += (_, _) => SetAllExpanded(false);

        actionPanel.Children.Add(_expandAllButton);
        actionPanel.Children.Add(_collapseAllButton);
        headerDock.Children.Add(actionPanel);

        var titlePanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        titlePanel.Children.Add(new TextBlock
        {
            Text = "大纲",
            FontFamily = UiFont,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TitleBrush,
            VerticalAlignment = VerticalAlignment.Center
        });

        _countBadgeText = new TextBlock
        {
            Text = "0",
            FontFamily = UiFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = SubtleTextBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        titlePanel.Children.Add(new Border
        {
            Margin = new Thickness(6, 0, 0, 0),
            Padding = new Thickness(6, 1, 6, 1),
            CornerRadius = new CornerRadius(8),
            Background = CountBadgeBgBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Child = _countBadgeText
        });

        headerDock.Children.Add(titlePanel);
        headerBorder.Child = headerDock;
        SetRow(headerBorder, 0);
        Children.Add(headerBorder);

        var bodyGrid = new Grid();
        SetRow(bodyGrid, 1);

        _treeView = new TreeView
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6, 6, 6, 8)
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_treeView, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(_treeView, ScrollBarVisibility.Auto);
        _treeView.SelectedItemChanged += OnTreeViewSelectedItemChanged;
        bodyGrid.Children.Add(_treeView);

        _emptyHint = new TextBlock
        {
            Text = "当前文档暂无节点\n可通过顶部「创建」菜单新增时间线",
            FontFamily = UiFont,
            FontSize = 12,
            Foreground = MutedTextBrush,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16),
            Visibility = Visibility.Collapsed
        };
        bodyGrid.Children.Add(_emptyHint);

        Children.Add(bodyGrid);
    }

    public event EventHandler<Guid>? NodeActivated;

    public static List<OutlineEntry> BuildEntries(WorkflowDocument document)
    {
        var roots = new List<OutlineEntry>(document.Timelines.Count);
        for (int i = 0; i < document.Timelines.Count; i++)
        {
            var timeline = document.Timelines[i];
            var group = new OutlineEntry
            {
                Key = timeline.Id,
                TargetNode = timeline.Root,
                IsTimelineGroup = true,
                TimelineIndex = i + 1,
                DescendantNodeCount = timeline.EnumerateAllNodes().Count()
            };

            AppendLineChain(group.Children, timeline.Root);
            roots.Add(group);
        }
        return roots;
    }

    public void Rebuild(DocumentSession? session)
    {
        _isRebuilding = true;
        try
        {
            _treeView.Items.Clear();
            _itemsByNodeId.Clear();
            _itemsByKey.Clear();

            if (session is null || session.Document.Timelines.Count == 0)
            {
                _countBadgeText.Text = "0";
                _expandAllButton.IsEnabled = false;
                _collapseAllButton.IsEnabled = false;
                _emptyHint.Visibility = Visibility.Visible;
                return;
            }

            var doc = session.Document;
            var entries = BuildEntries(doc);
            bool showCompletion = doc.ShowCompletionStatus;
            var itemStyle = TryFindResource("OutlineTreeViewItemStyle") as Style;

            foreach (var entry in entries)
            {
                var item = CreateTreeViewItem(entry, showCompletion, itemStyle);
                _treeView.Items.Add(item);
            }

            _countBadgeText.Text = doc.TotalNodeCount.ToString();
            _expandAllButton.IsEnabled = true;
            _collapseAllButton.IsEnabled = true;
            _emptyHint.Visibility = Visibility.Collapsed;
        }
        finally
        {
            _isRebuilding = false;
        }

        SyncSelection(session?.SelectedNodeId);
    }

    public void SyncSelection(Guid? nodeId)
    {
        _isSyncingSelection = true;
        try
        {
            if (nodeId is Guid id && _itemsByNodeId.TryGetValue(id, out var targetItem))
            {
                ExpandAncestors(targetItem);
                if (!targetItem.IsSelected)
                    targetItem.IsSelected = true;
                targetItem.BringIntoView();
                return;
            }

            if (_treeView.SelectedItem is TreeViewItem current)
                current.IsSelected = false;
        }
        finally
        {
            _isSyncingSelection = false;
        }
    }

    public void SetAllExpanded(bool expanded)
    {
        foreach (var (key, item) in _itemsByKey)
        {
            if (!item.HasItems)
                continue;

            item.IsExpanded = expanded;
            if (expanded)
                _collapsedKeys.Remove(key);
            else
                _collapsedKeys.Add(key);
        }
    }

    private static void AppendLineChain(List<OutlineEntry> targetList, WorkflowNode lineHead)
    {
        foreach (var step in lineHead.GetLineChain())
        {
            var entry = new OutlineEntry
            {
                Key = step.Id,
                TargetNode = step,
                IsTimelineGroup = false
            };

            foreach (var branch in step.Branches)
            {
                AppendLineChain(entry.Children, branch);
            }

            targetList.Add(entry);
        }
    }

    private TreeViewItem CreateTreeViewItem(OutlineEntry entry, bool showCompletion, Style? itemStyle)
    {
        var item = new TreeViewItem
        {
            Header = BuildItemHeader(entry, showCompletion),
            Tag = entry,
            IsExpanded = !_collapsedKeys.Contains(entry.Key),
            ToolTip = BuildItemToolTip(entry, showCompletion)
        };

        if (itemStyle is not null)
            item.Style = itemStyle;

        item.Expanded += OnTreeViewItemExpansionChanged;
        item.Collapsed += OnTreeViewItemExpansionChanged;
        item.PreviewMouseLeftButtonDown += OnTreeViewItemPreviewMouseLeftButtonDown;

        _itemsByKey[entry.Key] = item;
        if (!entry.IsTimelineGroup)
            _itemsByNodeId[entry.TargetNode.Id] = item;

        foreach (var child in entry.Children)
        {
            item.Items.Add(CreateTreeViewItem(child, showCompletion, itemStyle));
        }

        return item;
    }

    private static UIElement BuildItemHeader(OutlineEntry entry, bool showCompletion)
    {
        var dock = new DockPanel { LastChildFill = true };

        if (entry.IsTimelineGroup)
        {
            var root = entry.TargetNode;
            if (showCompletion && root.CanSwitchStatus)
            {
                var statusBadge = CreateStatusIndicator(root.Status);
                if (statusBadge is not null)
                {
                    DockPanel.SetDock(statusBadge, Dock.Right);
                    dock.Children.Add(statusBadge);
                }
            }

            var countText = new TextBlock
            {
                Text = entry.DescendantNodeCount.ToString(),
                FontFamily = UiFont,
                FontSize = 10.5,
                Foreground = MutedTextBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 2, 0)
            };
            DockPanel.SetDock(countText, Dock.Right);
            dock.Children.Add(countText);

            var icon = new TextBlock
            {
                Text = "◆",
                FontFamily = UiFont,
                FontSize = 10,
                Foreground = MainAccentBrush,
                Width = 15,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };
            DockPanel.SetDock(icon, Dock.Left);
            dock.Children.Add(icon);

            dock.Children.Add(new TextBlock
            {
                Text = $"时间线 {entry.TimelineIndex}",
                FontFamily = UiFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = TitleBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            return dock;
        }

        var node = entry.TargetNode;

        if (showCompletion && node.IsLineHead && node.CanSwitchStatus)
        {
            var statusBadge = CreateStatusIndicator(node.Status);
            if (statusBadge is not null)
            {
                DockPanel.SetDock(statusBadge, Dock.Right);
                dock.Children.Add(statusBadge);
            }
        }

        if (node.Attachments.Count > 0)
        {
            var attachText = new TextBlock
            {
                Text = node.Attachments.Count > 1 ? $"📎{node.Attachments.Count}" : "📎",
                FontFamily = UiFont,
                FontSize = 10.5,
                Foreground = SubtleTextBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };
            DockPanel.SetDock(attachText, Dock.Right);
            dock.Children.Add(attachText);
        }

        if (node.IsCollapsed)
        {
            var collapsedBadge = new Border
            {
                Margin = new Thickness(4, 0, 0, 0),
                Padding = new Thickness(4, 0, 4, 0),
                CornerRadius = new CornerRadius(3),
                Background = CollapsedTagBgBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "已折",
                    FontFamily = UiFont,
                    FontSize = 9.5,
                    Foreground = MutedTextBrush
                }
            };
            DockPanel.SetDock(collapsedBadge, Dock.Right);
            dock.Children.Add(collapsedBadge);
        }

        var (glyph, glyphBrush) = node.Kind == NodeKind.Main
            ? (node.IsLineContinuation ? "→" : "●", MainAccentBrush)
            : (node.IsLineContinuation ? "→" : "↳", BranchAccentBrush);

        var glyphText = new TextBlock
        {
            Text = glyph,
            FontFamily = UiFont,
            FontSize = glyph == "●" ? 8.5 : 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = glyphBrush,
            Width = 15,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0)
        };
        DockPanel.SetDock(glyphText, Dock.Left);
        dock.Children.Add(glyphText);

        if (node.NodeType == NodeType.Conclusion)
        {
            var starText = new TextBlock
            {
                Text = "★",
                FontFamily = UiFont,
                FontSize = 11,
                Foreground = ConclusionBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 3, 0)
            };
            DockPanel.SetDock(starText, Dock.Left);
            dock.Children.Add(starText);
        }

        bool isEmpty = string.IsNullOrWhiteSpace(node.Text);
        dock.Children.Add(new TextBlock
        {
            Text = FormatDisplayText(node.Text),
            FontFamily = UiFont,
            FontSize = 12,
            FontStyle = isEmpty ? FontStyles.Italic : FontStyles.Normal,
            Foreground = isEmpty ? MutedTextBrush : TitleBrush,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        return dock;
    }

    private static TextBlock? CreateStatusIndicator(LineStatus status)
    {
        return status switch
        {
            LineStatus.Completed => new TextBlock
            {
                Text = "✓",
                FontFamily = UiFont,
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Foreground = CompletedBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5, 0, 0, 0)
            },
            LineStatus.OnHold => new TextBlock
            {
                Text = "⏸",
                FontFamily = UiFont,
                FontSize = 10.5,
                Foreground = OnHoldBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5, 0, 0, 0)
            },
            _ => null
        };
    }

    private static string BuildItemToolTip(OutlineEntry entry, bool showCompletion)
    {
        var node = entry.TargetNode;
        string body = string.IsNullOrWhiteSpace(node.Text) ? "（未命名节点）" : node.Text.Trim();

        if (entry.IsTimelineGroup)
            return $"时间线 {entry.TimelineIndex}（共 {entry.DescendantNodeCount} 个节点）\n起点：{body}";

        string role = node.Kind == NodeKind.Main
            ? (node.IsLineContinuation ? "主线后续" : "主线起点")
            : (node.IsLineContinuation ? "子任务后续" : "子任务起点");

        var meta = new List<string> { $"{node.Behavior.DisplayName} · {role}" };

        if (showCompletion && node.CanSwitchStatus)
        {
            var status = node.GetLineHead().Status;
            meta.Add(status switch
            {
                LineStatus.Completed => "已完成",
                LineStatus.OnHold => "已搁置",
                _ => "进行中"
            });
        }

        if (node.IsCollapsed)
            meta.Add("画布已折叠");
        if (node.Attachments.Count > 0)
            meta.Add($"{node.Attachments.Count} 个附件");

        return $"{body}\n[{string.Join(" | ", meta)}]";
    }

    private static string FormatDisplayText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "（未命名节点）";

        var lines = text.Replace("\r\n", "\n").Split('\n');
        var first = lines[0].Trim();
        if (string.IsNullOrEmpty(first))
            first = lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim() ?? "（未命名节点）";

        return lines.Length > 1 ? $"{first} …" : first;
    }

    private Button CreateHeaderActionButton(string text, string toolTip)
    {
        var btn = new Button
        {
            Content = text,
            ToolTip = toolTip,
            FontFamily = UiFont,
            FontSize = 11,
            Foreground = SubtleTextBrush,
            Padding = new Thickness(6, 2, 6, 2),
            Cursor = Cursors.Hand
        };
        if (TryFindResource("OutlineActionButtonStyle") is Style style)
            btn.Style = style;
        return btn;
    }

    private void OnTreeViewItemExpansionChanged(object sender, RoutedEventArgs e)
    {
        if (_isRebuilding || !ReferenceEquals(sender, e.OriginalSource))
            return;

        if (sender is TreeViewItem { Tag: OutlineEntry entry } item)
        {
            if (item.IsExpanded)
                _collapsedKeys.Remove(entry.Key);
            else
                _collapsedKeys.Add(entry.Key);
        }
    }

    private void OnTreeViewItemPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TreeViewItem { Tag: OutlineEntry entry } item)
            return;

        if (IsInsideToggleButton(e.OriginalSource as DependencyObject))
            return;

        if (!ReferenceEquals(FindAncestorTreeViewItem(e.OriginalSource as DependencyObject), item))
            return;

        if (item.IsSelected)
            NodeActivated?.Invoke(this, entry.TargetNode.Id);
    }

    private void OnTreeViewSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_isRebuilding || _isSyncingSelection)
            return;

        if (e.NewValue is TreeViewItem { Tag: OutlineEntry entry })
            NodeActivated?.Invoke(this, entry.TargetNode.Id);
    }

    private static void ExpandAncestors(TreeViewItem item)
    {
        var parent = ItemsControl.ItemsControlFromItemContainer(item);
        while (parent is TreeViewItem parentItem)
        {
            parentItem.IsExpanded = true;
            parent = ItemsControl.ItemsControlFromItemContainer(parentItem);
        }
    }

    private static bool IsInsideToggleButton(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is ToggleButton)
                return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private static TreeViewItem? FindAncestorTreeViewItem(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is TreeViewItem item)
                return item;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
