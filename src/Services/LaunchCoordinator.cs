using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TuckDock.Services;

internal enum LaunchMode { Smart, Reuse, Always }
internal enum LaunchAction { Start, Activate, Tray, Wait }

// 在 UI 线程按目标合并请求。带参数的快捷方式和文档保留各自的路径。
internal sealed class LaunchCoordinator
{
    private readonly Dictionary<string, (long Time, bool Starting)> _recent = new(StringComparer.OrdinalIgnoreCase);

    internal LaunchAction Decide(string key, long now, bool window, bool background,
        LaunchMode mode = LaunchMode.Smart, bool force = false)
    {
        foreach (string old in _recent.Where(p => now - p.Value.Time >= 8000).Select(p => p.Key).ToArray())
            _recent.Remove(old);

        bool exe = key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        if (!force && _recent.TryGetValue(key, out var last))
        {
            long elapsed = now - last.Time;
            // 冷启动仍保留 800ms / 3s / 8s 防重入；已打开窗口的来回切换仅保留 180ms 硬件防误双击，
            // 避免用户点开窗口后短时间内再次点击收起时被吞击。
            int cooldown = window ? 180 : 800;
            if (elapsed < cooldown || (last.Starting && !window && elapsed < (background ? 8000 : 3000)))
                return LaunchAction.Wait;
        }
        if (!force && mode != LaunchMode.Always)
        {
            if (window)
            {
                _recent[key] = (now, false);
                return LaunchAction.Activate;
            }
            // 已知该应用后台重复启动可能等待 20 秒后报错。先按完整路径确认同一会话的实例。
            if (background && (mode == LaunchMode.Reuse ||
                Path.GetFileName(key).Equals("clash-verge.exe", StringComparison.OrdinalIgnoreCase)))
                return LaunchAction.Tray;
        }
        _recent[key] = (now, exe && mode != LaunchMode.Always);
        return LaunchAction.Start;
    }

    internal void Failed(string key, long time)
    {
        if (_recent.TryGetValue(key, out var request) && request.Time == time) _recent.Remove(key);
    }
}
