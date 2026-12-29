using System;
using System.Threading.Tasks;
using System.Windows.Automation;
using static TuckDock.Services.NativeMethods;

namespace TuckDock.Services;

// Explorer 隐藏任务栏后不再暴露按钮树。隐藏前只保存系统箭头的 Invoke 能力，并在任务栏句柄不变时复用缓存。
internal sealed class NativeTray
{
    private static readonly string[] Labels = { "显示隐藏的图标", "显示隐藏图标", "Show hidden icons", "顯示隱藏的圖示" };

    private readonly object _gate = new();
    private readonly Func<IntPtr> _findTaskbar;
    private readonly Func<bool> _isTaskbarVisible;
    private readonly Func<IntPtr, Action?> _findArrow;
    private readonly int _waitMs;

    private IntPtr _cachedTaskbar;
    private Action? _cachedInvoke;
    private Task<(IntPtr Taskbar, Action? Invoke)>? _pending;
    private IntPtr _pendingTaskbar;

    internal NativeTray()
        : this(
            () => TaskbarService.TryFindTaskbar(out var tray) ? tray : IntPtr.Zero,
            () => TaskbarService.TryGetVisible(out bool visible) && visible,
            FindArrow,
            750)
    { }

    /// <summary>供单元测试注入模拟任务栏与查找行为。</summary>
    internal NativeTray(
        Func<IntPtr> findTaskbar,
        Func<bool> isTaskbarVisible,
        Func<IntPtr, Action?> findArrow,
        int waitMs = 750)
    {
        _findTaskbar = findTaskbar;
        _isTaskbarVisible = isTaskbarVisible;
        _findArrow = findArrow;
        _waitMs = waitMs;
    }

    /// <summary>启动时后台预查找，不阻塞调用线程。</summary>
    internal void Prewarm() => EnsureReady(wait: false);

    /// <summary>隐藏任务栏前准备：已有同句柄有效缓存直接复用（0ms）；否则等待本次查找完成后再隐藏任务栏。</summary>
    internal void Prepare() => EnsureReady(wait: true);

    private void EnsureReady(bool wait)
    {
        IntPtr tray = _findTaskbar();
        if (tray == IntPtr.Zero) return;

        Task<(IntPtr Taskbar, Action? Invoke)>? toWait = null;
        lock (_gate)
        {
            if (_cachedInvoke != null && _cachedTaskbar == tray) return;
            if (_pending != null && !_pending.IsCompleted && _pendingTaskbar == tray)
            {
                toWait = _pending;
            }
            else
            {
                _pendingTaskbar = tray;
                _pending = StartFind(tray);
                toWait = _pending;
            }
        }

        if (wait && toWait != null && !toWait.IsCompleted)
        {
            try { toWait.Wait(_waitMs); }
            catch (Exception ex) { LogService.Warn("等待原生托盘定位异常：" + ex.Message); }
        }
    }

    private Task<(IntPtr Taskbar, Action? Invoke)> StartFind(IntPtr tray)
    {
        return Task.Run(() =>
        {
            Action? invoke = null;
            try { invoke = _findArrow(tray); }
            catch (Exception ex) { LogService.Warn("原生托盘无法定位：" + ex.Message); }

            lock (_gate)
            {
                if (invoke != null)
                {
                    _cachedTaskbar = tray;
                    _cachedInvoke = invoke;
                }
                else if (_cachedTaskbar != tray)
                {
                    // 仅当任务栏已换成新句柄时清理旧缓存；绝不用空结果覆盖同句柄的有效缓存。
                    _cachedTaskbar = IntPtr.Zero;
                    _cachedInvoke = null;
                }
            }
            return (tray, invoke);
        });
    }

    private static Action? FindArrow(IntPtr tray)
    {
        if (tray == IntPtr.Zero) return null;
        var root = AutomationElement.FromHandle(tray);
        var names = Array.ConvertAll(Labels, label => (Condition)new PropertyCondition(AutomationElement.NameProperty, label));
        var match = new AndCondition(new OrCondition(names),
            new OrCondition(new PropertyCondition(AutomationElement.ClassNameProperty, "SystemTray.NormalButton"),
                            new PropertyCondition(AutomationElement.ClassNameProperty, "Button")));
        var arrow = root.FindFirst(TreeScope.Descendants, match);
        if (arrow != null && arrow.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern))
        {
            var invokePattern = (InvokePattern)pattern;
            return () => invokePattern.Invoke();
        }
        return null;
    }

    internal bool Toggle()
    {
        bool visible = _isTaskbarVisible();
        if (visible) EnsureReady(wait: true);
        else WaitPendingIfAny();

        IntPtr tray = _findTaskbar();
        Action? invoke;
        lock (_gate)
        {
            invoke = (tray != IntPtr.Zero && _cachedTaskbar == tray) ? _cachedInvoke : null;
        }
        if (invoke == null) return false;

        try
        {
            invoke();
            return true;
        }
        catch (Exception ex)
        {
            LogService.Warn("原生托盘无法打开：" + ex.Message);
            lock (_gate)
            {
                if (_cachedTaskbar == tray) _cachedInvoke = null;
            }
            // 若任务栏可见且旧句柄恰好失效，立刻重查再试一次。
            if (_isTaskbarVisible())
            {
                EnsureReady(wait: true);
                lock (_gate)
                {
                    invoke = (tray != IntPtr.Zero && _cachedTaskbar == tray) ? _cachedInvoke : null;
                }
                if (invoke != null)
                {
                    try { invoke(); return true; }
                    catch (Exception retryEx) { LogService.Warn("原生托盘重试仍无法打开：" + retryEx.Message); }
                }
            }
            return false;
        }
    }

    private void WaitPendingIfAny()
    {
        Task<(IntPtr Taskbar, Action? Invoke)>? pending;
        lock (_gate) { pending = _pending; }
        if (pending != null && !pending.IsCompleted)
        {
            try { pending.Wait(_waitMs); }
            catch (Exception ex) { LogService.Warn("等待原生托盘定位异常：" + ex.Message); }
        }
    }

    internal static bool IsOpen => IsWindowVisible(FindWindow("TopLevelWindowForOverflowXamlIsland", null)) ||
        IsWindowVisible(FindWindow("NotifyIconOverflowWindow", null));
}
