using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using TuckDock.Services;

namespace TuckDock.Views;

/// <summary>
/// Dock 自动隐藏且存在未查看新消息时，在主屏最底边中央显示的极细橙红呼吸光条。
/// 设为 WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT，完全鼠标穿透且不抢焦点。
/// </summary>
internal sealed class EdgeAlertWindow : Window
{
    private const int WsExClickThrough = 0x080000A0; // NOACTIVATE (0x08000000) | TOOLWINDOW (0x80) | TRANSPARENT (0x20)
    private readonly Border _bar;
    private readonly ScaleTransform _scale = new(1, 1);
    private bool _pulsing;

    internal EdgeAlertWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        Background = Brushes.Transparent;
        Width = 152;
        Height = 24;

        var fill = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            GradientStops = new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0xE8, 0xFF, 0x92, 0x45), 0.0),
                new GradientStop(Color.FromArgb(0xFF, 0xFF, 0x4B, 0x1F), 0.5),
                new GradientStop(Color.FromArgb(0xE8, 0xFF, 0x92, 0x45), 1.0),
            }
        };
        fill.Freeze();

        var glow = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = Color.FromRgb(0xFF, 0x5A, 0x1F),
            BlurRadius = 12,
            ShadowDepth = 0,
            Opacity = 0.95,
        };
        glow.Freeze();

        _bar = new Border
        {
            Name = "EdgeAlertBar",
            Width = 96,
            Height = 4.5,
            CornerRadius = new CornerRadius(2.25),
            Background = fill,
            Effect = glow,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 2),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _scale,
            IsHitTestVisible = false,
        };

        Content = new Grid { IsHitTestVisible = false, Children = { _bar } };
        SourceInitialized += (_, _) => {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE,
                    NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE) | WsExClickThrough);
        };
    }

    internal void ShowAlert(bool animate, bool aboveTaskbar)
    {
        PositionAtBottom(aboveTaskbar);
        if (!IsVisible) Show();
        ApplyPulse(animate);
    }

    internal void HideAlert()
    {
        StopPulse();
        if (IsVisible) Hide();
    }

    private void PositionAtBottom(bool aboveTaskbar)
    {
        var screen = ScreenSizeDips();
        Left = Math.Round((screen.Width - Width) / 2.0);
        Top = (aboveTaskbar ? SystemParameters.WorkArea.Bottom : screen.Height) - Height;
    }

    private Size ScreenSizeDips()
    {
        int w = NativeMethods.GetSystemMetrics(0);
        int h = NativeMethods.GetSystemMetrics(1);
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            var m = source.CompositionTarget.TransformFromDevice;
            var tl = m.Transform(new Point(0, 0));
            var br = m.Transform(new Point(w, h));
            return new Size(br.X - tl.X, br.Y - tl.Y);
        }
        return new Size(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
    }

    private void ApplyPulse(bool animate)
    {
        if (!animate)
        {
            StopPulse();
            _bar.Opacity = 0.92;
            _scale.ScaleX = 1;
            return;
        }
        if (_pulsing) return;
        _pulsing = true;
        var dur = TimeSpan.FromMilliseconds(1100);
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        var fade = new DoubleAnimation(0.98, 0.30, dur)
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease,
        };
        var breathe = new DoubleAnimation(1.0, 1.16, dur)
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = ease,
        };
        _bar.BeginAnimation(UIElement.OpacityProperty, fade);
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, breathe);
    }

    private void StopPulse()
    {
        if (!_pulsing) return;
        _pulsing = false;
        _bar.BeginAnimation(UIElement.OpacityProperty, null);
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _bar.Opacity = 0.92;
        _scale.ScaleX = 1;
    }
}
