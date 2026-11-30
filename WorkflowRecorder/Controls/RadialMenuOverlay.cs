using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using WorkflowRecorder.Models;

namespace WorkflowRecorder.Controls;

public enum RadialMenuAction
{
    AddMain,
    AddBranch,
    ConvertNodeType,
    InsertFile,
    ToggleCollapse,
    Delete
}

public readonly record struct RadialMenuInvocation(
    WorkflowNode Node,
    RadialMenuAction Action,
    NodeType? TargetNodeType = null);

public sealed class RadialMenuOverlay : Canvas
{
    private sealed record ButtonSpec(string Label, Color AccentColor, RadialMenuAction? Action = null,
        NodeType? TargetNodeType = null, bool IsCurrent = false, IReadOnlyList<ButtonSpec>? Children = null);

    private sealed record ButtonVisual(ButtonSpec Spec, RadialSector Sector,
        SolidColorBrush Background, SolidColorBrush Border)
    {
        public bool IsHighlighted { get; set; }
    }

    private static readonly Color NeutralBorder = Color.FromRgb(203, 213, 225);
    private static readonly Color Blue = Color.FromRgb(37, 99, 235);
    private static readonly Color Teal = Color.FromRgb(13, 148, 136);
    private static readonly Color Purple = Color.FromRgb(124, 58, 237);
    private static readonly Color Red = Color.FromRgb(185, 28, 28);
    private static readonly FontFamily ButtonFont = new("Microsoft YaHei UI");
    private static readonly DropShadowEffect ButtonShadow = CreateShadow();
    private readonly RadialMenuMotion _motion = new();
    private readonly Canvas _menuLayer = new();
    private readonly Canvas _submenuLayer = new();
    private ClockGroup? _rootExpansion;
    private ClockGroup? _submenuExpansion;
    private WorkflowNode? _targetNode;
    private (Size NodeSize, Rect Content, NodeType Type, bool CanCollapse, bool IsCollapsed, Color Outline) _shownState;
    private ButtonVisual? _activeParent;
    private Path? _submenuBridge;
    private DoubleAnimation? _dismissAnimation;

    public RadialMenuOverlay()
    {
        Visibility = Visibility.Collapsed;
        Children.Add(_menuLayer);
        MouseEnter += (_, _) =>
        {
            CancelDismiss();
            MenuMouseEntered?.Invoke(this, EventArgs.Empty);
        };
        MouseLeave += (_, _) => MenuMouseLeft?.Invoke(this, EventArgs.Empty);
    }

    public WorkflowNode? TargetNode => _targetNode;

    public bool IsMenuVisible => Visibility == Visibility.Visible && _targetNode is not null;

    internal TimeSpan ExpansionDuration
    {
        get => _motion.ExpansionDuration;
        set => _motion.ExpansionDuration = value;
    }

    public event EventHandler? MenuMouseEntered;
    public event EventHandler? MenuMouseLeft;
    public event EventHandler<RadialMenuInvocation>? ActionInvoked;

    internal void UpdatePlacement(Rect nodeScreenRect, Brush? nodeBorder, Rect contentBounds)
    {
        if (_targetNode is { } node && _dismissAnimation is null)
            ShowForNode(node, nodeScreenRect, nodeBorder, contentBounds);
    }

    public void ShowForNode(WorkflowNode node, Rect nodeScreenRect, Brush? nodeBorder = null) =>
        ShowForNode(node, nodeScreenRect, nodeBorder, Rect.Empty);

    internal void ShowForNode(WorkflowNode node, Rect nodeScreenRect, Brush? nodeBorder, Rect contentBounds)
    {
        double halfW = nodeScreenRect.Width / 2.0;
        double halfH = nodeScreenRect.Height / 2.0;
        SetLeft(_menuLayer, nodeScreenRect.X + halfW);
        SetTop(_menuLayer, nodeScreenRect.Y + halfH);
        var outline = nodeBorder is SolidColorBrush brush ? brush.Color :
            node.NodeType == NodeType.Conclusion ? Purple : node.Kind == NodeKind.Main ? Blue : Teal;
        var content = new Rect(nodeScreenRect.Size);
        content.Union(contentBounds);
        content.Offset(-halfW, -halfH);
        var state = (nodeScreenRect.Size, content, node.NodeType, node.CanCollapse, node.IsCollapsed, outline);
        if (ReferenceEquals(_targetNode, node) && _shownState == state)
        {
            CancelDismiss();
            return;
        }

        if (_targetNode is not null)
            ClearMenu();
        _targetNode = node;
        _shownState = state;
        var rootSpecs = BuildRootButtons(node);
        double radius = RadialMenuLayout.RingRadius(nodeScreenRect.Size, content);
        var sectors = RadialMenuLayout.RootSectors(radius, rootSpecs.Count);
        var expansion = _motion.CreateExpansion(rootSpecs.Count + 1);
        _rootExpansion = expansion;
        AddRing(radius, outline, (ClockGroup)expansion.Children[0]);
        AddBridge(new RadialSector(Math.Max(1, Math.Min(halfW, halfH) - 1), sectors[0].OuterRadius + 4,
            sectors[0].StartAngle - 5, sectors[^1].EndAngle + 5), content);
        for (int i = 0; i < rootSpecs.Count; i++)
            AddButton(_menuLayer, node, rootSpecs[i], sectors[i], (ClockGroup)expansion.Children[i + 1]);

        _menuLayer.Children.Add(_submenuLayer);
        Visibility = Visibility.Visible;
        expansion.Controller!.Begin();
    }

    private void AddRing(double radius, Color outline, ClockGroup elementClock)
    {
        double diameter = 2 * radius + NodeCard.DefaultBorderThickness;
        var ring = new Ellipse
        {
            Width = diameter, Height = diameter, IsHitTestVisible = false,
            Stroke = new SolidColorBrush(outline) { Opacity = 0.58 },
            StrokeThickness = NodeCard.DefaultBorderThickness,
            StrokeDashArray = [5, 3], StrokeDashCap = PenLineCap.Round
        };
        SetLeft(ring, -diameter / 2);
        SetTop(ring, -diameter / 2);
        _menuLayer.Children.Add(ring);
        RadialMenuMotion.AttachLanding(ring, new Point(diameter / 2, diameter / 2), 80, elementClock);
    }

    public void Dismiss()
    {
        if (!IsMenuVisible || _dismissAnimation is not null)
            return;

        var fade = RadialMenuMotion.Transition(Opacity, 0, 80);
        _dismissAnimation = fade;
        fade.Completed += (_, _) =>
        {
            if (ReferenceEquals(_dismissAnimation, fade))
                Hide();
        };
        Opacity = 0;
        BeginAnimation(OpacityProperty, fade);
    }

    private void CancelDismiss()
    {
        if (_dismissAnimation is null)
            return;

        _dismissAnimation = null;
        var fade = RadialMenuMotion.Transition(Opacity, 1, 70);
        Opacity = 1;
        BeginAnimation(OpacityProperty, fade);
    }

    public void Hide()
    {
        if (_targetNode is null)
            return;
        _targetNode = null;
        Visibility = Visibility.Collapsed;
        ClearMenu();
    }

    private void ClearMenu()
    {
        _dismissAnimation = null;
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        _rootExpansion?.Controller?.Remove();
        _rootExpansion = null;
        ClearSubmenu();
        _menuLayer.Children.Clear();
    }

    private void AddButton(Canvas layer, WorkflowNode node, ButtonSpec spec, RadialSector sector,
        ClockGroup elementClock)
    {
        var geometry = sector.CreateGeometry(NodeCard.DefaultCornerRadius);
        var bounds = Localize(geometry, NodeCard.DefaultBorderThickness / 2);
        var offset = new Vector(bounds.Left, bounds.Top);
        var background = spec.IsCurrent ? Color.FromRgb(241, 245, 249) : Colors.White;
        var visual = new ButtonVisual(spec, sector, new SolidColorBrush(background), new SolidColorBrush(NeutralBorder));
        var face = new Canvas { Width = bounds.Width, Height = bounds.Height, IsHitTestVisible = false };
        face.Children.Add(new Path
        {
            Data = geometry, Fill = visual.Background, Stroke = visual.Border,
            StrokeThickness = NodeCard.DefaultBorderThickness, Effect = ButtonShadow, CacheMode = new BitmapCache()
        });
        var foreground = spec.IsCurrent ? Color.FromRgb(100, 116, 139)
            : spec.Action == RadialMenuAction.Delete ? Red : Color.FromRgb(30, 41, 59);
        var label = new TextBlock
        {
            Text = spec.IsCurrent ? $"✓ {spec.Label}" : spec.Label,
            FontFamily = ButtonFont,
            FontSize = ReferenceEquals(layer, _submenuLayer) ? 11.2 : 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(foreground)
        };
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var labelCenter = sector.LabelCenter - offset;
        SetLeft(label, labelCenter.X - label.DesiredSize.Width / 2);
        SetTop(label, labelCenter.Y - label.DesiredSize.Height / 2);
        face.Children.Add(label);
        SetLeft(face, bounds.Left);
        SetTop(face, bounds.Top);
        layer.Children.Add(face);

        RadialMenuMotion.AttachLanding(face, sector.Hinge - offset, sector.MidAngle, elementClock);

        // 与扇面共用倒角几何。动画期间使用落位轮廓命中，内孔和切掉的四角无法触发操作。
        var hit = new Path
        {
            Data = geometry, Fill = Brushes.Transparent, Stroke = Brushes.Transparent,
            StrokeThickness = NodeCard.DefaultBorderThickness, Cursor = spec.IsCurrent ? Cursors.Arrow : Cursors.Hand
        };
        SetLeft(hit, bounds.Left);
        SetTop(hit, bounds.Top);
        layer.Children.Add(hit);
        hit.MouseEnter += (_, _) =>
        {
            if (spec.Children is not null)
                OpenSubmenu(node, visual);
            else if (ReferenceEquals(layer, _menuLayer))
                CloseSubmenu();
            SetHighlighted(visual, true);
        };
        hit.MouseLeave += (_, _) =>
        {
            if (!ReferenceEquals(_activeParent, visual))
                SetHighlighted(visual, false);
        };
        hit.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (spec.Children is not null)
                OpenSubmenu(node, visual);
            else if (!spec.IsCurrent && spec.Action is RadialMenuAction action)
            {
                Hide();
                ActionInvoked?.Invoke(this, new RadialMenuInvocation(node, action, spec.TargetNodeType));
            }
        };
    }

    private static void SetHighlighted(ButtonVisual visual, bool highlighted)
    {
        if (visual.Spec.IsCurrent || visual.IsHighlighted == highlighted)
            return;

        visual.IsHighlighted = highlighted;
        var accent = visual.Spec.AccentColor;
        // 8% 强调色混入不透明白底，菜单覆盖其他节点时文字仍然清晰。
        static byte TintChannel(byte channel) => (byte)Math.Round(255 + (channel - 255) * 0.08);
        var tint = Color.FromRgb(TintChannel(accent.R), TintChannel(accent.G), TintChannel(accent.B));
        RadialMenuMotion.Tint(visual.Background, highlighted ? tint : Colors.White);
        RadialMenuMotion.Tint(visual.Border, highlighted ? accent : NeutralBorder);
    }

    private void OpenSubmenu(WorkflowNode node, ButtonVisual parent)
    {
        if (ReferenceEquals(_activeParent, parent) || parent.Spec.Children is not { Count: > 0 } children)
            return;
        CloseSubmenu();
        _activeParent = parent;
        SetHighlighted(parent, true);
        var sectors = RadialMenuLayout.SubmenuSectors(parent.Sector, children.Count);
        _submenuBridge = AddBridge(new RadialSector(parent.Sector.OuterRadius - 1, sectors[0].OuterRadius + 4,
            Math.Min(parent.Sector.StartAngle, sectors[0].StartAngle) - 4,
            Math.Max(parent.Sector.EndAngle, sectors[^1].EndAngle) + 4));
        var expansion = _motion.CreateExpansion(children.Count);
        _submenuExpansion = expansion;
        for (int i = 0; i < children.Count; i++)
            AddButton(_submenuLayer, node, children[i], sectors[i], (ClockGroup)expansion.Children[i]);
        expansion.Controller!.Begin();
    }

    private void CloseSubmenu()
    {
        if (_activeParent is null)
            return;
        SetHighlighted(_activeParent, false);
        ClearSubmenu();
    }

    private void ClearSubmenu()
    {
        _submenuExpansion?.Controller?.Remove();
        _submenuExpansion = null;
        _activeParent = null;
        _submenuLayer.Children.Clear();
        if (_submenuBridge is not null)
        {
            _menuLayer.Children.Remove(_submenuBridge);
            _submenuBridge = null;
        }
    }

    private static Rect Localize(Geometry geometry, double padding)
    {
        var bounds = geometry.Bounds;
        bounds.Inflate(padding, padding);
        geometry.Transform = new TranslateTransform(-bounds.Left, -bounds.Top);
        geometry.Freeze();
        return bounds;
    }

    private Path AddBridge(RadialSector span, Rect? exclude = null)
    {
        Geometry geometry = span.CreateGeometry(0);
        if (exclude is Rect nodeAndBadges)
            geometry = new CombinedGeometry(GeometryCombineMode.Exclude, geometry, new RectangleGeometry(nodeAndBadges));
        var bounds = Localize(geometry, 0);
        var bridge = new Path { Data = geometry, Fill = Brushes.Transparent };
        SetLeft(bridge, bounds.Left);
        SetTop(bridge, bounds.Top);
        SetZIndex(bridge, -1);
        _menuLayer.Children.Add(bridge);
        return bridge;
    }

    private static List<ButtonSpec> BuildRootButtons(WorkflowNode node)
    {
        var conversions = NodeBehaviorRegistry.All.Select(behavior => new ButtonSpec(behavior.DisplayName,
            behavior.Type == NodeType.Conclusion ? Purple : Blue, RadialMenuAction.ConvertNodeType,
            behavior.Type, behavior.Type == node.NodeType)).ToArray();
        var buttons = new List<ButtonSpec>
        {
            new("新增 ▸", Blue, Children: [
                new("+ 后续", Blue, RadialMenuAction.AddMain),
                new("+ 子任务", Teal, RadialMenuAction.AddBranch)
            ]),
            new("转换 ▸", Purple, Children: conversions),
            new("+ 文件", Color.FromRgb(99, 102, 241), RadialMenuAction.InsertFile)
        };
        if (node.CanCollapse)
            buttons.Add(new(node.IsCollapsed ? "展开" : "折叠", Color.FromRgb(71, 85, 105), RadialMenuAction.ToggleCollapse));
        buttons.Add(new("删除", Red, RadialMenuAction.Delete));
        return buttons;
    }

    private static DropShadowEffect CreateShadow()
    {
        var shadow = new DropShadowEffect
        {
            Color = Color.FromRgb(15, 23, 42), BlurRadius = 8, ShadowDepth = 1.5, Opacity = 0.10
        };
        shadow.Freeze();
        return shadow;
    }
}
