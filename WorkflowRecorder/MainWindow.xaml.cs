using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WorkflowRecorder.Commands;
using WorkflowRecorder.Models;
using WorkflowRecorder.Services;

namespace WorkflowRecorder;

public partial class MainWindow : Window
{
    private static readonly int[] ZoomPresets = [50, 75, 100, 125, 150, 175, 200];

    private sealed record ClosedTabEntry(string? FilePath, string? SerializedSnapshot, string Title);

    private readonly List<DocumentSession> _sessions = [];
    private readonly Stack<ClosedTabEntry> _closedTabs = new();
    private DocumentSession? _activeSession;
    private DocumentSession? _renamingSession;
    private int _untitledCounter = 1;

    private readonly DispatcherTimer _statusToastTimer;
    private string? _statusToastMessage;
    private double _savedRadialExpansionSeconds;

    public MainWindow()
    {
        InitializeComponent();
        InitializeRadialDurationSlider();

        _statusToastTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(3.2)
        };
        _statusToastTimer.Tick += (_, _) =>
        {
            _statusToastTimer.Stop();
            _statusToastMessage = null;
            UpdateToolbarAndStatus();
        };

        Viewport.ViewportStateChanged += (_, change) =>
        {
            if (change is PropertyChangedEventArgs { PropertyName: nameof(Viewport.CurrentZoom) })
                UpdateZoomPercent();
            else
                UpdateToolbarAndStatus();
        };
        Viewport.StatusMessageRequested += (_, message) => ShowStatusToast(message);
        CreateNewDocumentSession(isInitialPlaceholder: true);
    }

    private void ShowStatusToast(string message)
    {
        _statusToastMessage = message;
        _statusToastTimer.Stop();
        _statusToastTimer.Start();
        UpdateToolbarAndStatus();
    }

    private void CreateNewDocumentSession(bool isInitialPlaceholder = false)
    {
        var doc = new WorkflowDocument
        {
            Title = $"任务图{_untitledCounter++}",
            ViewportPanX = 80,
            ViewportPanY = 120,
            ViewportZoom = 1.0,
            Timelines =
            [
                new TimelineGraph
                {
                    OriginX = 60,
                    OriginY = 140,
                    Root = new WorkflowNode
                    {
                        Kind = NodeKind.Main,
                        Text = "任务主线起点"
                    }
                }
            ]
        };

        var session = new DocumentSession(doc)
        {
            IsInitialEmptyPlaceholder = isInitialPlaceholder
        };
        AttachSession(session);
        SwitchToSession(session);
    }

    private void AttachSession(DocumentSession session)
    {
        session.PropertyChanged += OnSessionPropertyChanged;
        _sessions.Add(session);
        RebuildDocumentTabs();
    }

    private void RemoveUntouchedInitialPlaceholders(DocumentSession? exceptSession = null)
    {
        var toRemove = _sessions
            .Where(s => !ReferenceEquals(s, exceptSession) && s.IsUntouchedPlaceholder)
            .ToList();

        foreach (var placeholder in toRemove)
        {
            placeholder.PropertyChanged -= OnSessionPropertyChanged;
            _sessions.Remove(placeholder);
            if (ReferenceEquals(_activeSession, placeholder))
                _activeSession = null;
        }
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DocumentSession.DisplayTitle) or nameof(DocumentSession.IsDirty) or nameof(DocumentSession.FilePath))
        {
            if (_renamingSession is null)
                RebuildDocumentTabs();
            UpdateWindowTitle();
            if (ReferenceEquals(sender, _activeSession))
                UpdateToolbarAndStatus();
        }
        else if (e.PropertyName == nameof(DocumentSession.SelectedNodeId) && ReferenceEquals(sender, _activeSession))
        {
            UpdateToolbarAndStatus();
        }
    }

    private void SwitchToSession(DocumentSession session)
    {
        if (ReferenceEquals(_activeSession, session))
            return;

        _renamingSession = null;
        Viewport.CommitActiveEdit();
        _activeSession = session;
        Viewport.BindSession(session);
        RebuildDocumentTabs();
        UpdateWindowTitle();
        UpdateToolbarAndStatus();
    }

    private void RebuildDocumentTabs()
    {
        DocumentTabsPanel.Children.Clear();

        foreach (var session in _sessions)
        {
            bool isActive = ReferenceEquals(session, _activeSession);
            bool isRenaming = ReferenceEquals(session, _renamingSession);

            var tabBorder = new Border
            {
                Margin = new Thickness(0, 0, 4, 0),
                Padding = new Thickness(12, 0, 6, 0),
                Height = 31,
                CornerRadius = new CornerRadius(7, 7, 0, 0),
                Background = isActive
                    ? Brushes.White
                    : new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                BorderBrush = isActive
                    ? new SolidColorBrush(Color.FromRgb(203, 213, 225))
                    : Brushes.Transparent,
                BorderThickness = new Thickness(1, 1, 1, 0),
                Cursor = Cursors.Hand,
                ToolTip = isActive
                    ? $"{(session.FilePath ?? "尚未保存")}（单击标题重命名）"
                    : (session.FilePath ?? "尚未保存到磁盘")
            };

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (isRenaming)
            {
                var renameBox = new TextBox
                {
                    Text = session.Document.Title,
                    FontFamily = new FontFamily("Microsoft YaHei UI"),
                    FontSize = 12,
                    MinWidth = 90,
                    MaxWidth = 220,
                    Padding = new Thickness(3, 1, 3, 1),
                    VerticalAlignment = VerticalAlignment.Center,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(37, 99, 235)),
                    BorderThickness = new Thickness(1.2)
                };

                bool finished = false;
                void CommitRename(bool apply)
                {
                    if (finished)
                        return;
                    finished = true;

                    string newTitle = renameBox.Text.Trim();
                    string oldTitle = session.Document.Title;
                    _renamingSession = null;

                    if (apply && !string.IsNullOrWhiteSpace(newTitle) && newTitle != oldTitle)
                    {
                        if (newTitle.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        {
                            MessageBox.Show(this, "文件名不能包含非法字符（如 \\ / : * ? \" < > |）。",
                                "名称无效", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                        else
                        {
                            try
                            {
                                session.UndoRedo.Execute(new RenameDocumentCommand(session, oldTitle, newTitle));
                                ShowStatusToast(!string.IsNullOrWhiteSpace(session.FilePath)
                                    ? $"已重命名为「{newTitle}」并同步磁盘文件名"
                                    : $"已重命名为「{newTitle}」");
                            }
                            catch (Exception ex)
                            {
                                MessageBox.Show(this, $"重命名失败：{ex.Message}",
                                    "重命名失败", MessageBoxButton.OK, MessageBoxImage.Error);
                            }
                        }
                    }

                    RebuildDocumentTabs();
                    UpdateWindowTitle();
                    UpdateToolbarAndStatus();
                }

                renameBox.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter)
                    {
                        e.Handled = true;
                        CommitRename(apply: true);
                    }
                    else if (e.Key == Key.Escape)
                    {
                        e.Handled = true;
                        CommitRename(apply: false);
                    }
                };
                renameBox.LostKeyboardFocus += (_, _) => CommitRename(apply: true);

                row.Children.Add(renameBox);
                Dispatcher.BeginInvoke(() =>
                {
                    renameBox.Focus();
                    renameBox.SelectAll();
                });
            }
            else
            {
                var titleText = new TextBlock
                {
                    Text = session.DisplayTitle,
                    FontFamily = new FontFamily("Microsoft YaHei UI"),
                    FontSize = 12,
                    FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = isActive
                        ? new SolidColorBrush(Color.FromRgb(15, 23, 42))
                        : new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 220,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Cursor = isActive ? Cursors.IBeam : Cursors.Hand
                };
                titleText.MouseLeftButtonDown += (_, e) =>
                {
                    if (isActive)
                    {
                        e.Handled = true;
                        Viewport.CommitActiveEdit();
                        _renamingSession = session;
                        RebuildDocumentTabs();
                    }
                };
                row.Children.Add(titleText);
            }

            var closeBtn = new Button
            {
                Content = "×",
                Width = 20,
                Height = 20,
                Margin = new Thickness(8, 0, 0, 0),
                Padding = new Thickness(0),
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = "关闭该文档 (Ctrl+W)"
            };
            closeBtn.Click += (s, e) =>
            {
                e.Handled = true;
                CloseDocumentSession(session);
            };
            row.Children.Add(closeBtn);

            tabBorder.Child = row;
            tabBorder.MouseLeftButtonDown += (_, _) =>
            {
                if (!isActive)
                    SwitchToSession(session);
            };

            DocumentTabsPanel.Children.Add(tabBorder);
        }
    }

    private bool CloseDocumentSession(DocumentSession session)
    {
        if (ReferenceEquals(session, _activeSession))
            Viewport.CommitActiveEdit();

        if (!ConfirmSaveIfDirty(session))
            return false;

        if (!session.IsUntouchedPlaceholder)
        {
            if (!string.IsNullOrWhiteSpace(session.FilePath) && File.Exists(session.FilePath))
            {
                _closedTabs.Push(new ClosedTabEntry(session.FilePath, null, session.Document.Title));
                RecentFilesStore.Record(session.FilePath);
            }
            else
            {
                _closedTabs.Push(new ClosedTabEntry(null, JsonDocumentStore.Serialize(session.Document), session.Document.Title));
            }
        }

        int index = _sessions.IndexOf(session);
        session.PropertyChanged -= OnSessionPropertyChanged;
        _sessions.Remove(session);

        if (_sessions.Count == 0)
        {
            _activeSession = null;
            CreateNewDocumentSession(isInitialPlaceholder: true);
            return true;
        }

        if (ReferenceEquals(session, _activeSession))
        {
            int nextIndex = Math.Clamp(index - 1, 0, _sessions.Count - 1);
            _activeSession = null;
            SwitchToSession(_sessions[nextIndex]);
        }
        else
        {
            RebuildDocumentTabs();
            UpdateToolbarAndStatus();
        }

        return true;
    }

    private bool ConfirmSaveIfDirty(DocumentSession session)
    {
        if (!session.IsDirty)
            return true;

        var result = MessageBox.Show(
            this,
            $"文档「{session.Document.Title}」有未保存的更改，是否先保存？",
            "未保存更改",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Cancel)
            return false;

        if (result == MessageBoxResult.Yes)
            return SaveSession(session, forceSaveAs: false);

        return true;
    }

    private bool SaveSession(DocumentSession session, bool forceSaveAs)
    {
        if (ReferenceEquals(session, _activeSession))
            Viewport.CommitActiveEdit();

        string? targetPath = forceSaveAs ? null : session.FilePath;
        bool pickedFromDialog = false;

        if (string.IsNullOrWhiteSpace(targetPath))
        {
            var dlg = new SaveFileDialog
            {
                Title = "保存任务图文档",
                Filter = JsonDocumentStore.FileDialogFilter,
                DefaultExt = JsonDocumentStore.FileExtension,
                FileName = $"{session.Document.Title}{JsonDocumentStore.FileExtension}"
            };

            if (dlg.ShowDialog(this) != true)
                return false;

            targetPath = dlg.FileName;
            pickedFromDialog = true;
        }

        try
        {
            if (pickedFromDialog)
            {
                session.Document.Title = DocumentSession.ExtractCleanTitle(targetPath);
            }
            else
            {
                // 确保磁盘文件名与当前文档 Title 一致（防止历史状态未同步）
                var expectedTitle = session.Document.Title;
                var currentName = DocumentSession.ExtractCleanTitle(targetPath);
                if (!string.Equals(expectedTitle, currentName, StringComparison.Ordinal) &&
                    expectedTitle.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                {
                    var dir = Path.GetDirectoryName(targetPath);
                    var ext = Path.GetExtension(targetPath);
                    if (string.IsNullOrWhiteSpace(ext))
                        ext = JsonDocumentStore.FileExtension;
                    var renamedPath = string.IsNullOrWhiteSpace(dir)
                        ? $"{expectedTitle}{ext}"
                        : Path.Combine(dir, $"{expectedTitle}{ext}");

                    if (File.Exists(targetPath) && !File.Exists(renamedPath))
                    {
                        File.Move(targetPath, renamedPath);
                        RecentFilesStore.ReplacePath(targetPath, renamedPath);
                        targetPath = renamedPath;
                    }
                }
            }

            JsonDocumentStore.SaveToFile(session.Document, targetPath);
            session.NotifySaved(targetPath);
            RecentFilesStore.Record(targetPath);
            UpdateToolbarAndStatus();
            UpdateWindowTitle();
            ShowStatusToast($"已保存：{Path.GetFileName(targetPath)}");
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"保存失败：{ex.Message}", "保存错误", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void OpenDocumentFromDisk()
    {
        var dlg = new OpenFileDialog
        {
            Title = "打开任务图文档",
            Filter = JsonDocumentStore.FileDialogFilter,
            Multiselect = true
        };

        if (dlg.ShowDialog(this) != true)
            return;

        foreach (var filePath in dlg.FileNames)
        {
            OpenFileByPath(filePath);
        }
    }

    private bool OpenFileByPath(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        var existing = _sessions.FirstOrDefault(s =>
            string.Equals(s.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            RemoveUntouchedInitialPlaceholders(exceptSession: existing);
            SwitchToSession(existing);
            return true;
        }

        if (!File.Exists(filePath))
        {
            ShowStatusToast($"文件不存在：{filePath}");
            return false;
        }

        try
        {
            var doc = JsonDocumentStore.LoadFromFile(filePath);
            var session = new DocumentSession(doc, filePath);
            AttachSession(session);
            RemoveUntouchedInitialPlaceholders(exceptSession: session);
            SwitchToSession(session);
            RecentFilesStore.Record(filePath);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"无法打开文档「{Path.GetFileName(filePath)}」：\n{ex.Message}",
                "打开失败", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void ReopenClosedOrRecentDocument()
    {
        while (_closedTabs.Count > 0)
        {
            var entry = _closedTabs.Pop();
            if (!string.IsNullOrWhiteSpace(entry.FilePath))
            {
                if (File.Exists(entry.FilePath))
                {
                    if (OpenFileByPath(entry.FilePath))
                    {
                        ShowStatusToast($"已恢复文档：{entry.Title}");
                        return;
                    }
                }
                continue;
            }

            if (!string.IsNullOrWhiteSpace(entry.SerializedSnapshot))
            {
                try
                {
                    var doc = JsonDocumentStore.Deserialize(entry.SerializedSnapshot);
                    var session = new DocumentSession(doc);
                    AttachSession(session);
                    RemoveUntouchedInitialPlaceholders(exceptSession: session);
                    SwitchToSession(session);
                    ShowStatusToast($"已恢复未保存文档：{doc.Title}");
                    return;
                }
                catch
                {
                }
            }
        }

        // 若本轮无已关闭标签页，回退打开最近历史记录里尚未打开的文档
        var recent = RecentFilesStore.Load();
        foreach (var path in recent)
        {
            if (!File.Exists(path))
                continue;

            bool alreadyOpen = _sessions.Any(s =>
                string.Equals(s.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (!alreadyOpen && OpenFileByPath(path))
            {
                ShowStatusToast($"已打开最近文档：{Path.GetFileName(path)}");
                return;
            }
        }

        // 若历史文档都已打开，切到最近那一条
        foreach (var path in recent)
        {
            var open = _sessions.FirstOrDefault(s =>
                string.Equals(s.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (open is not null)
            {
                SwitchToSession(open);
                ShowStatusToast($"已切换到最近文档：{open.Document.Title}");
                return;
            }
        }

        ShowStatusToast("没有可重新打开的关闭文档或最近记录");
    }

    private void UpdateWindowTitle()
    {
        string text = _activeSession is null
            ? "工作流程记录器"
            : $"{_activeSession.DisplayTitle} - 工作流程记录器";
        Title = text;
        TitleBarCenterText.Text = text;
    }

    private void UpdateToolbarAndStatus()
    {
        var session = _activeSession;
        var selected = session?.SelectedNode;

        MenuSaveDoc.IsEnabled = session is not null;
        MenuSaveAsDoc.IsEnabled = session is not null;
        MenuCloseDoc.IsEnabled = session is not null;

        BtnAddMain.IsEnabled = selected is not null;
        if (selected is null)
        {
            BtnAddMain.Content = "→ + 后续";
            BtnAddMain.ToolTip = "请先选中一个节点";
            BtnAddBranch.Content = "↳ + 子任务";
        }
        else
        {
            BtnAddMain.Content = selected.MainNext is null ? "→ + 后续" : "→ + 插入后续";
            BtnAddMain.ToolTip = selected.MainNext is null
                ? "在选中节点右侧水平追加后续节点"
                : "在选中节点与下一后续节点之间插入新节点";
            BtnAddBranch.Content = "↳ + 子任务";
        }

        BtnAddBranch.IsEnabled = selected is not null;
        BtnInsertFile.IsEnabled = selected is not null;
        MenuInsertFile.IsEnabled = selected is not null;

        MenuConvertNode.IsEnabled = selected is not null;
        MenuConvertToNormal.IsEnabled = selected is not null && selected.NodeType != NodeType.Normal;
        MenuConvertToConclusion.IsEnabled = selected is not null && selected.NodeType != NodeType.Conclusion;
        BtnToggleNodeType.IsEnabled = selected is not null;
        if (selected is not null && selected.NodeType == NodeType.Conclusion)
        {
            BtnToggleNodeType.Content = "↺ 转为普通节点";
            BtnToggleNodeType.ToolTip = "将当前结论节点转回普通节点";
        }
        else
        {
            BtnToggleNodeType.Content = "★ 转为结论节点";
            BtnToggleNodeType.ToolTip = "将当前节点转为结论节点（不可折叠，折叠树时强制按拓扑透出）";
        }

        bool canCollapse = selected is not null && selected.CanCollapse;
        BtnToggleCollapse.IsEnabled = canCollapse;
        MenuToggleCollapse.IsEnabled = canCollapse;
        string collapseText = selected is not null && selected.IsCollapsed ? "展开节点" : "折叠节点";
        BtnToggleCollapse.Content = collapseText;
        MenuToggleCollapse.Header = collapseText;

        BtnDeleteNode.IsEnabled = selected is not null;
        MenuDeleteNode.IsEnabled = selected is not null;

        if (selected is not null && !selected.CanSwitchStatus)
        {
            BtnToggleCompletion.IsEnabled = false;
            MenuToggleCompletion.IsEnabled = false;
            BtnToggleCompletion.Content = "✓ 不可切换状态";
            MenuToggleCompletion.Header = "切换完成状态（不可用）";
            BtnToggleCompletion.ToolTip = $"{selected.Behavior.DisplayName}不可切换状态";
        }
        else if (selected is not null)
        {
            var lineHead = selected.GetLineHead();
            var (nextStatus, skippedCompleted) = lineHead.GetNextCycledStatus();
            int onHoldChildren = lineHead.CountOnHoldDescendantLines();
            BtnToggleCompletion.IsEnabled = true;
            MenuToggleCompletion.IsEnabled = true;

            string statusActionText = nextStatus switch
            {
                LineStatus.Completed => "✓ 切换状态 → 已完成",
                LineStatus.OnHold => "⏸ 切换状态 → 已搁置",
                _ => "● 切换状态 → 进行中"
            };
            BtnToggleCompletion.Content = statusActionText;
            MenuToggleCompletion.Header = statusActionText;
            BtnToggleCompletion.ToolTip = skippedCompleted
                ? $"当前存在未完成/搁置子任务（搁置 {onHoldChildren} 项），将跳过「已完成」直接切换为「已搁置」"
                : "循环切换本线状态（进行中 → 已完成 → 已搁置）";
        }
        else
        {
            BtnToggleCompletion.IsEnabled = false;
            MenuToggleCompletion.IsEnabled = false;
            BtnToggleCompletion.Content = "✓ 切换完成状态";
            MenuToggleCompletion.Header = "切换完成状态";
            BtnToggleCompletion.ToolTip = "请先选中一个节点";
        }

        MenuShowCompletion.IsEnabled = session is not null;
        MenuShowCompletion.IsChecked = session is not null && session.Document.ShowCompletionStatus;

        MenuUndo.IsEnabled = session?.UndoRedo.CanUndo == true;
        MenuUndo.Header = session?.UndoRedo.NextUndoDescription is string undoDesc
            ? $"撤销：{undoDesc}"
            : "撤销";

        MenuRedo.IsEnabled = session?.UndoRedo.CanRedo == true;
        MenuRedo.Header = session?.UndoRedo.NextRedoDescription is string redoDesc
            ? $"重做：{redoDesc}"
            : "重做";

        MenuArrange.IsEnabled = session is not null && session.Document.Timelines.Count > 1;
        MenuFitView.IsEnabled = session is not null;

        if (session is not null)
        {
            if (!string.IsNullOrEmpty(_statusToastMessage))
            {
                StatusPathText.Text = _statusToastMessage;
                StatusPathText.Foreground = new SolidColorBrush(Color.FromRgb(180, 83, 9));
            }
            else
            {
                string kindInfo = selected is null
                    ? "未选中节点"
                    : $"已选：{selected.Behavior.DisplayName}（{(selected.Kind == NodeKind.Main
                        ? "顶层主线"
                        : (selected.IsLineContinuation ? "后续节点" : "子任务起点"))}）";

                StatusPathText.Text = string.IsNullOrWhiteSpace(session.FilePath)
                    ? $"未保存文档 | {kindInfo}"
                    : $"{session.FilePath} | {kindInfo}";
                StatusPathText.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
            }

            StatusCountsText.Text = $"时间线：{session.Document.Timelines.Count}   节点：{session.Document.TotalNodeCount}";
        }
        else
        {
            StatusPathText.Text = string.Empty;
            StatusCountsText.Text = string.Empty;
        }
        UpdateZoomPercent();
    }

    private void UpdateZoomPercent() => BtnZoomPercent.Content = $"{Math.Round(Viewport.CurrentZoom * 100)}% ▾";

    private void OnRecentMenuOpened(object sender, RoutedEventArgs e)
    {
        MenuRecentDocs.Items.Clear();
        var recent = RecentFilesStore.Load();
        if (recent.Count == 0)
        {
            MenuRecentDocs.Items.Add(new MenuItem { Header = "（暂无最近打开记录）", IsEnabled = false });
            return;
        }

        foreach (var path in recent)
        {
            string currentPath = path;
            var item = new MenuItem
            {
                Header = $"{Path.GetFileName(currentPath)}   ({Path.GetDirectoryName(currentPath)})",
                ToolTip = currentPath
            };
            item.Click += (_, _) => OpenFileByPath(currentPath);
            MenuRecentDocs.Items.Add(item);
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootWindowBorder.Margin = new Thickness(7);
            RootWindowBorder.BorderThickness = new Thickness(0);
            BtnMaximizeRestore.Content = "\uE923";
            BtnMaximizeRestore.ToolTip = "还原";
        }
        else
        {
            RootWindowBorder.Margin = new Thickness(0);
            RootWindowBorder.BorderThickness = new Thickness(1);
            BtnMaximizeRestore.Content = "\uE922";
            BtnMaximizeRestore.ToolTip = "最大化";
        }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnExitClick(object sender, RoutedEventArgs e) => Close();

    private void OnNewDocumentClick(object sender, RoutedEventArgs e) => CreateNewDocumentSession(isInitialPlaceholder: false);

    private void OnOpenDocumentClick(object sender, RoutedEventArgs e) => OpenDocumentFromDisk();

    private void OnReopenClosedDocumentClick(object sender, RoutedEventArgs e) => ReopenClosedOrRecentDocument();

    private void OnCloseCurrentDocumentClick(object sender, RoutedEventArgs e)
    {
        if (_activeSession is not null)
            CloseDocumentSession(_activeSession);
    }

    private void OnSaveDocumentClick(object sender, RoutedEventArgs e)
    {
        if (_activeSession is not null)
            SaveSession(_activeSession, forceSaveAs: false);
    }

    private void OnSaveAsDocumentClick(object sender, RoutedEventArgs e)
    {
        if (_activeSession is not null)
            SaveSession(_activeSession, forceSaveAs: true);
    }

    private void OnPlaceNodeClick(object sender, RoutedEventArgs e)
    {
        if (_activeSession is null)
            return;

        if (_activeSession.SelectedNode is null)
        {
            Viewport.AddTimelineAtViewportCenter();
            return;
        }

        Viewport.AddMainToSelected();
    }

    private void OnNewTimelineClick(object sender, RoutedEventArgs e) => Viewport.AddTimelineAtViewportCenter();

    private void OnAddMainClick(object sender, RoutedEventArgs e) => Viewport.AddMainToSelected();

    private void OnAddBranchClick(object sender, RoutedEventArgs e) => Viewport.AddBranchToSelected();

    private void OnInsertFileClick(object sender, RoutedEventArgs e) => Viewport.InsertFilesToSelected();

    private void OnToggleNodeTypeClick(object sender, RoutedEventArgs e)
    {
        var selected = _activeSession?.SelectedNode;
        if (selected is null)
            return;
        var nextType = selected.NodeType == NodeType.Conclusion ? NodeType.Normal : NodeType.Conclusion;
        Viewport.ConvertSelectedNodeType(nextType);
    }

    private void OnConvertToNormalClick(object sender, RoutedEventArgs e) => Viewport.ConvertSelectedNodeType(NodeType.Normal);

    private void OnConvertToConclusionClick(object sender, RoutedEventArgs e) => Viewport.ConvertSelectedNodeType(NodeType.Conclusion);

    private void OnToggleCollapseClick(object sender, RoutedEventArgs e) => Viewport.ToggleCollapseSelected();

    private void OnToggleCompletionClick(object sender, RoutedEventArgs e) => Viewport.ToggleCompletionSelected();

    private void OnToggleShowCompletionClick(object sender, RoutedEventArgs e)
    {
        Viewport.ToggleShowCompletionStatus();
        UpdateToolbarAndStatus();
    }

    private void OnZoomPresetMenuItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string tag && int.TryParse(tag, out int pct))
            Viewport.SetZoom(pct / 100.0);
    }

    private void InitializeRadialDurationSlider()
    {
        _savedRadialExpansionSeconds = DeveloperSettings.Load().RadialExpansionSeconds;
        RadialDurationSlider.Minimum = DeveloperSettings.MinExpansionSeconds;
        RadialDurationSlider.Maximum = DeveloperSettings.MaxExpansionSeconds;
        RadialDurationSlider.TickFrequency = DeveloperSettings.ExpansionStepSeconds;
        RadialDurationSlider.SmallChange = DeveloperSettings.ExpansionStepSeconds;
        RadialDurationSlider.Value = _savedRadialExpansionSeconds;
        ApplyRadialDuration(_savedRadialExpansionSeconds);
        RadialDurationSlider.ValueChanged += (_, e) => ApplyRadialDuration(Math.Round(e.NewValue, 3));
        RadialDurationSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => SaveRadialDuration()));
        DeveloperMenu.SubmenuClosed += (_, _) => SaveRadialDuration();
    }

    private void ApplyRadialDuration(double seconds)
    {
        Viewport.RadialMenuExpansionDuration = TimeSpan.FromMilliseconds((int)Math.Round(seconds * 1000));
        RadialDurationValue.Text = $"{seconds:0.###} 秒";
        System.Windows.Automation.AutomationProperties.SetItemStatus(RadialDurationSlider, RadialDurationValue.Text);
    }

    private void SaveRadialDuration()
    {
        double seconds = Viewport.RadialMenuExpansionDuration.TotalSeconds;
        if (seconds == _savedRadialExpansionSeconds)
            return;
        if (new DeveloperSettings { RadialExpansionSeconds = seconds }.TrySave())
            _savedRadialExpansionSeconds = seconds;
        else
            ShowStatusToast("展开时长已应用，本次设置未能保存到本机");
    }

    private void OnZoomPercentClick(object sender, RoutedEventArgs e)
    {
        if (_activeSession is null)
            return;

        int currentPercent = (int)Math.Round(Viewport.CurrentZoom * 100);
        var menu = new ContextMenu
        {
            PlacementTarget = BtnZoomPercent,
            Placement = PlacementMode.Top
        };

        foreach (int preset in ZoomPresets)
        {
            int pct = preset;
            var item = new MenuItem
            {
                Header = $"{pct}%",
                IsCheckable = true,
                IsChecked = Math.Abs(currentPercent - pct) <= 1
            };
            item.Click += (_, _) => Viewport.SetZoom(pct / 100.0);
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        var fitItem = new MenuItem { Header = "适应视图 (Ctrl+0)" };
        fitItem.Click += (_, _) => Viewport.FitToView();
        menu.Items.Add(fitItem);

        menu.IsOpen = true;
    }

    private void OnDeleteNodeClick(object sender, RoutedEventArgs e) => Viewport.DeleteSelected();

    private void OnUndoClick(object sender, RoutedEventArgs e)
    {
        Viewport.CommitActiveEdit();
        _activeSession?.UndoRedo.Undo();
    }

    private void OnRedoClick(object sender, RoutedEventArgs e)
    {
        Viewport.CommitActiveEdit();
        _activeSession?.UndoRedo.Redo();
    }

    private void OnArrangeClick(object sender, RoutedEventArgs e) => Viewport.AutoArrangeTimelines();

    private void OnFitViewClick(object sender, RoutedEventArgs e) => Viewport.FitToView();

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool isTextBoxFocused = Keyboard.FocusedElement is TextBox;
        var modifiers = Keyboard.Modifiers;

        if (modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.N:
                    e.Handled = true;
                    CreateNewDocumentSession(isInitialPlaceholder: false);
                    return;
                case Key.O:
                    e.Handled = true;
                    OpenDocumentFromDisk();
                    return;
                case Key.S:
                    e.Handled = true;
                    if (_activeSession is not null)
                        SaveSession(_activeSession, forceSaveAs: false);
                    return;
                case Key.W:
                    e.Handled = true;
                    if (_activeSession is not null)
                        CloseDocumentSession(_activeSession);
                    return;
                case Key.D0 or Key.NumPad0:
                    e.Handled = true;
                    Viewport.FitToView();
                    return;
                case Key.Z when !isTextBoxFocused:
                    e.Handled = true;
                    _activeSession?.UndoRedo.Undo();
                    return;
                case Key.Y when !isTextBoxFocused:
                    e.Handled = true;
                    _activeSession?.UndoRedo.Redo();
                    return;
            }
        }
        else if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (e.Key == Key.S)
            {
                e.Handled = true;
                if (_activeSession is not null)
                    SaveSession(_activeSession, forceSaveAs: true);
                return;
            }

            if (e.Key == Key.T)
            {
                e.Handled = true;
                ReopenClosedOrRecentDocument();
                return;
            }

            if (e.Key == Key.Z && !isTextBoxFocused)
            {
                e.Handled = true;
                _activeSession?.UndoRedo.Redo();
                return;
            }
        }
        else if (modifiers == ModifierKeys.None && e.Key == Key.Delete && !isTextBoxFocused)
        {
            if (_activeSession?.SelectedNode is not null)
            {
                e.Handled = true;
                Viewport.DeleteSelected();
            }
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        SaveRadialDuration();
        Viewport.CommitActiveEdit();

        foreach (var session in _sessions.ToList())
        {
            if (!ConfirmSaveIfDirty(session))
            {
                e.Cancel = true;
                return;
            }
        }
    }
}
