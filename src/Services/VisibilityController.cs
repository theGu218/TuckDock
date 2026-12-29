using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace TuckDock.Services;

/// <summary>
/// 一个可切换可见性的系统目标（桌面图标 / 任务栏）。
/// 把具体的 Win32 操作抽象出来，让三层保障逻辑（<see cref="VisibilityController"/>）只写一份。
/// </summary>
public interface IVisibilityTarget
{
    /// <summary>日志用的中文名（如「桌面图标」「任务栏」）。</summary>
    string DisplayName { get; }

    bool TrySetVisible(bool visible, out string error);

    bool TryGetVisible(out bool visible);
}

/// <summary>隐藏期间需要定期维持的附加系统状态（例如任务栏隐藏时的底部工作区扩展）。</summary>
internal interface IHiddenStateMaintainer
{
    void MaintainHidden();
}

/// <summary>桌面图标目标（委托 <see cref="DesktopIconService"/>）。</summary>
public sealed class DesktopIconTarget : IVisibilityTarget
{
    public string DisplayName => "桌面图标";
    public bool TrySetVisible(bool visible, out string error) => DesktopIconService.TrySetVisible(visible, out error);
    public bool TryGetVisible(out bool visible) => DesktopIconService.TryGetVisible(out visible);
}

/// <summary>任务栏目标（委托 <see cref="TaskbarService"/>）。</summary>
public sealed class TaskbarTarget : IVisibilityTarget, IHiddenStateMaintainer
{
    public string DisplayName => "任务栏";
    private readonly TaskbarWorkArea? _area;
    internal Action? BeforeHide { get; set; }
    public TaskbarTarget() { }
    internal TaskbarTarget(string stateDirectory) => _area = new TaskbarWorkArea(stateDirectory);

    public bool TrySetVisible(bool visible, out string error)
    {
        if (!visible) BeforeHide?.Invoke();
        if (!TaskbarService.TrySetVisible(visible, out error)) return false;
        if (!visible) _area?.Release();
        else if (_area?.Restore() == false)
        {
            error = "任务栏已显示，Windows 未确认工作区恢复。已保留恢复记录。";
            return false;
        }
        return true;
    }
    public bool TryGetVisible(out bool visible) => TaskbarService.TryGetVisible(out visible);
    void IHiddenStateMaintainer.MaintainHidden() => _area?.EnsureReleased();
}

/// <summary>
/// 可见性控制的「三层保障」核心（c3 桌面图标 / c11 任务栏共用同一份逻辑）：
/// <list type="number">
/// <item>运行期校正：定时 <see cref="SyncToDesired"/>，explorer 重启或外部恢复后重新应用期望状态。</item>
/// <item>正常退出恢复：<see cref="RestoreOnExit"/>。</item>
/// <item>崩溃残留标记 + 下次启动兜底：隐藏时写标记文件，<see cref="RecoverStaleState"/> 启动时检测并恢复。</item>
/// </list>
/// 具体操作哪个系统目标由 <see cref="IVisibilityTarget"/> 决定，标记文件名各自独立。
/// </summary>
public class VisibilityController
{
    private readonly string _flagPath;
    private readonly IVisibilityTarget _target;
    private bool _desiredVisible = true;
    private bool _owned;

    public VisibilityController(string stateDirectory, string flagFileName, IVisibilityTarget target)
    {
        _flagPath = Path.Combine(stateDirectory, flagFileName);
        _target = target;
        // 启动兜底仍有残留时，等待 Explorer 恢复。即使禁用自动隐藏也需要执行。
        if (File.Exists(_flagPath)) _startupAttemptsRemaining = StartupAttempts - 1;
        if (target.TryGetVisible(out bool visible)) _desiredVisible = visible;
    }

    /// <summary>当前期望的可见性。</summary>
    public bool DesiredVisible => _desiredVisible;

    /// <summary>立即应用 visible 指定的可见性。失败时 error 说明原因。</summary>
    public bool SetVisible(bool visible, out string error)
    {
        _startupAttemptsRemaining = 0;
        _hideRequested = false;
        bool applied = Apply(visible, out error);
        if (!applied && File.Exists(_flagPath) && (visible || !_owned))
        {
            // 明确要求显示后即使 Explorer 暂时无响应，也不能再执行旧的隐藏校正。
            _owned = false;
            if (!_desiredVisible || !visible) _startupAttemptsRemaining = StartupAttempts - 1;
            if (visible) _desiredVisible = true;
        }
        return applied;
    }

    private bool Apply(bool visible, out string error)
    {
        error = string.Empty;
        if (!visible && !_owned)
        {
            if (File.Exists(_flagPath))
            {
                error = "上次恢复尚未完成，请先恢复桌面与任务栏。";
                return false;
            }
            if (!_target.TryGetVisible(out bool actual))
            {
                error = "无法确认窗口状态，请稍后再试。";
                return false;
            }
            if (!actual) { _desiredVisible = false; return true; }
            if (!WriteFlag())
            {
                error = "无法保存恢复记录，已取消隐藏。";
                return false;
            }
        }
        if (!_target.TrySetVisible(visible, out error))
        {
            if (_target.TryGetVisible(out bool stillVisible) && stillVisible)
            {
                if (visible)
                {
                    // 显示窗口成功、恢复布局失败。暂停隐藏校正并保留恢复记录。
                    _desiredVisible = true;
                    _owned = false;
                }
                else if (!_owned) ClearFlag();
            }
            return false;
        }
        _desiredVisible = visible;
        _owned = !visible;
        if (visible) ClearFlag();

        LogService.Info(_target.DisplayName + "切换为：" + (visible ? "可见" : "隐藏"));
        return true;
    }

    // 首次渲染后立即尝试，余下机会交给主栏现有的两秒同步，不阻塞等待 Explorer。
    private const int StartupAttempts = 16;
    private int _startupAttemptsRemaining;
    private bool _hideRequested;
    internal void CancelStartupHide() => _hideRequested = false;

    internal void HideAtStartup()
    {
        if (_owned) return;
        _hideRequested = true;
        _startupAttemptsRemaining = StartupAttempts;
        SyncToDesired();
    }

    private void TryStartupVisibility()
    {
        _startupAttemptsRemaining--;
        string error = "系统窗口尚未就绪";
        bool pendingRestore = File.Exists(_flagPath);
        if (!pendingRestore && !_hideRequested)
        {
            _startupAttemptsRemaining = 0;
            return;
        }
        if (_target.TryGetVisible(out bool actual))
        {
            if (!pendingRestore) _desiredVisible = actual;
            // 先处理仍未恢复的旧记录，不能直接覆盖其中的工作区坐标。
            if (pendingRestore)
            {
                if (!Apply(true, out error) || File.Exists(_flagPath))
                {
                    if (_startupAttemptsRemaining == 0) LogService.Warn(_target.DisplayName + "恢复未完成，已停止重试：" + error);
                    return;
                }
                actual = true;
            }
            if (!_hideRequested || (actual && Apply(false, out error) && _owned))
            {
                _startupAttemptsRemaining = 0;
                return;
            }
        }
        if (_startupAttemptsRemaining == 0) LogService.Warn(_target.DisplayName + "启动显隐未完成，停止重试：" + error);
    }

    /// <summary>按期望状态校正实际状态（定时轮询用）。</summary>
    public void SyncToDesired()
    {
        if (_startupAttemptsRemaining > 0)
        {
            TryStartupVisibility();
            return;
        }
        if (!_owned)
        {
            // 不接管用户在 Windows 中主动隐藏的窗口，只刷新菜单状态。
            if (_target.TryGetVisible(out bool current)) _desiredVisible = current;
            return;
        }

        if (!_target.TryGetVisible(out bool actual))
        {
            return; // explorer 正在重启，下一轮再试。
        }

        if (actual)
        {
            if (_target.TrySetVisible(false, out string error))
            {
                LogService.Info("检测到" + _target.DisplayName + "被外部恢复，已重新隐藏（explorer 重启或手动切换）");
            }
            else
            {
                LogService.Warn("重新隐藏" + _target.DisplayName + "失败：" + error);
            }
        }
        else if (_target is IHiddenStateMaintainer maintainer)
        {
            maintainer.MaintainHidden();
        }
    }

    /// <summary>恢复可见并清除标记。退出路径统一调用这里。</summary>
    public void RestoreOnExit()
    {
        _startupAttemptsRemaining = 0;
        _hideRequested = false;
        if (!_owned && !File.Exists(_flagPath)) return;

        if (SetVisible(true, out string error))
        {
            LogService.Info("退出前已恢复" + _target.DisplayName);
        }
        else
        {
            // 手动恢复、注销取消时仍有同步计时器。若已退出，保留标记给下次启动。
            _startupAttemptsRemaining = StartupAttempts - 1;
            LogService.Warn("退出前恢复" + _target.DisplayName + "失败（保留标记以便下次启动修复）：" + error);
        }
    }

    /// <summary>启动时兜底：上次若崩溃/被强杀，目标可能仍处于隐藏状态。</summary>
    public static void RecoverStaleState(string stateDirectory, string flagFileName, IVisibilityTarget target)
    {
        string flagPath = Path.Combine(stateDirectory, flagFileName);

        if (!File.Exists(flagPath))
        {
            return;
        }

        LogService.Warn("检测到上次异常退出时" + target.DisplayName + "仍被隐藏，正在恢复");

        if (target.TrySetVisible(true, out string error))
        {
            TryDelete(flagPath);
            LogService.Info(target.DisplayName + "已恢复，残留标记已清除");
        }
        else
        {
            LogService.Warn("恢复" + target.DisplayName + "失败（标记保留）：" + error);
        }
    }

    // 同一次登录内留下的标记可能来自崩溃。无法确认来源时宁可先恢复。
    internal static bool PauseAfterCrash(string directory, DateTime? logonUtc)
    {
        foreach (var name in new[] { IconVisibilityController.FlagFileName, TaskbarVisibilityController.FlagFileName })
        {
            string path = Path.Combine(directory, name);
            if (!File.Exists(path)) continue;
            if (!logonUtc.HasValue) return true;
            try
            {
                var written = File.GetLastWriteTimeUtc(path);
                if (written.Year <= 1601 || written >= logonUtc.Value) return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
        }
        return false;
    }

    private bool WriteFlag()
    {
        try
        {
            string dir = Path.GetDirectoryName(_flagPath) ?? ".";
            Directory.CreateDirectory(dir);
            File.WriteAllText(
                _flagPath,
                "pid=" + Process.GetCurrentProcess().Id + Environment.NewLine
                + "time=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine);
            return true;
        }
        catch (Exception ex)
        {
            LogService.Warn("写入" + _target.DisplayName + "状态标记失败：" + ex.Message);
            return false;
        }
    }

    private void ClearFlag() => TryDelete(_flagPath);

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            LogService.Warn("删除状态标记失败：" + ex.Message);
        }
    }
}

/// <summary>桌面图标可见性控制器（c3），固定「桌面图标」目标与标记文件名。</summary>
public class IconVisibilityController
{
    internal const string FlagFileName = "icons-hidden.flag";
    private readonly VisibilityController _core;

    public IconVisibilityController(string stateDirectory)
        => _core = new VisibilityController(stateDirectory, FlagFileName, new DesktopIconTarget());

    public bool DesiredVisible => _core.DesiredVisible;
    internal void HideAtStartup() => _core.HideAtStartup();
    internal void CancelStartupHide() => _core.CancelStartupHide();
    public bool SetVisible(bool visible, out string error) => _core.SetVisible(visible, out error);
    public void SyncToDesired() => _core.SyncToDesired();
    public void RestoreOnExit() => _core.RestoreOnExit();
    public static void RecoverStaleState(string stateDirectory)
        => VisibilityController.RecoverStaleState(stateDirectory, FlagFileName, new DesktopIconTarget());
}

/// <summary>任务栏可见性控制器（c11），固定「任务栏」目标与独立标记文件名。</summary>
public class TaskbarVisibilityController
{
    internal const string FlagFileName = "taskbar-hidden.flag";
    private readonly VisibilityController _core;

    public TaskbarVisibilityController(string stateDirectory) : this(stateDirectory, null) { }

    internal TaskbarVisibilityController(string stateDirectory, Action? beforeHide)
        => _core = new VisibilityController(stateDirectory, FlagFileName, new TaskbarTarget(stateDirectory) { BeforeHide = beforeHide });

    public bool DesiredVisible => _core.DesiredVisible;
    internal void HideAtStartup() => _core.HideAtStartup();
    internal void CancelStartupHide() => _core.CancelStartupHide();
    public bool SetVisible(bool visible, out string error) => _core.SetVisible(visible, out error);
    public void SyncToDesired() => _core.SyncToDesired();
    public void RestoreOnExit() => _core.RestoreOnExit();
    public static void RecoverStaleState(string stateDirectory)
        => VisibilityController.RecoverStaleState(stateDirectory, FlagFileName, new TaskbarTarget(stateDirectory));
}

internal static class LogonSession
{
    // WTSSessionInfo 返回的 WTSINFOW 尾部依次为 LogonTime 和 CurrentTime，仅用于区分崩溃重启与重新登录。
    internal static DateTime? StartUtc()
    {
        const int currentSession = -1, sessionInfo = 24;
        if (!WTSQuerySessionInformationW(IntPtr.Zero, currentSession, sessionInfo, out var info, out int size))
            return null;
        try
        {
            if (info == IntPtr.Zero || size != 216) return null;
            long stamp = Marshal.ReadInt64(info, size - 16);
            if (stamp <= 0 || stamp > DateTime.UtcNow.ToFileTimeUtc()) return null;
            return DateTime.FromFileTimeUtc(stamp);
        }
        finally { WTSFreeMemory(info); }
    }

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern bool WTSQuerySessionInformationW(IntPtr server, int session, int type, out IntPtr data, out int size);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
}
