using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using TuckDock.Models;
using TuckDock.Services;
using static TuckDock.Services.Strings;

namespace TuckDock.Views;

/// <summary>
/// 方案B 设置窗「调音台」实时迷你 Dock 预览：反映底板色/不透明度/圆角/图标尺寸/间距，
/// 可播放收放动效与模拟新消息提醒（橙红发光 + 角标 + 轻跳 + 底边呼吸光条）。纯手写零依赖。
/// </summary>
internal sealed class SettingsPreviewDock : IDisposable
{
    private const double Scale = 0.72;
    private readonly DockWindow _dock;
    private readonly SettingsTheme.Skin _skin;
    private StackPanel? _host;
    private Border? _capsule;
    private Border? _edgeGlow;
    private readonly List<Grid> _cells = new();
    private readonly List<Border> _tiles = new();
    private readonly List<Ellipse> _badges = new();
    private int _msgIndex = -1;
    private DispatcherTimer? _msgClear;
    private DispatcherTimer? _playGap;

    internal SettingsPreviewDock(DockWindow dock, SettingsTheme.Skin skin)
    {
        _dock = dock;
        _skin = skin;
    }

    /// <summary>构建预览条（外观/动画页顶部）。重复调用前先 <see cref="Refresh"/>。</summary>
    internal Border BuildStrip()
    {
        var strip = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderBrush = _skin.Hairline, BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 20), Padding = new Thickness(14, 26, 14, 14),
            Background = new LinearGradientBrush(
                new GradientStopCollection {
                    new GradientStop(Color.FromRgb(27, 42, 74), 0),
                    new GradientStop(Color.FromRgb(62, 74, 122), .45),
                    new GradientStop(Color.FromRgb(176, 106, 179), .72),
                    new GradientStop(Color.FromRgb(247, 178, 103), 1),
                }, 90),
        };
        var grid = new Grid();
        _host = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 40) };
        _host.Children.Add(BuildCapsule());
        grid.Children.Add(_host);
        var cap = _skin.Label(L("实时预览 · 改动立即生效", "Live preview · changes apply instantly"), 10.5,
            SettingsTheme.Skin.Argb(190, 255, 255, 255));
        cap.HorizontalAlignment = HorizontalAlignment.Left; cap.VerticalAlignment = VerticalAlignment.Top;
        cap.Margin = new Thickness(12, 7, 0, 0);
        grid.Children.Add(cap);
        var play = _skin.StyledButton(L("▶ 播放收放动效", "▶ Play motion"), Play, primary: true);
        play.Name = "PreviewPlayMotion";
        var msg = _skin.StyledButton(L("✉ 模拟新消息", "✉ Simulate message"), ToggleMessage);
        msg.Name = "PreviewMsgDemo";
        msg.Margin = new Thickness(8, 0, 0, 0);
        var btns = _skin.HStack(play, msg);
        btns.HorizontalAlignment = HorizontalAlignment.Center; btns.VerticalAlignment = VerticalAlignment.Bottom;
        btns.Margin = new Thickness(0, 0, 0, 8);
        grid.Children.Add(btns);
        _edgeGlow = new Border
        {
            Width = 120, Height = 3, CornerRadius = new CornerRadius(2), Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 3),
            Background = new LinearGradientBrush(
                new GradientStopCollection {
                    new GradientStop(Color.FromArgb(0, 255, 107, 44), 0),
                    new GradientStop(Color.FromRgb(255, 107, 44), .3),
                    new GradientStop(Color.FromRgb(255, 59, 29), .5),
                    new GradientStop(Color.FromRgb(255, 107, 44), .7),
                    new GradientStop(Color.FromArgb(0, 255, 107, 44), 1),
                }, 0),
        };
        grid.Children.Add(_edgeGlow);
        strip.Child = grid;
        return strip;
    }

    /// <summary>滑块合帧刷新：重建胶囊，保留新消息演示状态。</summary>
    internal void Refresh()
    {
        if (_host == null) return;
        int keep = _msgIndex;
        _host.Children.Clear();
        _host.Children.Add(BuildCapsule());
        if (keep >= 0 && keep < _cells.Count) ApplyMessage(keep, hop: false);
    }

    private Border BuildCapsule()
    {
        var s = _dock.Settings;
        double icon = Math.Round(s.Size * Scale);
        double gap = Math.Max(2, Math.Round(s.Gap * Scale));
        var (r, g, b) = SettingsTheme.HexRgb(s.Tint);
        var capsule = new Border
        {
            CornerRadius = new CornerRadius(Math.Round(s.Radius * Scale)),
            Background = new SolidColorBrush(Color.FromArgb((byte)(s.Alpha / 100.0 * 235), r, g, b)),
            BorderBrush = SettingsTheme.Skin.Argb(70, 255, 255, 255),
            BorderThickness = new Thickness(s.Alpha == 0 ? 0 : 1),
            Padding = new Thickness(10, 6, 10, 6),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        capsule.RenderTransform = new TranslateTransform();
        _capsule = capsule;
        _cells.Clear(); _tiles.Clear(); _badges.Clear();
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        void Tool(string code)
        {
            var t = _skin.IconGlyph(code, icon * .5, Brushes.White);
            t.Margin = new Thickness(2, 0, 2, 0);
            t.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(t);
        }
        if (s.Start) Tool("\uE74C");
        if (s.Search) Tool("\uE721");
        if (s.Start || s.Search)
            row.Children.Add(new Border { Width = 1, Background = SettingsTheme.Skin.Argb(70, 255, 255, 255), Margin = new Thickness(4, 3, 4, 3) });
        var items = _dock.PinnedApps
            .SelectMany(p => p.IsGroup && p.Children != null ? DockTree.Leaves(p.Children) : new[] { p })
            .Take(8).ToList();
        if (items.Count == 0) items = SystemPins.List().Take(8).ToList();
        foreach (var item in items)
        {
            var cell = new Grid { Width = icon, Height = icon, Margin = new Thickness(0, 0, gap, 0) };
            cell.RenderTransform = new TranslateTransform();
            var art = DockWindow.Artwork(item);
            var tile = new Border
            {
                CornerRadius = new CornerRadius(icon * .24),
                Background = art is TextBlock ? SettingsTheme.Skin.Argb(40, 255, 255, 255) : null,
                Child = new Viewbox { Child = art, Stretch = Stretch.Uniform },
            };
            cell.Children.Add(tile);
            var badge = new Ellipse
            {
                Width = 11, Height = 11,
                Fill = SettingsTheme.Skin.Brush(255, 59, 29), Stroke = Brushes.White, StrokeThickness = 2,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -3, -3, 0), Visibility = Visibility.Collapsed,
            };
            cell.Children.Add(badge);
            _cells.Add(cell); _tiles.Add(tile); _badges.Add(badge);
            row.Children.Add(cell);
        }
        capsule.Child = row;
        return capsule;
    }

    /// <summary>播放收放：下沉 → 回升过冲 → 图标按间隔轻跳，遵循动画开关与倍速。</summary>
    internal void Play()
    {
        var s = _dock.Settings;
        if (_capsule == null || !s.Motion) return;
        double f = 100.0 / Math.Max(50, s.Speed);
        var move = (TranslateTransform)_capsule.RenderTransform;
        double depth = _capsule.ActualHeight + 24;
        var sink = new DoubleAnimation(depth, TimeSpan.FromMilliseconds(420 * f)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(420 * f));
        sink.Completed += (_, _) =>
        {
            _playGap?.Stop();
            _playGap = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(480 * f) };
            _playGap.Tick += (_, _) =>
            {
                _playGap.Stop();
                var rise = new DoubleAnimationUsingKeyFrames();
                rise.KeyFrames.Add(new EasingDoubleKeyFrame(depth, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                rise.KeyFrames.Add(new EasingDoubleKeyFrame(-6, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380 * f))));
                rise.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(560 * f))));
                move.BeginAnimation(TranslateTransform.YProperty, rise);
                _capsule.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(300 * f)));
                for (int i = 0; i < _cells.Count; i++)
                {
                    var tm = (TranslateTransform)_cells[i].RenderTransform;
                    var hop = new DoubleAnimationUsingKeyFrames();
                    hop.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                    hop.KeyFrames.Add(new EasingDoubleKeyFrame(-s.Bounce, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150 * f))));
                    hop.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(340 * f))));
                    var begin = TimeSpan.FromMilliseconds(i * s.Stagger * f);
                    hop.BeginTime = begin;
                    tm.BeginAnimation(TranslateTransform.YProperty, hop);
                }
            };
            _playGap.Start();
        };
        move.BeginAnimation(TranslateTransform.YProperty, sink);
        _capsule.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>模拟新消息：再点一次清除。</summary>
    internal void ToggleMessage()
    {
        if (_msgIndex >= 0) { ClearMessage(); return; }
        if (_cells.Count == 0 || !_dock.Settings.MessageAlert) return;
        ApplyMessage(Math.Min(2, _cells.Count - 1), hop: true);
        _msgClear?.Stop();
        _msgClear = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.2) };
        _msgClear.Tick += (_, _) => ClearMessage();
        _msgClear.Start();
    }

    private void ApplyMessage(int index, bool hop)
    {
        _msgIndex = index;
        _badges[index].Name = "PreviewMsgBadge";
        _badges[index].Visibility = Visibility.Visible;
        _tiles[index].Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = Color.FromRgb(255, 90, 31), BlurRadius = 14, ShadowDepth = 0, Opacity = .85,
        };
        if (hop)
        {
            var tm = (TranslateTransform)_cells[index].RenderTransform;
            var seq = new DoubleAnimationUsingKeyFrames();
            seq.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            seq.KeyFrames.Add(new EasingDoubleKeyFrame(-9, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
            seq.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(280))));
            seq.KeyFrames.Add(new EasingDoubleKeyFrame(-6, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(420))));
            seq.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(620))));
            tm.BeginAnimation(TranslateTransform.YProperty, seq);
        }
        if (_edgeGlow != null && _dock.Settings.MessageEdgeGlow)
        {
            var breathe = new DoubleAnimation(1, TimeSpan.FromMilliseconds(800)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() };
            _edgeGlow.BeginAnimation(UIElement.OpacityProperty, breathe);
        }
    }

    private void ClearMessage()
    {
        _msgClear?.Stop();
        if (_msgIndex >= 0 && _msgIndex < _badges.Count)
        {
            _badges[_msgIndex].Name = "";
            _badges[_msgIndex].Visibility = Visibility.Collapsed;
            _tiles[_msgIndex].Effect = null;
        }
        _msgIndex = -1;
        _edgeGlow?.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250)));
    }

    public void Dispose()
    {
        _msgClear?.Stop();
        _playGap?.Stop();
    }
}
