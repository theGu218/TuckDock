using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TuckDock.Services;

namespace TuckDock.Views;

// 外层 Border 留在原位接收点击。中间层负责进出，最内层图像负责悬停。
internal sealed class DockMotion(Border frame, DockPanel panel)
{
    private sealed class Layer(Decorator target)
    {
        private readonly ScaleTransform _scale = new();
        private readonly TranslateTransform _move = new();
        private double _startY, _startScale, _startOpacity;

        internal void Start(bool rising, bool resume)
        {
            target.RenderTransformOrigin = new Point(.5, .5);
            target.RenderTransform = new TransformGroup { Children = { _scale, _move } };
            if (!resume) Set(rising ? 32 : 0, rising ? .65 : 1, rising ? 0 : 1);
            _startY = _move.Y;
            _startScale = _scale.ScaleX;
            _startOpacity = target.Opacity;
        }

        internal void Draw(bool rising, double t, double bounce)
        {
            double eased = rising ? 1 - Math.Pow(1 - t, 3) : t * t;
            double y = _startY + ((rising ? 0 : 32) - _startY) * eased;
            if (rising)
            {
                // 高度以最终停靠点为基准。中途折返时只按剩余距离回弹。
                double height = bounce * Math.Max(0, Math.Min(1, _startY / 24));
                static double Smooth(double u) => u * u * (3 - 2 * u);
                if (t <= .52)
                    y = -height + (_startY + height) * Math.Pow(1 - t / .52, 2);
                else if (t <= .78)
                    y = -height + 1.16 * height * Smooth((t - .52) / .26);
                else
                    y = .16 * height * (1 - Smooth((t - .78) / .22));
            }
            Set(y, _startScale + ((rising ? 1 : .65) - _startScale) * eased,
                _startOpacity + ((rising ? 1 : 0) - _startOpacity) * (rising ? eased : t));
        }

        private void Set(double y, double size, double alpha)
        {
            _move.Y = y;
            _scale.ScaleX = _scale.ScaleY = size;
            target.Opacity = Math.Max(0, Math.Min(1, alpha));
        }

        internal void Reset() { target.RenderTransform = Transform.Identity; target.Opacity = 1; }
    }

    private readonly Stopwatch _clock = new();
    private Layer[] _layers = Array.Empty<Layer>();
    private WavePlan? _wave;
    private Action? _done;
    private double _total, _alpha, _offset, _bounce;
    private readonly TranslateTransform _slide = new();
    private int _effect, _anchor;
    private bool _enter;
    internal Action? BeforePlay { get; set; }
    internal bool Active => _clock.IsRunning;

    internal void Play(AppSettings prefs, bool enter, Action? done = null)
    {
        BeforePlay?.Invoke();
        int effect = enter ? prefs.RevealEffect : prefs.HideEffect;
        if (!prefs.Motion || !SystemParameters.ClientAreaAnimation || effect == 3)
        {
            Stop();
            done?.Invoke();
            return;
        }
        bool resume = Active;
        if (resume) CompositionTarget.Rendering -= Render;
        _done = done;
        _enter = enter;
        _effect = effect;
        _bounce = prefs.Bounce;
        _alpha = resume ? frame.Opacity : enter ? 0 : 1;
        _offset = resume ? _slide.Y : effect == 1 && enter ? 10 : 0;
        frame.RenderTransform = _slide;
        if (enter && !resume)
        {
            double x = Mouse.GetPosition(panel).X;
            _anchor = x < 0 || x >= panel.ActualWidth ? panel.Children.Count / 2 : (int)(x / (panel.BaseSize + panel.Spacing));
        }
        bool continuedWave = resume && _wave != null;
        if (effect == 0 || continuedWave)
        {
            if (!continuedWave)
                _layers = panel.Children.Cast<Border>().Select(b => new Layer((Decorator)b.Child)).ToArray();
            _wave = new WavePlan(prefs, _layers.Length, _anchor, enter);
            foreach (var layer in _layers) layer.Start(enter, continuedWave);
            _total = _wave.Total;
        }
        else _total = (enter ? 180 : 150) * 100.0 / prefs.Speed;
        _clock.Restart();
        Draw(0);
        CompositionTarget.Rendering += Render;
    }

    private void Draw(double elapsed)
    {
        double t = Math.Min(1, elapsed / _total);
        double fade = _wave == null ? t : _enter ? Math.Min(1, t * 4) : Math.Max(0, (t - .7) / .3);
        frame.Opacity = Math.Max(0, Math.Min(1, _alpha + ((_enter ? 1 : 0) - _alpha) * fade));
        _slide.Y = _offset + ((!_enter && _effect == 1 ? 10 : 0) - _offset) * t;
        if (_wave == null) return;
        for (int i = 0; i < _layers.Length; i++)
        {
            double local = (elapsed - _wave.Delay(i)) / _wave.Duration;
            _layers[i].Draw(_enter, Math.Max(0, Math.Min(1, local)), _bounce);
        }
    }

    private void Render(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalMilliseconds;
        if (now < _total) { Draw(now); return; }
        var done = _done;
        Stop();
        done?.Invoke();
    }

    internal void Stop()
    {
        CompositionTarget.Rendering -= Render;
        _clock.Reset();
        _done = null;
        frame.Opacity = 1;
        _slide.Y = 0;
        foreach (var layer in _layers) layer.Reset();
        _layers = Array.Empty<Layer>();
        _wave = null;
    }
}
