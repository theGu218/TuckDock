using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TuckDock.Services;

namespace TuckDock.Views;

// 外层保留原占位，收放使用 Decorator，悬停变换图像及其点击层。
internal sealed class HoverMotion
{
    private sealed class Node
    {
        internal readonly Border Tile;
        internal readonly ScaleTransform Scale = new();
        internal readonly TranslateTransform Move = new();
        internal HoverSpring Spring;
        internal double Target;
        internal Node? Left;
        internal double Amount => Math.Max(0, Math.Min(1, Spring.Value));
        internal Node(Border tile)
        {
            Tile = tile;
            var content = tile.Child is Decorator d && d.GetType() == typeof(Decorator) ? d.Child : tile.Child;
            var art = content is Grid { Name: "RunningIcon" } grid ? grid.Children[0] : content;
            art.RenderTransformOrigin = new Point(.5, .5);
            art.RenderTransform = new TransformGroup { Children = { Scale, Move } };
        }

        internal void Draw(double zoom, double lift)
        {
            double amount = Amount;
            Scale.ScaleX = Scale.ScaleY = 1 + zoom * amount;
            Move.Y = -lift * amount;
            int z = (int)Math.Round(amount * 100);
            if (Panel.GetZIndex(Tile) != z) Panel.SetZIndex(Tile, z);
        }
    }

    private readonly Panel _host;
    private readonly bool _grid;
    private readonly Stopwatch _clock = new();
    private Dictionary<object, Node> _nodes = new();
    private Point? _pointer;
    private bool _dirty, _active;
    private double _previous, _leaveAt;
    private double _pitch, _zoom, _lift, _artWidth;
    private int _duration, _style, _influence;
    internal event Action? PointerLeft;

    internal HoverMotion(Panel host, bool grid)
    {
        _host = host;
        _grid = grid;
        host.Unloaded += (_, _) => Reset();
        host.IsVisibleChanged += (_, _) => { if (!host.IsVisible) Reset(); };
        host.IsMouseCaptureWithinChanged += (_, _) => {
            if (_nodes.Count == 0) return;
            // 按住时停在当前帧。释放后继续，真正拖动时由 BeginDrag 清除。
            if (host.IsMouseCaptureWithin) { _leaveAt = 0; Stop(); }
            else Start();
        };
    }

    internal void Bind(IEnumerable<Border> tiles, AppSettings prefs, double pitch, double zoom, double lift, double artWidth = 0)
    {
        var previous = _nodes;
        _nodes = new();
        _pitch = pitch;
        _artWidth = artWidth;
        _style = prefs.HoverStyle;
        _influence = prefs.Influence;
        _duration = prefs.HoverMs;
        _zoom = zoom;
        _lift = lift;
        if (!prefs.Motion || !prefs.Hover || (_grid && !prefs.FolderHover) || !SystemParameters.ClientAreaAnimation)
        {
            Reset();
            return;
        }
        int index = 0;
        Node? left = null;
        foreach (var tile in tiles)
        {
            object key = tile.Tag ?? index;
            if (_nodes.ContainsKey(key)) key = tile;
            var node = new Node(tile) { Left = left };
            left = node;
            if (previous.TryGetValue(key, out var old))
            {
                node.Spring = old.Spring;
            }
            _nodes.Add(key, node);
            index++;
        }
        Draw();
        // 重建图标不得取消已经排队的离开事件。
        if (_pointer.HasValue) { _dirty = true; Start(); }
        else if (!_active) Reset();
    }

    internal bool HasPointer => _pointer.HasValue;

    internal void PointAt(Point point)
    {
        if (_nodes.Count == 0) return;
        // 即使回到同一位置也要先撤销离开。相对上次接受的位置比较，缓慢移动仍能累积。
        _leaveAt = 0;
        if (_pointer is Point last && !HoverProfile.Moved(point.X - last.X, point.Y - last.Y)) return;
        _pointer = point;
        _dirty = true;
        Start();
    }

    internal void Leave()
    {
        if (!_pointer.HasValue || _leaveAt > 0) return;
        Start();
        _leaveAt = _clock.Elapsed.TotalSeconds + .09;
    }

    private void Start()
    {
        if (_active || _host.IsMouseCaptureWithin) return;
        _active = true;
        _clock.Restart();
        _previous = 0;
        CompositionTarget.Rendering += Render;
    }

    private void UpdateTargets()
    {
        _dirty = false;
        Node? nearest = null;
        double closest = double.MaxValue;
        foreach (var node in _nodes.Values)
        {
            node.Target = 0;
            if (_pointer is not Point p) continue;
            var tile = node.Tile;
            var center = tile.TranslatePoint(new Point(tile.ActualWidth / 2, tile.ActualHeight / 2), _host);
            double dx = (p.X - center.X) / _pitch;
            double dy = _grid ? (p.Y - center.Y) / 86 : 0;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            if (_style == 0)
            {
                if (distance < closest) { closest = distance; nearest = node; }
            }
            else node.Target = HoverProfile.Weight(distance, _style, _influence, _grid);
        }
        if (nearest != null) nearest.Target = HoverProfile.Weight(closest, _style, _influence);
    }

    private void Render(object? sender, EventArgs args)
    {
        double now = _clock.Elapsed.TotalSeconds;
        double dt = Math.Min(.05, now - _previous);
        _previous = now;
        if (_leaveAt > 0 && now >= _leaveAt)
        {
            _pointer = null;
            _leaveAt = 0;
            _dirty = true;
            PointerLeft?.Invoke();
        }
        if (_dirty) UpdateTargets();
        bool moving = false;
        foreach (var node in _nodes.Values)
        {
            if (node.Target == 0 && node.Spring.Value == 0) continue;
            moving |= node.Spring.Advance(node.Target, dt, _duration + (node.Target == 0 ? 20 : 0));
        }
        Draw();
        if (!moving && _leaveAt == 0) Stop();
    }

    private void Draw()
    {
        // 每帧用最挤的一对限制整条弧线的缩放，保留各自的高度和相对比例。
        double zoom = _zoom;
        if (_artWidth > 0)
        {
            double peak = 0;
            foreach (var node in _nodes.Values)
                if (node.Left != null) peak = Math.Max(peak, node.Left.Amount + node.Amount);
            if (peak > 0) zoom = Math.Min(zoom, 2 * Math.Max(0, _pitch - 1 - _artWidth) / (_artWidth * peak));
        }
        foreach (var node in _nodes.Values) node.Draw(zoom, _lift);
    }

    private void Stop()
    {
        CompositionTarget.Rendering -= Render;
        _active = false;
        _clock.Reset();
    }

    internal void Reset()
    {
        bool hadPointer = _pointer.HasValue;
        Stop();
        _pointer = null;
        _dirty = false;
        _leaveAt = 0;
        foreach (var node in _nodes.Values)
        {
            node.Spring = default;
            node.Target = 0;
            node.Draw(0, 0);
        }
        if (hadPointer) PointerLeft?.Invoke();
    }
}
