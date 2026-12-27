using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Linq;
using TuckDock.Services;

namespace TuckDock.Views;

/// <summary>固定每个入口的占位和运行指示点，上浮图像与原占位都可点击。</summary>
public class DockPanel : Panel
{
    public double BaseSize { get; set; } = 50;
    public double Spacing { get; set; } = 8;
    public double MaxScale { get; set; } = 1.28;
    private readonly HoverMotion _hover;
    public DockPanel()
    {
        _hover = new HoverMotion(this, false);
        _hover.PointerLeft += () => PointerLeft?.Invoke();
    }
    internal event Action? PointerLeft;
    internal int AfterTools, BeforeRunning;
    internal System.Windows.Media.Brush Divider = System.Windows.Media.Brushes.SlateGray;

    /// <summary>图标槽位占比（0..1），用于在增删图标时平滑展开或收拢占位；必须通知父 DockPanel 重新测量排版。</summary>
    internal static readonly DependencyProperty SlotFactorProperty = DependencyProperty.RegisterAttached(
        "SlotFactor", typeof(double), typeof(DockPanel),
        new FrameworkPropertyMetadata(1.0,
            FrameworkPropertyMetadataOptions.AffectsParentMeasure | FrameworkPropertyMetadataOptions.AffectsParentArrange));

    internal static double GetSlotFactor(DependencyObject element) => (double)element.GetValue(SlotFactorProperty);
    internal static void SetSlotFactor(DependencyObject element, double value) => element.SetValue(SlotFactorProperty, value);

    /// <summary>标记正在执行退场动画的图标：不再参与点击、悬停和布局计数。</summary>
    internal static readonly DependencyProperty IsExitingProperty = DependencyProperty.RegisterAttached(
        "IsExiting", typeof(bool), typeof(DockPanel), new PropertyMetadata(false));

    internal static bool GetIsExiting(DependencyObject element) => (bool)element.GetValue(IsExitingProperty);
    internal static void SetIsExiting(DependencyObject element, bool value) => element.SetValue(IsExitingProperty, value);

    // 分层窗口完全透明的像素会穿透到下层窗口。只给入口和图像加最低非零透明度，
    // 不让图标之间的空白、上方预留的动画空间变成点击目标。
    internal static readonly Brush HitSurface = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

    internal static void PrepareTile(Border tile)
    {
        static Border Clickable(UIElement art)
        {
            art.IsHitTestVisible = false;
            var surface = new Border { Background = HitSurface, Child = art };
            if (art is FrameworkElement element)
            {
                surface.Width = element.Width;
                surface.Height = element.Height;
                surface.Margin = element.Margin;
                surface.HorizontalAlignment = element.HorizontalAlignment;
                surface.VerticalAlignment = element.VerticalAlignment;
                element.Margin = new Thickness(0);
            }
            return surface;
        }

        if (tile.Background == Brushes.Transparent) tile.Background = HitSurface;
        var content = tile.Child;
        tile.Child = null;
        if (content is Grid { Name: "RunningIcon" } grid)
        {
            var icon = grid.Children[0];
            grid.Children.RemoveAt(0);
            grid.Children.Insert(0, Clickable(icon));
        }
        else content = Clickable(content);
        tile.Child = new Decorator { Child = content };
    }

    internal Border? EntryFor(object source)
    {
        for (var child = source as Visual; child != null && child != this; child = VisualTreeHelper.GetParent(child) as Visual)
            if (child is Border tile && tile.Parent == this && !GetIsExiting(tile)) return tile;
        return null;
    }

    protected override void OnRender(System.Windows.Media.DrawingContext dc)
    {
        // D3：透明无底板风格下去掉生硬分隔竖线，保持整排图标视觉统一。
        base.OnRender(dc);
    }

    internal double TopAllowance { get; private set; }
    internal bool HasPointer => _hover.HasPointer;

    internal void TrackPointer(Point point)
    {
        // 上方容差只维持悬停，实际点击由图像跟随层和原占位接收。
        if (HoverProfile.InLane(point.X, point.Y, ActualWidth, ActualHeight, TopAllowance, HasPointer))
            SetPointer(point.X);
        else LeavePointer();
    }

    internal void BindHover(AppSettings prefs)
    {
        double zoom = MaxScale - 1;
        TopAllowance = prefs.Lift + BaseSize * zoom / 2 + 2;
        var active = Children.Cast<Border>().Where(tile => !GetIsExiting(tile)).ToList();
        foreach (Border tile in active)
        {
            ToolTipService.SetPlacement(tile, System.Windows.Controls.Primitives.PlacementMode.Top);
            ToolTipService.SetVerticalOffset(tile, -TopAllowance - 2);
        }
        // 按最宽的文件夹底板计算，每侧有 2 个逻辑像素的边距。
        _hover.Bind(active, prefs, BaseSize + Spacing, zoom, prefs.Lift, BaseSize - 4);
    }

    /// <summary>以面板内的横坐标更新悬停目标。</summary>
    public void SetPointer(double x) => _hover.PointAt(new Point(x, 0));
    internal void LeavePointer() => _hover.Leave();

    /// <summary>开始拖动或打开其他面板时清除悬停效果。</summary>
    public void ClearPointer() => _hover.Reset();

    protected override Size MeasureOverride(Size availableSize)
    {
        var factors = new double[InternalChildren.Count];
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            UIElement child = InternalChildren[i];
            child.Measure(new Size(BaseSize, BaseSize));
            factors[i] = GetSlotFactor(child);
        }
        return new Size(DockTransitionMath.PanelWidth(factors, BaseSize, Spacing), BaseSize);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            UIElement child = InternalChildren[i];
            double factor = Math.Max(0, GetSlotFactor(child));
            double offset = (factor * BaseSize - BaseSize) / 2;
            child.Arrange(new Rect(x + offset, 0, BaseSize, BaseSize));
            x += factor * (BaseSize + Spacing);
        }
        return finalSize;
    }
}
