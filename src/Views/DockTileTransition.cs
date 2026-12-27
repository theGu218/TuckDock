using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TuckDock.Services;

namespace TuckDock.Views;

/// <summary>
/// 驱动 Dock 图标的局部入场、退场与重排滑移动画（仅操作最外层 Border 的 RenderTransform/Opacity 与 SlotFactor，
/// 与中间层 DockMotion 波浪、最内层 HoverMotion 悬停完全解耦）。
/// </summary>
internal sealed class DockTileTransition(DockPanel panel, Action onSettled)
{
    private enum Kind { Exit, Enter, Slide }

    private sealed class Entry
    {
        internal readonly Border Tile;
        internal readonly Kind Kind;
        internal readonly double StartMs;
        internal readonly double DurationMs;
        internal readonly double StartSlot;
        internal readonly double StartOpacity;
        internal readonly double TargetOpacity;
        internal readonly double StartDx;
        internal readonly ScaleTransform Scale = new();
        internal readonly TranslateTransform Move = new();

        internal Entry(Border tile, Kind kind, double startMs, double durationMs,
            double startSlot, double startOpacity, double targetOpacity, double startDx)
        {
            Tile = tile;
            Kind = kind;
            StartMs = startMs;
            DurationMs = Math.Max(40, durationMs);
            StartSlot = startSlot;
            StartOpacity = startOpacity;
            TargetOpacity = targetOpacity;
            StartDx = startDx;
            tile.RenderTransformOrigin = new Point(0.5, 0.5);
            tile.RenderTransform = new TransformGroup { Children = { Scale, Move } };
        }
    }

    private readonly Stopwatch _clock = new();
    private readonly List<Entry> _entries = new();
    private bool _running;

    internal bool Active => _running;

    internal bool IsEntering(Border tile)
    {
        for (int i = 0; i < _entries.Count; i++)
            if (ReferenceEquals(_entries[i].Tile, tile) && _entries[i].Kind == Kind.Enter) return true;
        return false;
    }

    private double NowMs()
    {
        if (!_clock.IsRunning) _clock.Start();
        return _clock.Elapsed.TotalMilliseconds;
    }

    internal void TrackExit(Border tile, int speed)
    {
        RemoveTrack(tile);
        DockPanel.SetIsExiting(tile, true);
        tile.IsHitTestVisible = false;
        double startSlot = Math.Max(0, Math.Min(1, DockPanel.GetSlotFactor(tile)));
        double startOpacity = Math.Max(0, Math.Min(1, tile.Opacity));
        double duration = 190.0 * 100.0 / Math.Max(50, speed);
        _entries.Add(new Entry(tile, Kind.Exit, NowMs(), duration, startSlot, startOpacity, 0, 0));
        EnsureRunning();
    }

    internal void TrackEnter(Border tile, double targetOpacity, int speed, double startSlot = 0)
    {
        RemoveTrack(tile);
        DockPanel.SetIsExiting(tile, false);
        tile.IsHitTestVisible = true;
        double clampedSlot = Math.Max(0, Math.Min(1, startSlot));
        DockPanel.SetSlotFactor(tile, clampedSlot);
        tile.Opacity = 0;
        double duration = 210.0 * 100.0 / Math.Max(50, speed);
        var entry = new Entry(tile, Kind.Enter, NowMs(), duration, clampedSlot, 0, targetOpacity, 0);
        entry.Scale.ScaleX = entry.Scale.ScaleY = 0.45;
        _entries.Add(entry);
        EnsureRunning();
    }

    internal void TrackSlide(Border tile, double startDx, double targetOpacity, int speed)
    {
        if (Math.Abs(startDx) < 0.75 || IsEntering(tile)) return;
        RemoveTrack(tile);
        double duration = 180.0 * 100.0 / Math.Max(50, speed);
        var entry = new Entry(tile, Kind.Slide, NowMs(), duration, 1, targetOpacity, targetOpacity, startDx);
        entry.Move.X = startDx;
        _entries.Add(entry);
        EnsureRunning();
    }

    internal void FinishImmediately()
    {
        if (_running)
        {
            CompositionTarget.Rendering -= Render;
            _running = false;
        }
        _clock.Reset();
        var exiting = new List<Border>();
        for (int i = 0; i < _entries.Count; i++)
        {
            var e = _entries[i];
            if (e.Kind == Kind.Exit) exiting.Add(e.Tile);
            else ResetTile(e.Tile, e.TargetOpacity);
        }
        _entries.Clear();
        // 防御性清理可能残留的退场节点，并确保所有存活槽位占比恢复为 1.0。
        for (int i = panel.Children.Count - 1; i >= 0; i--)
        {
            if (panel.Children[i] is not Border tile) continue;
            if (DockPanel.GetIsExiting(tile) || exiting.Contains(tile))
                panel.Children.RemoveAt(i);
            else if (DockPanel.GetSlotFactor(tile) != 1.0)
                DockPanel.SetSlotFactor(tile, 1.0);
        }
        panel.InvalidateMeasure();
        panel.InvalidateArrange();
    }

    private void RemoveTrack(Border tile)
    {
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_entries[i].Tile, tile)) _entries.RemoveAt(i);
        }
    }

    private void EnsureRunning()
    {
        if (_running || _entries.Count == 0) return;
        _running = true;
        CompositionTarget.Rendering += Render;
    }

    private void Render(object? sender, EventArgs args)
    {
        double now = NowMs();
        bool removedAny = false;
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            var e = _entries[i];
            double p = (now - e.StartMs) / e.DurationMs;
            if (p >= 1.0)
            {
                _entries.RemoveAt(i);
                if (e.Kind == Kind.Exit)
                {
                    if (panel.Children.Contains(e.Tile)) panel.Children.Remove(e.Tile);
                    removedAny = true;
                }
                else
                {
                    ResetTile(e.Tile, e.TargetOpacity);
                }
                continue;
            }

            if (e.Kind == Kind.Exit)
            {
                var (slot, scale, opacity) = DockTransitionMath.EvalExit(p, e.StartSlot, e.StartOpacity);
                DockPanel.SetSlotFactor(e.Tile, slot);
                e.Scale.ScaleX = e.Scale.ScaleY = scale;
                e.Tile.Opacity = opacity;
            }
            else if (e.Kind == Kind.Enter)
            {
                var (slot, scale, opacity) = DockTransitionMath.EvalEnter(p, e.StartSlot, e.TargetOpacity);
                DockPanel.SetSlotFactor(e.Tile, slot);
                e.Scale.ScaleX = e.Scale.ScaleY = scale;
                e.Tile.Opacity = opacity;
            }
            else
            {
                e.Move.X = DockTransitionMath.EvalSlide(p, e.StartDx);
            }
        }

        if (_entries.Count == 0)
        {
            CompositionTarget.Rendering -= Render;
            _running = false;
            _clock.Reset();
            panel.InvalidateMeasure();
            panel.InvalidateArrange();
            onSettled();
        }
        else if (removedAny)
        {
            panel.InvalidateMeasure();
            panel.InvalidateArrange();
        }
    }

    private static void ResetTile(Border tile, double opacity)
    {
        DockPanel.SetIsExiting(tile, false);
        DockPanel.SetSlotFactor(tile, 1.0);
        tile.RenderTransform = Transform.Identity;
        tile.Opacity = opacity;
        tile.IsHitTestVisible = true;
    }
}
