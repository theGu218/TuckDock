using System;
using System.Drawing.Drawing2D;
using System.Windows;
using TuckDock.Services;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace TuckDock.Views;

/// <summary>
/// 托盘与 Dock 共用同一套操作和设置。
/// </summary>
public class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly DockWindow _dock;
    private Drawing.Icon _currentIcon;
    private string? _updateTag;
    private bool _disposed;

    public TrayIcon(DockWindow dock)
    {
        _dock = dock;
        _currentIcon = CreateIcon(hasUpdate: false);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _currentIcon,
            Text = "TuckDock", // 托盘提示文字上限 63 字符
            Visible = true,
        };

        RebuildMenu();
        _notifyIcon.DoubleClick += OnToggleDock;

        // 同时打到 stderr：受限环境下日志目录不可写时，验证脚本仍能确认托盘创建成功。
        Console.Error.WriteLine("tray: created, item count=" + (_notifyIcon.ContextMenuStrip?.Items.Count ?? 0));
        LogService.Info("托盘图标已创建");
    }

    internal void NotifyRecovery(string message)
    {
        try { _notifyIcon.ShowBalloonTip(6000, "TuckDock", message, WinForms.ToolTipIcon.Warning); }
        catch (Exception ex) { LogService.Warn("无法显示恢复通知：" + ex.Message); }
    }

    internal void NotifyInfo(string message)
    {
        try { _notifyIcon.ShowBalloonTip(6000, "TuckDock", message, WinForms.ToolTipIcon.Info); }
        catch (Exception ex) { LogService.Warn("无法显示提示通知：" + ex.Message); }
    }

    /// <summary>同步新版本红点状态：有新版本时在托盘图标右上角绘制红点，并在右键菜单顶部显示入口。</summary>
    internal void SetUpdateAvailable(string? versionTag)
    {
        if (_disposed) return;
        string? normalized = string.IsNullOrWhiteSpace(versionTag) ? null : versionTag!.Trim();
        if (string.Equals(_updateTag, normalized, StringComparison.Ordinal)) return;
        _updateTag = normalized;
        try
        {
            var next = CreateIcon(hasUpdate: _updateTag != null);
            var prev = _currentIcon;
            _currentIcon = next;
            _notifyIcon.Icon = next;
            prev.Dispose();
            string tip = _updateTag == null
                ? "TuckDock"
                : Strings.L($"TuckDock（有新版本 {_updateTag}）", $"TuckDock (Update {_updateTag})");
            _notifyIcon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            RebuildMenu();
        }
        catch (Exception ex) { LogService.Warn("更新托盘红点失败：" + ex.Message); }
    }

    /// <summary>设置保存失败且设置窗口最小化/不在时提示；点击气泡打开设置重试。</summary>
    internal void NotifySaveFailure(string message)
    {
        try
        {
            _notifyIcon.BalloonTipClicked -= OnSaveFailureClicked;
            _notifyIcon.BalloonTipClicked += OnSaveFailureClicked;
            _notifyIcon.ShowBalloonTip(8000, "TuckDock", message, WinForms.ToolTipIcon.Warning);
        }
        catch (Exception ex)
        {
            LogService.Warn("无法显示保存失败通知：" + ex.Message);
            DockWindow.Warn(message);
        }
    }

    private void OnSaveFailureClicked(object? sender, EventArgs e) => _dock.OpenSettings();

    /// <summary>语言切换后重建菜单，让文案立即生效。</summary>
    public void RebuildMenu()
    {
        var old = _notifyIcon.ContextMenuStrip;

        var menu = new WinForms.ContextMenuStrip();
        if (_updateTag != null)
        {
            var updItem = new WinForms.ToolStripMenuItem(
                Strings.L($"● 发现新版本 {_updateTag}（点击更新）", $"● New version {_updateTag} (Update)"),
                null,
                (_, _) => _dock.OpenSettings(6));
            updItem.ForeColor = Drawing.Color.FromArgb(220, 38, 38);
            menu.Items.Add(updItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
        }
        menu.Items.Add(Strings.T("tray.showHide"), null, OnToggleDock);

        var autoHideItem = new WinForms.ToolStripMenuItem(Strings.T("tray.autohide"))
        {
            Checked = _dock.Settings.AutoHide,
            CheckOnClick = true,
        };
        autoHideItem.CheckedChanged += (_, _) =>
        {
            _dock.Settings.AutoHide = autoHideItem.Checked;
            _dock.SavePreferences(Strings.T("tray.autohide"));
            _dock.AutoHide.Suspended = false;
            _dock.RenderDock();
            if (!autoHideItem.Checked)
            {
                _dock.AutoHide.Expand();
            }
            LogService.Info("托盘：自动隐藏 " + (autoHideItem.Checked ? "开启" : "关闭"));
        };
        menu.Items.Add(autoHideItem);

        menu.Items.Add(Strings.T("tray.icons"), null, (_, _) => _dock.ToggleIcons());
        menu.Items.Add(Strings.T("tray.taskbar"), null, (_, _) => _dock.ToggleTaskbar());
        menu.Items.Add(Strings.L("恢复桌面与任务栏", "Restore desktop and taskbar"), null, (_, _) => _dock.Restore());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(Strings.T("tray.settings"), null, (_, _) => _dock.OpenSettings());

        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(Strings.T("tray.exit"), null, OnExit);

        _notifyIcon.ContextMenuStrip = menu;
        old?.Dispose();
    }

    private void OnToggleDock(object? sender, EventArgs e)
    {
        if (_dock.IsVisible)
        {
            // 任务栏不可用时必须保留触底恢复能力。
            _dock.AutoHide.Suspended = _dock.Taskbar.DesiredVisible && !_dock.AutoHide.Enabled;
            _dock.AutoHide.Collapse();
            LogService.Info("托盘：已隐藏 Dock");
        }
        else
        {
            _dock.AutoHide.Suspended = false;
            _dock.AutoHide.Expand();
            LogService.Info("托盘：已显示 Dock");
        }
    }

    private void OnExit(object? sender, EventArgs e)
    {
        LogService.Info("托盘：用户选择退出");

        // 统一走 Dock 的退出路径：先恢复桌面图标与任务栏，再关闭窗口并结束进程。
        _dock.ExitApplication();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _currentIcon.Dispose();
        }
        catch (Exception ex)
        {
            LogService.Warn("释放托盘图标失败：" + ex.Message);
        }
    }

    /// <summary>
    /// 程序内绘制托盘图标：深色圆角 Dock 面板 + 四个亮点；有新版本时右上角叠加小红点。
    /// 不依赖外部 .ico 文件，发布时不用额外带资源。
    /// </summary>
    private static Drawing.Icon CreateIcon(bool hasUpdate)
    {
        using var bitmap = new Drawing.Bitmap(32, 32);

        using (Drawing.Graphics g = Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);

            var panelRect = new Drawing.Rectangle(1, 8, 30, 16);
            using (var path = RoundedRectangle(panelRect, 6))
            using (var panelBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 28, 32, 42)))
            {
                g.FillPath(panelBrush, path);
            }

            using var dotBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 200, 220, 240));
            for (int i = 0; i < 4; i++)
            {
                g.FillEllipse(dotBrush, 5 + i * 6, 13, 5, 5);
            }

            if (hasUpdate)
            {
                using var ringBrush = new Drawing.SolidBrush(Drawing.Color.White);
                using var badgeBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 239, 68, 68));
                g.FillEllipse(ringBrush, 19, 1, 12, 12);
                g.FillEllipse(badgeBrush, 20.5f, 2.5f, 9f, 9f);
            }
        }

        IntPtr handle = bitmap.GetHicon();
        try
        {
            using Drawing.Icon temp = Drawing.Icon.FromHandle(handle);
            return (Drawing.Icon)temp.Clone(); // 克隆后与原句柄解耦
        }
        finally
        {
            NativeMethods.DestroyIcon(handle);
        }
    }

    private static Drawing.Drawing2D.GraphicsPath RoundedRectangle(Drawing.Rectangle rect, int radius)
    {
        var path = new Drawing.Drawing2D.GraphicsPath();
        int d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
