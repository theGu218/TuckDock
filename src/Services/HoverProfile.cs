using System;

namespace TuckDock.Services;

internal static class HoverProfile
{
    internal static bool Moved(double dx, double dy) => dx * dx + dy * dy > 1.5 * 1.5;

    internal static bool InLane(double x, double y, double width, double height, double topAllowance, bool engaged)
    {
        double edge = engaged ? 2 : 0;
        return x >= -edge && x <= width + edge && y >= (engaged ? -topAllowance : 0) && y <= height + edge;
    }

    // 距离以相邻中心间距为单位。末端淡出到零，避免远处突然跳变。
    internal static double Weight(double distance, int style, int influence, bool grid = false)
    {
        if (style == 0) return distance <= .75 ? 1 : 0;
        if (distance >= 3) return 0;
        if (grid)
        {
            // 文件夹保留较窄的二维衰减，避免同时抬起多行。
            double radius = (style == 1 ? .41 : .64) + .004 * influence;
            return Math.Exp(-.5 * distance * distance / (radius * radius)) * Math.Min(1, 3 - distance);
        }
        // 默认宽度为 1，两侧第一圈约 61%，第二圈约 22%，第三圈平滑归零。
        double d = distance / ((style == 1 ? .86 : 1.10) + .004 * influence);
        double factor = 1 / (1 + .28 * d * d);
        double tail = Math.Max(0, distance - 2);
        return factor * factor * (1 - tail * tail * (3 - 2 * tail));
    }
}

internal struct HoverSpring
{
    internal double Value { get; private set; }
    private double _speed;

    // 临界阻尼的解析解。重新指向另一图标时保留位移和速度。
    internal bool Advance(double target, double seconds, int durationMs)
    {
        double omega = 4900.0 / Math.Max(1, durationMs);
        double delta = Value - target, slope = _speed + omega * delta;
        double decay = Math.Exp(-omega * seconds);
        Value = target + (delta + slope * seconds) * decay;
        _speed = (_speed - omega * slope * seconds) * decay;
        if (Math.Abs(Value - target) > .0005 || Math.Abs(_speed) > .01) return true;
        Value = target;
        _speed = 0;
        return false;
    }
}

// 排序按离起点的距离，收起时逆序。限制整段时长，不让长栏末尾的应用一直等待。
internal sealed class WavePlan
{
    private readonly double _origin, _first, _steps, _interval;
    private readonly bool _enter;
    internal double Duration { get; }
    internal double Total { get; }

    internal WavePlan(AppSettings s, int count, int pointer, bool entering)
    {
        _enter = entering;
        int last = Math.Max(0, count - 1);
        _origin = s.Direction switch { 0 => 0, 1 => last / 2.0, _ => Math.Max(0, Math.Min(last, pointer)) };
        _first = _origin % 1;
        _steps = Math.Max(_origin, last - _origin) - _first;
        double speed = s.Speed / 100.0;
        Duration = (entering ? 360 : 260) / speed;
        double cap = entering ? 800 : 650;
        _interval = Math.Min(s.Stagger * (entering ? 1 : 30.0 / 35) / speed, (cap - Duration) / Math.Max(1, _steps));
        Total = Math.Min(cap, Duration + _steps * _interval);
    }

    internal double Delay(int i)
    {
        double distance = Math.Abs(i - _origin) - _first;
        return (_enter ? distance : _steps - distance) * _interval;
    }
}
