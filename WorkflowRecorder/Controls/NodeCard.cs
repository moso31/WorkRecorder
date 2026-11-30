using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using WorkflowRecorder.Layout;
using WorkflowRecorder.Models;

namespace WorkflowRecorder.Controls;

public sealed class NodeCard : Border
{
    internal const double DefaultCornerRadius = 10;
    internal const double DefaultBorderThickness = 1.5;

    private static readonly SolidColorBrush MainBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(37, 99, 235)));
    private static readonly SolidColorBrush MainBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(255, 255, 255)));
    private static readonly SolidColorBrush MainSelectedBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(239, 246, 255)));
    private static readonly SolidColorBrush BranchBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(13, 148, 136)));
    private static readonly SolidColorBrush BranchBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(255, 255, 255)));
    private static readonly SolidColorBrush BranchSelectedBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(240, 253, 250)));
    private static readonly SolidColorBrush TextBrush = Freeze(new SolidColorBrush(Color.FromRgb(30, 41, 59)));
    private static readonly SolidColorBrush PlaceholderBrush = Freeze(new SolidColorBrush(Color.FromRgb(148, 163, 184)));
    private static readonly SolidColorBrush BadgeBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(226, 232, 240)));
    private static readonly SolidColorBrush BadgeTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(51, 65, 85)));
    private static readonly SolidColorBrush RootAccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(37, 99, 235)));
    private static readonly SolidColorBrush DoneBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(220, 252, 231)));
    private static readonly SolidColorBrush DoneBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(22, 163, 74)));
    private static readonly SolidColorBrush DoneTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(21, 128, 61)));
    private static readonly SolidColorBrush DoneCardBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(240, 253, 244)));
    private static readonly SolidColorBrush InProgressBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(254, 243, 199)));
    private static readonly SolidColorBrush InProgressBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(217, 119, 6)));
    private static readonly SolidColorBrush InProgressTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(180, 83, 9)));
    private static readonly SolidColorBrush OnHoldBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(241, 245, 249)));
    private static readonly SolidColorBrush OnHoldBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(100, 116, 139)));
    private static readonly SolidColorBrush OnHoldTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(71, 85, 105)));
    private static readonly SolidColorBrush OnHoldCardBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(248, 250, 252)));
    private static readonly SolidColorBrush LinkBrush = Freeze(new SolidColorBrush(Color.FromRgb(37, 99, 235)));
    private static readonly SolidColorBrush LinkHoverBrush = Freeze(new SolidColorBrush(Color.FromRgb(29, 78, 216)));
    private static readonly SolidColorBrush LinkDividerBrush = Freeze(new SolidColorBrush(Color.FromRgb(226, 232, 240)));
    private static readonly SolidColorBrush ConclusionBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(124, 58, 237)));
    private static readonly SolidColorBrush ConclusionBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(250, 245, 255)));
    private static readonly SolidColorBrush ConclusionSelectedBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(243, 232, 255)));
    private static readonly SolidColorBrush ConclusionBadgeBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(124, 58, 237)));
    private static readonly SolidColorBrush ConclusionBadgeBorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(109, 40, 217)));
    private static readonly SolidColorBrush ConclusionBadgeTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(255, 255, 255)));

    private readonly LayoutConfig _config;
    private readonly Grid _rootGrid;
    private readonly Border _leftAccent;
    private readonly TextBlock _displayText;
    private readonly TextBox _editor;
    private readonly Border _attachmentsHost;
    private readonly StackPanel _attachmentsPanel;
    private readonly Border _truncatedBadge;
    private readonly Border _collapsedBadge;
    private readonly TextBlock _collapsedBadgeText;
    private readonly StackPanel _statusBadgesPanel;
    private readonly Border _typeBadge;
    private readonly TextBlock _typeBadgeText;
    private readonly Border _statusBadge;
    private readonly TextBlock _statusBadgeText;
    private readonly Border _onHoldCountBadge;
    private readonly TextBlock _onHoldCountBadgeText;
    private readonly TextBlock _rootGrip;

    private bool _isEditing;
    private bool _isSelected;
    private bool _showCompletionStatus = true;
    private bool _isForcedVisibleThroughCollapse;
    private string _editInitialText = string.Empty;
    private bool _suppressCommitOnBlur;

    private enum CardDragMode
    {
        None,
        MoveTimelineRoot,
        ReorderBranch
    }

    private bool _pointerPressed;
    private CardDragMode _activeDragMode;
    private Point _pressScreenPoint;

    public NodeCard(WorkflowNode node, LayoutConfig config)
    {
        Node = node;
        _config = config;
        CornerRadius = new CornerRadius(DefaultCornerRadius);
        BorderThickness = new Thickness(DefaultBorderThickness);
        SnapsToDevicePixels = true;
        Cursor = Cursors.Hand;
        AllowDrop = true;

        Effect = new DropShadowEffect
        {
            Color = Color.FromRgb(15, 23, 42),
            BlurRadius = 10,
            ShadowDepth = 2,
            Opacity = 0.08
        };

        _rootGrid = new Grid();
        _rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
        _rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _leftAccent = new Border
        {
            CornerRadius = new CornerRadius(8, 0, 0, 8),
            Background = node.Kind == NodeKind.Main ? MainBorderBrush : BranchBorderBrush
        };
        Grid.SetColumn(_leftAccent, 0);
        _rootGrid.Children.Add(_leftAccent);

        var contentGrid = new Grid
        {
            Margin = new Thickness(9, 7, 10, 7)
        };
        contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        contentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(contentGrid, 1);

        _displayText = new TextBlock
        {
            FontFamily = new FontFamily(config.FontFamily),
            FontSize = config.FontSize,
            Foreground = TextBrush,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetRow(_displayText, 0);
        contentGrid.Children.Add(_displayText);

        _editor = new TextBox
        {
            FontFamily = new FontFamily(config.FontFamily),
            FontSize = config.FontSize,
            Foreground = TextBrush,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalContentAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        _editor.TextChanged += OnEditorTextChanged;
        _editor.LostKeyboardFocus += OnEditorLostFocus;
        _editor.PreviewKeyDown += OnEditorPreviewKeyDown;
        Grid.SetRow(_editor, 0);
        contentGrid.Children.Add(_editor);

        _attachmentsPanel = new StackPanel
        {
            Orientation = Orientation.Vertical
        };
        _attachmentsHost = new Border
        {
            BorderBrush = LinkDividerBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 5, 0, 0),
            Padding = new Thickness(0, 3, 0, 0),
            Visibility = Visibility.Collapsed,
            Child = _attachmentsPanel
        };
        Grid.SetRow(_attachmentsHost, 1);
        contentGrid.Children.Add(_attachmentsHost);

        DragOver += OnCardDragOver;
        Drop += OnCardDrop;

        _rootGrip = new TextBlock
        {
            Text = "⋮⋮",
            FontSize = 10,
            Foreground = RootAccentBrush,
            Opacity = 0.55,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(-7, -5, 0, 0),
            Cursor = Cursors.SizeAll,
            ToolTip = "拖动可移动整条时间线",
            Visibility = node.IsRoot ? Visibility.Visible : Visibility.Collapsed
        };
        contentGrid.Children.Add(_rootGrip);

        _statusBadgeText = new TextBlock
        {
            FontFamily = new FontFamily(config.FontFamily),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold
        };
        _statusBadge = new Border
        {
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 1, 6, 1),
            Cursor = Cursors.Hand,
            Child = _statusBadgeText
        };
        _statusBadge.MouseLeftButtonDown += (s, e) =>
        {
            e.Handled = true;
            ToggleCompletionRequested?.Invoke(this, EventArgs.Empty);
        };

        _onHoldCountBadgeText = new TextBlock
        {
            FontFamily = new FontFamily(config.FontFamily),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = OnHoldTextBrush
        };
        _onHoldCountBadge = new Border
        {
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(4, 0, 0, 0),
            Background = OnHoldBgBrush,
            BorderBrush = OnHoldBorderBrush,
            Visibility = Visibility.Collapsed,
            Child = _onHoldCountBadgeText
        };
        _onHoldCountBadge.MouseLeftButtonDown += (_, e) => e.Handled = true;

        _typeBadgeText = new TextBlock
        {
            FontFamily = new FontFamily(config.FontFamily),
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = ConclusionBadgeTextBrush
        };
        _typeBadge = new Border
        {
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(0, 0, 4, 0),
            Background = ConclusionBadgeBgBrush,
            BorderBrush = ConclusionBadgeBorderBrush,
            Visibility = Visibility.Collapsed,
            Child = _typeBadgeText
        };
        _typeBadge.MouseLeftButtonDown += (_, e) => e.Handled = true;

        _statusBadgesPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -17, -6, 0),
            Visibility = Visibility.Collapsed
        };
        _statusBadgesPanel.Children.Add(_typeBadge);
        _statusBadgesPanel.Children.Add(_statusBadge);
        _statusBadgesPanel.Children.Add(_onHoldCountBadge);
        contentGrid.Children.Add(_statusBadgesPanel);

        _truncatedBadge = new Border
        {
            Background = BadgeBgBrush,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -4, -3),
            Visibility = Visibility.Collapsed,
            Child = new TextBlock
            {
                Text = "…",
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = BadgeTextBrush
            }
        };
        Grid.SetRowSpan(_truncatedBadge, 2);
        contentGrid.Children.Add(_truncatedBadge);

        _collapsedBadgeText = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White
        };
        _collapsedBadge = new Border
        {
            Background = node.Kind == NodeKind.Main ? MainBorderBrush : BranchBorderBrush,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(6, 1, 6, 1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, -16),
            Cursor = Cursors.Hand,
            ToolTip = "点击展开已折叠内容",
            Visibility = Visibility.Collapsed,
            Child = _collapsedBadgeText
        };
        _collapsedBadge.MouseLeftButtonDown += (s, e) =>
        {
            e.Handled = true;
            ToggleCollapseRequested?.Invoke(this, EventArgs.Empty);
        };
        Grid.SetRowSpan(_collapsedBadge, 2);
        contentGrid.Children.Add(_collapsedBadge);

        _rootGrid.Children.Add(contentGrid);
        Child = _rootGrid;

        MouseEnter += (_, _) => HoverEntered?.Invoke(this, EventArgs.Empty);
        MouseLeave += (_, _) => HoverLeft?.Invoke(this, EventArgs.Empty);
        MouseLeftButtonDown += OnCardMouseLeftButtonDown;
        MouseMove += OnCardMouseMove;
        MouseLeftButtonUp += OnCardMouseLeftButtonUp;
        LostMouseCapture += (_, _) =>
        {
            if (!_pointerPressed || IsMouseCaptured)
                return;
            _pointerPressed = false;
            if (_activeDragMode != CardDragMode.None)
            {
                _activeDragMode = CardDragMode.None;
                Opacity = 1;
                DragCancelled?.Invoke(this, EventArgs.Empty);
            }
        };

        ApplyVisualStyle();
    }

    public WorkflowNode Node { get; }

    public bool IsEditing => _isEditing;

    public string CurrentEditingText => _editor.Text;

    public event EventHandler? HoverEntered;
    public event EventHandler? HoverLeft;
    public event EventHandler? Selected;
    public event EventHandler? EditStarted;
    public event EventHandler<string>? LiveTextChanged;
    public event EventHandler<(string OldText, string NewText)>? EditCommitted;
    public event EventHandler? EditCancelled;
    public event EventHandler? ToggleCollapseRequested;
    public event EventHandler? ToggleCompletionRequested;
    public event EventHandler<FileAttachment>? AttachmentOpenRequested;
    public event EventHandler<FileAttachment>? AttachmentRemoveRequested;
    public event EventHandler<string[]>? FilesDropped;
    public event EventHandler<Point>? RootDragStarted;
    public event EventHandler<Point>? RootDragDelta;
    public event EventHandler<Point>? RootDragEnded;
    public event EventHandler<Point>? BranchReorderStarted;
    public event EventHandler<Point>? BranchReorderDelta;
    public event EventHandler<Point>? BranchReorderEnded;
    public event EventHandler? DragCancelled;

    internal void SetSelected(bool selected)
    {
        _isSelected = selected;
        ApplyVisualStyle();
        Panel.SetZIndex(this, _isEditing ? 100 : (selected ? 20 : 10));
    }

    public void UpdateFromLayout(NodeLayoutBox box, bool isSelected, bool showCompletionStatus)
    {
        _isSelected = isSelected;
        _showCompletionStatus = showCompletionStatus;
        _isForcedVisibleThroughCollapse = box.IsForcedVisibleThroughCollapse;
        Width = box.Rect.Width;
        Height = box.Rect.Height;

        var behavior = Node.Behavior;
        bool isConclusion = Node.NodeType == NodeType.Conclusion;
        bool compactCollapsed = !_isEditing && Node.IsCompactCollapsed;

        if (!_isEditing)
        {
            _displayText.TextWrapping = compactCollapsed ? TextWrapping.NoWrap : TextWrapping.Wrap;
            if (string.IsNullOrEmpty(Node.Text))
            {
                _displayText.Text = isConclusion ? "点击输入结论…" : "点击输入文字…";
                _displayText.Foreground = PlaceholderBrush;
            }
            else if (compactCollapsed)
            {
                var firstLine = Node.Text.Split('\n')[0].Trim();
                _displayText.Text = string.IsNullOrEmpty(firstLine) ? "（已折叠）" : firstLine;
                _displayText.Foreground = TextBrush;
            }
            else
            {
                _displayText.Text = Node.Text;
                _displayText.Foreground = TextBrush;
            }
        }

        if (!_isEditing && Node.IsRoot)
        {
            _rootGrip.Visibility = Visibility.Visible;
            _rootGrip.Foreground = isConclusion ? ConclusionBorderBrush : RootAccentBrush;
            _rootGrip.Cursor = Cursors.SizeAll;
            _rootGrip.ToolTip = "拖动可移动整条时间线";
        }
        else if (!_isEditing)
        {
            _rootGrip.Visibility = Visibility.Visible;
            _rootGrip.Foreground = isConclusion
                ? ConclusionBorderBrush
                : (Node.Kind == NodeKind.Main ? RootAccentBrush : BranchBorderBrush);
            _rootGrip.Cursor = Cursors.SizeAll;
            _rootGrip.ToolTip = "按住拖动可改接到其他节点（主体=挂子任务，右侧=横向延续，缝隙=调序）";
        }
        else
        {
            _rootGrip.Visibility = Visibility.Collapsed;
        }

        bool showTypeBadge = !string.IsNullOrEmpty(behavior.TypeBadgeText);
        if (showTypeBadge)
        {
            _typeBadgeText.Text = behavior.TypeBadgeText;
            _typeBadge.Visibility = Visibility.Visible;
            _typeBadge.Margin = new Thickness(0);
            _typeBadge.ToolTip = _isForcedVisibleThroughCollapse
                ? $"{behavior.DisplayName}（上级已折叠，按拓扑关系强制显示）"
                : $"{behavior.DisplayName}（不可折叠，不可切换状态）";
        }
        else
        {
            _typeBadge.Visibility = Visibility.Collapsed;
        }

        bool showLineStatus = showCompletionStatus && Node.IsLineHead && Node.CanSwitchStatus;
        if (showLineStatus)
        {
            _statusBadge.Visibility = Visibility.Visible;
            _statusBadge.Cursor = Cursors.Hand;
            if (showTypeBadge)
                _typeBadge.Margin = new Thickness(0, 0, 4, 0);

            int inProgressChildren = Node.CountIncompleteDescendantLines();
            int onHoldChildren = Node.CountOnHoldDescendantLines();

            if (Node.Status == LineStatus.Completed)
            {
                _statusBadgeText.Text = "✓ 已完成";
                _statusBadgeText.Foreground = DoneTextBrush;
                _statusBadge.Background = DoneBgBrush;
                _statusBadge.BorderBrush = DoneBorderBrush;
                _statusBadge.ToolTip = "已完成（点击切换为「已搁置」）";
            }
            else if (Node.Status == LineStatus.OnHold)
            {
                _statusBadgeText.Text = "⏸ 已搁置";
                _statusBadgeText.Foreground = OnHoldTextBrush;
                _statusBadge.Background = OnHoldBgBrush;
                _statusBadge.BorderBrush = OnHoldBorderBrush;
                _statusBadge.ToolTip = "已搁置（点击切换为「进行中」）";
            }
            else if (inProgressChildren > 0)
            {
                _statusBadgeText.Text = "● 进行中";
                _statusBadgeText.Foreground = InProgressTextBrush;
                _statusBadge.Background = InProgressBgBrush;
                _statusBadge.BorderBrush = InProgressBorderBrush;
                _statusBadge.ToolTip = $"还有 {inProgressChildren} 条进行中子任务，暂不可标已完成；点击将跳过已完成切为「已搁置」";
            }
            else
            {
                _statusBadgeText.Text = "● 进行中";
                _statusBadgeText.Foreground = InProgressTextBrush;
                _statusBadge.Background = InProgressBgBrush;
                _statusBadge.BorderBrush = InProgressBorderBrush;
                _statusBadge.ToolTip = "进行中（点击切换为「已完成」）";
            }

            if (onHoldChildren > 0)
            {
                _onHoldCountBadgeText.Text = $"⏸ {onHoldChildren}项搁置";
                _onHoldCountBadge.ToolTip = $"下级共有 {onHoldChildren} 条子任务处于「已搁置」状态";
                _onHoldCountBadge.Visibility = Visibility.Visible;
            }
            else
            {
                _onHoldCountBadge.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            _statusBadge.Visibility = Visibility.Collapsed;
            _onHoldCountBadge.Visibility = Visibility.Collapsed;
        }

        _statusBadgesPanel.Visibility = showTypeBadge || showLineStatus
            ? Visibility.Visible
            : Visibility.Collapsed;

        _truncatedBadge.Visibility = box.IsTruncated && !_isEditing ? Visibility.Visible : Visibility.Collapsed;

        if ((box.IsTruncated || compactCollapsed) && !_isEditing)
        {
            var preview = Node.Text.Length > 1000 ? Node.Text[..1000] + "…" : Node.Text;
            ToolTip = new ToolTip
            {
                MaxWidth = 420,
                Content = new TextBlock
                {
                    Text = preview,
                    TextWrapping = TextWrapping.Wrap
                }
            };
        }
        else
        {
            ToolTip = null;
        }

        int hiddenCount = Node.IsCollapsed ? Node.CountHiddenBranchNodes() : 0;
        if (hiddenCount > 0)
        {
            _collapsedBadgeText.Text = $"+{hiddenCount}";
            _collapsedBadge.Visibility = Visibility.Visible;
        }
        else if (compactCollapsed || (Node.IsCollapsed && Node.CanCollapse))
        {
            _collapsedBadgeText.Text = "▸ 展开";
            _collapsedBadge.Visibility = Visibility.Visible;
        }
        else
        {
            _collapsedBadge.Visibility = Visibility.Collapsed;
        }

        RebuildAttachmentsPanel(compactCollapsed);
        ApplyVisualStyle();
    }

    private void RebuildAttachmentsPanel(bool compactCollapsed)
    {
        _attachmentsPanel.Children.Clear();
        if (compactCollapsed || Node.Attachments.Count == 0)
        {
            _attachmentsHost.Visibility = Visibility.Collapsed;
            return;
        }

        _attachmentsHost.Visibility = Visibility.Visible;
        foreach (var attachment in Node.Attachments)
        {
            var currentAttachment = attachment;
            var row = new DockPanel
            {
                Margin = new Thickness(0, 1, 0, 1),
                LastChildFill = true
            };

            var removeBtn = new TextBlock
            {
                Text = "×",
                FontSize = 12,
                Foreground = PlaceholderBrush,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = "移除此文件链接"
            };
            DockPanel.SetDock(removeBtn, Dock.Right);
            removeBtn.MouseEnter += (_, _) => removeBtn.Foreground = Brushes.Crimson;
            removeBtn.MouseLeave += (_, _) => removeBtn.Foreground = PlaceholderBrush;
            removeBtn.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                AttachmentRemoveRequested?.Invoke(this, currentAttachment);
            };
            row.Children.Add(removeBtn);

            var linkText = new TextBlock
            {
                Text = $"📎 {currentAttachment.DisplayName}",
                FontFamily = new FontFamily(_config.FontFamily),
                FontSize = 11.5,
                Foreground = LinkBrush,
                TextDecorations = TextDecorations.Underline,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = $"点击打开文件：{currentAttachment.FilePath}"
            };
            linkText.MouseEnter += (_, _) => linkText.Foreground = LinkHoverBrush;
            linkText.MouseLeave += (_, _) => linkText.Foreground = LinkBrush;
            linkText.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                AttachmentOpenRequested?.Invoke(this, currentAttachment);
            };
            row.Children.Add(linkText);

            _attachmentsPanel.Children.Add(row);
        }
    }

    private void OnCardDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Link;
            e.Handled = true;
        }
    }

    private void OnCardDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0)
        {
            e.Handled = true;
            FilesDropped?.Invoke(this, files);
        }
    }

    public void BeginEdit(bool selectAll = false)
    {
        if (_isEditing)
            return;

        _isEditing = true;
        _editInitialText = Node.Text;
        _suppressCommitOnBlur = false;

        _displayText.Visibility = Visibility.Collapsed;
        _truncatedBadge.Visibility = Visibility.Collapsed;
        _rootGrip.Visibility = Visibility.Collapsed;
        _editor.Visibility = Visibility.Visible;
        _editor.Text = Node.Text;

        ApplyVisualStyle();
        EditStarted?.Invoke(this, EventArgs.Empty);

        Dispatcher.BeginInvoke(() =>
        {
            _editor.Focus();
            Keyboard.Focus(_editor);
            if (selectAll)
                _editor.SelectAll();
            else
                _editor.CaretIndex = _editor.Text.Length;
        });
    }

    public void CommitEdit()
    {
        if (!_isEditing)
            return;

        string oldText = _editInitialText;
        string newText = _editor.Text;

        ExitEditVisuals();
        EditCommitted?.Invoke(this, (oldText, newText));
    }

    public void CancelEdit()
    {
        if (!_isEditing)
            return;

        _suppressCommitOnBlur = true;
        _editor.Text = _editInitialText;
        ExitEditVisuals();
        EditCancelled?.Invoke(this, EventArgs.Empty);
    }

    private void ExitEditVisuals()
    {
        _isEditing = false;
        _editor.Visibility = Visibility.Collapsed;
        _displayText.Visibility = Visibility.Visible;
        ApplyVisualStyle();
    }

    private void OnEditorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isEditing)
        {
            LiveTextChanged?.Invoke(this, _editor.Text);
        }
    }

    private void OnEditorLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_isEditing)
            return;

        if (_suppressCommitOnBlur)
        {
            _suppressCommitOnBlur = false;
            return;
        }

        CommitEdit();
    }

    private void OnEditorPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CommitEdit();
            return;
        }

        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            CommitEdit();
        }
    }

    private void OnCardMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isEditing)
            return;

        e.Handled = true;
        Selected?.Invoke(this, EventArgs.Empty);

        _pointerPressed = true;
        _activeDragMode = CardDragMode.None;
        _pressScreenPoint = PointToScreen(e.GetPosition(this));
        CaptureMouse();
    }

    private void OnCardMouseMove(object sender, MouseEventArgs e)
    {
        if (!_pointerPressed)
            return;

        var currentScreen = PointToScreen(e.GetPosition(this));
        double dist = (currentScreen - _pressScreenPoint).Length;

        if (_activeDragMode == CardDragMode.None && dist >= 6.0)
        {
            if (Node.IsRoot)
            {
                _activeDragMode = CardDragMode.MoveTimelineRoot;
                RootDragStarted?.Invoke(this, _pressScreenPoint);
            }
            else
            {
                _activeDragMode = CardDragMode.ReorderBranch;
                Opacity = 0.65;
                BranchReorderStarted?.Invoke(this, _pressScreenPoint);
            }
        }

        if (_activeDragMode == CardDragMode.MoveTimelineRoot)
        {
            RootDragDelta?.Invoke(this, currentScreen);
        }
        else if (_activeDragMode == CardDragMode.ReorderBranch)
        {
            BranchReorderDelta?.Invoke(this, currentScreen);
        }
    }

    private void OnCardMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pointerPressed)
            return;

        e.Handled = true;
        _pointerPressed = false;
        if (IsMouseCaptured)
            ReleaseMouseCapture();

        var finishedMode = _activeDragMode;
        _activeDragMode = CardDragMode.None;

        if (finishedMode == CardDragMode.MoveTimelineRoot)
        {
            var endScreen = PointToScreen(e.GetPosition(this));
            RootDragEnded?.Invoke(this, endScreen);
        }
        else if (finishedMode == CardDragMode.ReorderBranch)
        {
            Opacity = 1.0;
            var endScreen = PointToScreen(e.GetPosition(this));
            BranchReorderEnded?.Invoke(this, endScreen);
        }
        else
        {
            BeginEdit();
        }
    }

    private void ApplyVisualStyle()
    {
        if (Node.NodeType == NodeType.Conclusion)
        {
            BorderBrush = ConclusionBorderBrush;
            _leftAccent.Background = ConclusionBorderBrush;
            Background = (_isEditing || _isSelected) ? ConclusionSelectedBgBrush : ConclusionBgBrush;
            BorderThickness = _isEditing
                ? new Thickness(2.4)
                : (_isSelected ? new Thickness(2.2) : new Thickness(1.8));
            return;
        }

        bool isMain = Node.Kind == NodeKind.Main;
        _collapsedBadge.Background = isMain ? MainBorderBrush : BranchBorderBrush;

        var lineHead = Node.GetLineHead();
        var lineStatus = (_showCompletionStatus && lineHead.Behavior.CanSwitchStatus)
            ? lineHead.Status
            : LineStatus.InProgress;
        bool useCompletedBranchColors = !isMain && lineStatus == LineStatus.Completed;
        bool lineOnHold = lineStatus == LineStatus.OnHold;

        var accent = useCompletedBranchColors
            ? DoneBorderBrush
            : (lineOnHold ? OnHoldBorderBrush : (isMain ? MainBorderBrush : BranchBorderBrush));
        BorderBrush = accent;
        _leftAccent.Background = accent;

        if (_isEditing)
        {
            Background = isMain ? MainSelectedBgBrush : BranchSelectedBgBrush;
            BorderThickness = new Thickness(2.2);
        }
        else if (_isSelected)
        {
            Background = useCompletedBranchColors
                ? DoneCardBgBrush
                : (lineOnHold ? OnHoldCardBgBrush : (isMain ? MainSelectedBgBrush : BranchSelectedBgBrush));
            BorderThickness = new Thickness(2.0);
        }
        else
        {
            Background = useCompletedBranchColors
                ? DoneCardBgBrush
                : (lineOnHold ? OnHoldCardBgBrush : (isMain ? MainBgBrush : BranchBgBrush));
            BorderThickness = new Thickness(DefaultBorderThickness);
        }
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
