using System;
using System.IO;
using System.Text;

namespace TuckDock.Services;

/// <summary>
/// 应用偏好存于配置目录的 settings.txt，沿用 <c>key=value</c> 格式。
/// </summary>
public class AppSettings
{
    private const string FileName = "settings.txt";

    private readonly string _path;

    public AppSettings(string dataDirectory)
    {
        _path = Path.Combine(dataDirectory, FileName);
    }

    /// <summary>开机自启（默认关闭，由用户在设置里主动开启）。</summary>
    public bool AutoStart { get; set; }

    /// <summary>界面语言：zh-CN / en-US。</summary>
    public string Language { get; set; } = "zh-CN";

    /// <summary>Dock 自动隐藏（默认开启）。</summary>
    public bool AutoHide { get; set; } = true;
    internal bool SmartHide { get; set; } = true;

    public bool ShowDesktopToggle { get; set; }
    public bool ShowTaskbarToggle { get; set; }
    internal bool OfferLayout { get; private set; }

    internal void ChooseLayout(bool recommended)
    {
        OfferLayout = false;
        if (!recommended) return;
        ShowDesktopToggle = ShowTaskbarToggle = false;
        SmartHide = AutoHide = true;
        StatusAutoHide = false;
        StatusMode = 0;
        Size = 44;
        ResetAppearance();
    }
    public bool RememberVisibility { get; set; } = true;
    public bool HideDesktop { get; set; }
    public bool HideTaskbar { get; set; }
    public bool Collect { get; set; }
    /// <summary>桌面自动收录：桌面新增/创建的文件、文件夹、快捷方式自动进入应用中心和主栏文件夹。</summary>
    public bool WatchDesktop { get; set; }
    /// <summary>桌面自动收录使用的主栏文件夹名（顶层文件夹组）。</summary>
    internal string WatchFolder { get; set; } = "桌面新增";
    public bool Status { get; set; } = true;
    public bool Running { get; set; } = true;
    internal bool AutoOverflow { get; set; } = true;
    internal bool ListOnly { get; set; }
    internal int WidthPercent { get; set; } = 100;
    internal int MinimumSize { get; set; } = 36;
    private readonly System.Collections.Generic.Dictionary<string, LaunchMode> _launchModes =
        new(StringComparer.OrdinalIgnoreCase);
    internal LaunchMode ModeFor(string key) => _launchModes.TryGetValue(key, out var mode) ? mode : LaunchMode.Smart;

    internal void SetLaunchMode(string key, LaunchMode mode)
    {
        if (mode == LaunchMode.Smart) _launchModes.Remove(key);
        else _launchModes[key] = mode;
    }
    public bool Glass { get; set; } = true;
    /// <summary>覆盖在应用窗口上方时自动显示高辨识度磨砂胶囊底板（默认关闭，交由用户按需开启）。</summary>
    public bool WindowBackdrop { get; set; }
    public bool Search { get; set; } = true;
    public bool Start { get; set; } = true;
    public bool StatusAutoHide { get; set; }
    /// <summary>0 仅正式版；1 预览版及正式版（默认）。</summary>
    internal int UpdateChannel { get; set; } = 1;
    internal long LastUpdateCheckUtc { get; set; }
    public string Tint { get; set; } = "#E3EFFF";
    internal bool FollowTheme { get; set; } = true;
    public int Alpha { get; set; } = 62;
    public int Size { get; set; } = 44;
    public int Gap { get; set; } = 8;
    public int Delay { get; set; } = 60;
    public int Radius { get; set; } = 22;

    internal void ResetAppearance()
    {
        FollowTheme = Glass = true;
        WindowBackdrop = false;
        Tint = "#E3EFFF";
        Alpha = 62;
        Radius = 22;
    }

    /// <summary>
    /// 计算当前实际生效的底板不透明度、毛玻璃与是否启用覆盖窗口胶囊增强。
    /// 关闭开关或位于纯桌面时，完全保持用户原有设置。
    /// </summary>
    internal static (int Alpha, bool Glass, bool Enhanced) ResolveBackdrop(
        int userAlpha, bool userGlass, bool windowBackdrop, bool overWindow)
    {
        if (!windowBackdrop || !overWindow) return (userAlpha, userGlass, false);
        return (Math.Max(userAlpha, 78), true, true);
    }
    public int Zoom { get; set; } = 125;

    internal bool Motion { get; set; } = true;
    internal int HoverStyle { get; set; } = 1;
    internal int Influence { get; set; } = 35;
    internal bool Hover { get; set; } = true;
    internal bool FolderHover { get; set; } = true;
    internal int Lift { get; set; } = 6;
    internal int HoverMs { get; set; } = 160;

    internal int IdleMs { get; set; } = 1500;
    /// <summary>纯桌面无窗口时的慢收等待时间（毫秒，默认 6 秒）。</summary>
    internal int DesktopIdleMs { get; set; } = 6000;
    internal int EdgeMs { get; set; } = 150;
    internal int EdgePixels { get; set; } = 2;
    internal bool KeepDesktop { get; set; } = true;
    internal bool DodgeMaximized { get; set; } = true;
    internal bool DodgeWindows { get; set; } = true;
    internal bool BlockFullScreen { get; set; } = true;
    internal bool KeepHover { get; set; } = true;
    internal bool KeepFolder { get; set; } = true;
    internal bool KeepDrag { get; set; } = true;
    internal int StatusMode { get; set; } = 0;
    /// <summary>状态区风格：0 右下角悬浮（默认）；1 顶部状态栏。</summary>
    internal int StatusStyle { get; set; } = 0;

    internal int Direction { get; set; } = 2;
    internal int RevealEffect { get; set; } = 0;
    internal int HideEffect { get; set; } = 0;
    internal int Speed { get; set; } = 100;
    internal int Bounce { get; set; } = 10;
    internal int Stagger { get; set; } = 35;

    internal void ResetMotion()
    {
        Motion = Hover = FolderHover = true;
        Direction = 2;
        Speed = 100;
        RevealEffect = HideEffect = 0;
        Bounce = 10;
        Stagger = 35;
        Zoom = 125;
        Lift = 6;
        HoverMs = 160;
        HoverStyle = 1;
        Influence = 35;
    }

    // S3 档位换算（纯函数）：0=快/灵敏, 1=适中(默认), 2=慢/不易误触, 3=自定义（保留用户手动数值不被改写）。
    internal static int HideSpeedTier(int idleMs) => idleMs switch { 800 => 0, 1500 => 1, 3000 => 2, _ => 3 };
    internal static int HideSpeedMs(int tier, int current) => tier switch { 0 => 800, 1 => 1500, 2 => 3000, _ => current };

    internal static int DesktopSpeedTier(int desktopIdleMs) => desktopIdleMs switch { 3000 => 0, 6000 => 1, 12000 => 2, _ => 3 };
    internal static int DesktopSpeedMs(int tier, int current) => tier switch { 0 => 3000, 1 => 6000, 2 => 12000, _ => current };

    internal static int RevealSensitivityTier(int edgeMs, int edgePixels) => (edgeMs, edgePixels) switch
    {
        (60, 4) => 0,
        (150, 2) => 1,
        (300, 1) => 2,
        _ => 3,
    };

    internal static (int EdgeMs, int EdgePixels) RevealSensitivityValues(int tier, int curMs, int curPx) => tier switch
    {
        0 => (60, 4),
        1 => (150, 2),
        2 => (300, 1),
        _ => (curMs, curPx),
    };

    public string FilePath => _path;

    internal enum RecoveryKind { None, Partial, Backup, Defaults }
    internal RecoveryKind Recovery { get; private set; }
    internal bool ReadBlocked { get; private set; }

    /// <summary>读取设置。缺失或损坏时优先尝试备份，恢复期间不自动隐藏系统界面。</summary>
    public void Load()
    {
        Recovery = RecoveryKind.None;
        ReadBlocked = false;
        SaveError = null;
        if (TryRead(_path, out bool missing, out bool partial))
        {
            if (!partial) return;
            Recovery = RecoveryKind.Partial;
        }
        else if (TryRead(_path + ".bak", out bool backupMissing, out _))
            Recovery = RecoveryKind.Backup;
        else if (missing && backupMissing) return;
        else Recovery = RecoveryKind.Defaults;

        HideDesktop = HideTaskbar = false;
        LogService.Warn("设置读取异常，恢复方式：" + Recovery);
    }

    private bool TryRead(string path, out bool missing, out bool partial)
    {
        missing = partial = false;
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)).TrimStart('\uFEFF');
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            missing = true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or DecoderFallbackException)
        {
            // 被占用与文件损坏不同，不能用旧备份覆盖暂时无法读取的主文件。
            if (ex is not DecoderFallbackException) ReadBlocked = true;
            LogService.Warn("读取设置失败：" + ex.Message);
            return false;
        }
        if (text.IndexOf('\0') >= 0) return false;
        // 新格式用首尾标记识别写入截断。早期版本只有普通键值行。
        if (text.StartsWith("SettingsVersion=", StringComparison.Ordinal) &&
            !text.TrimEnd().EndsWith("\nSettingsEnd=1", StringComparison.Ordinal)) return false;

        bool hasTime = false, hasStatusMode = false, hasValidEntry = false, hasInvalidEntry = false;
        int Limit(int value, int min, int max)
        {
            if (value < min || value > max) hasInvalidEntry = true;
            return Math.Max(min, Math.Min(max, value));
        }
        OfferLayout = true;
        FollowTheme = SmartHide = false;
        _launchModes.Clear();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line is "" or "SettingsVersion=1" or "SettingsEnd=1" || line.StartsWith("#")) continue;
            int split = line.IndexOf('=');
            if (split <= 0) { hasInvalidEntry = true; continue; }
            string key = line.Substring(0, split).Trim();
            string value = line.Substring(split + 1).Trim();
            bool flag = value is "0" or "1";
            switch (key)
            {
                case "LayoutReviewed" when flag: OfferLayout = value != "1"; break;
                case "SmartHide" when flag: SmartHide = value == "1"; break;
                case "FollowTheme" when flag: FollowTheme = value == "1"; break;
                case "Motion" when flag: Motion = value == "1"; break;
                case "HoverStyle" when int.TryParse(value, out int style): HoverStyle = Limit(style, 0, 2); break;
                case "Influence" when int.TryParse(value, out int power): Influence = Limit(power, 0, 100); break;
                case "Hover" when flag: Hover = value == "1"; break;
                case "FolderHover" when flag: FolderHover = value == "1"; break;
                case "Lift" when int.TryParse(value, out int nLift): Lift = Limit(nLift, 0, 16); break;
                case "HoverMs" when int.TryParse(value, out int nHoverMs): HoverMs = Limit(nHoverMs, 60, 400); break;
                case "IdleMs" when int.TryParse(value, out int nIdleMs): hasTime = true; IdleMs = Limit(nIdleMs, 200, 180000); break;
                case "DesktopIdleMs" when int.TryParse(value, out int nDeskIdleMs): DesktopIdleMs = Limit(nDeskIdleMs, 1000, 180000); break;
                case "EdgeMs" when int.TryParse(value, out int nEdgeMs): EdgeMs = Limit(nEdgeMs, 0, 1000); break;
                case "EdgePixels" when int.TryParse(value, out int nEdgePixels): EdgePixels = Limit(nEdgePixels, 1, 15); break;
                case "KeepDesktop" when flag: KeepDesktop = value == "1"; break;
                case "DodgeMaximized" when flag: DodgeMaximized = value == "1"; break;
                case "DodgeWindows" when flag: DodgeWindows = value == "1"; break;
                case "BlockFullScreen" when flag: BlockFullScreen = value == "1"; break;
                case "KeepHover" when flag: KeepHover = value == "1"; break;
                case "KeepFolder" when flag: KeepFolder = value == "1"; break;
                case "KeepDrag" when flag: KeepDrag = value == "1"; break;
                case "StatusMode" when int.TryParse(value, out int nStatusMode): hasStatusMode = true; StatusMode = Limit(nStatusMode, 0, 2); break;
                case "StatusStyle" when int.TryParse(value, out int nStatusStyle): StatusStyle = Limit(nStatusStyle, 0, 1); break;
                case "Direction" when int.TryParse(value, out int nDirection): Direction = Limit(nDirection, 0, 2); break;
                case "RevealEffect" when int.TryParse(value, out int nRevealEffect): RevealEffect = Limit(nRevealEffect, 0, 3); break;
                case "HideEffect" when int.TryParse(value, out int nHideEffect): HideEffect = Limit(nHideEffect, 0, 3); break;
                case "Speed" when int.TryParse(value, out int nSpeed): Speed = Limit(nSpeed, 50, 200); break;
                case "Bounce" when int.TryParse(value, out int nBounce): Bounce = Limit(nBounce, 0, 16); break;
                case "Stagger" when int.TryParse(value, out int nStagger): Stagger = Limit(nStagger, 0, 90); break;
                case "Tint" when System.Text.RegularExpressions.Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$"):
                    Tint = value;
                    break;
                case "ShowDesktopToggle" when flag: ShowDesktopToggle = value == "1"; break;
                case "ShowTaskbarToggle" when flag: ShowTaskbarToggle = value == "1"; break;
                case "RememberVisibility" when flag: RememberVisibility = value == "1"; break;
                case "HideDesktop" when flag: HideDesktop = value == "1"; break;
                case "HideTaskbar" when flag: HideTaskbar = value == "1"; break;
                case "Collect" when flag: Collect = value == "1"; break;
                case "WatchDesktop" when flag: WatchDesktop = value == "1"; break;
                case "WatchFolder":
                    if (value.Length is > 0 and <= 40 && value.IndexOf('\t') < 0) WatchFolder = value;
                    else hasInvalidEntry = true;
                    break;
                case "Status" when flag: Status = value == "1"; break;
                case "LaunchMode":
                    int bar = value.IndexOf('|');
                    if (bar > 0 && bar + 1 < value.Length && Enum.TryParse(value.Substring(0, bar), out LaunchMode mode)
                        && Enum.IsDefined(typeof(LaunchMode), mode))
                        SetLaunchMode(value.Substring(bar + 1), mode);
                    else { hasInvalidEntry = true; continue; }
                    break;
                case "Running" when flag: Running = value == "1"; break;
                case "AutoOverflow" when flag: AutoOverflow = value != "0"; break;
                case "ListOnly" when flag: ListOnly = value == "1"; break;
                case "UpdateMode": break; // 旧版键，手动更新后忽略
                case "UpdateChannel" when int.TryParse(value, out int nUpdateChannel): UpdateChannel = Limit(nUpdateChannel, 0, 1); break;
                case "LastUpdateCheckUtc" when long.TryParse(value, out long nCheck): LastUpdateCheckUtc = nCheck; break;
                case "UpdateFailedVersion": break; // 旧版键，忽略
                case "WidthPercent" when int.TryParse(value, out int width): WidthPercent = Limit(width, 30, 100); break;
                case "MinimumSize" when int.TryParse(value, out int minimum): MinimumSize = Limit(minimum, 36, 68); break;
                case "Glass" when flag: Glass = value == "1"; break;
                case "WindowBackdrop" when flag: WindowBackdrop = value == "1"; break;
                case "Search" when flag: Search = value == "1"; break;
                case "Start" when flag: Start = value == "1"; break;
                case "StatusAutoHide" when flag: StatusAutoHide = value == "1"; break;
                case "Alpha" when int.TryParse(value, out int vAlpha): Alpha = Limit(vAlpha, 0, 100); break;
                case "Size" when int.TryParse(value, out int vSize): Size = Limit(vSize, 36, 68); break;
                case "Gap" when int.TryParse(value, out int vGap): Gap = Limit(vGap, 2, 18); break;
                case "Delay" when int.TryParse(value, out int vDelay): Delay = Limit(vDelay, 2, 180); break;
                case "Radius" when int.TryParse(value, out int vRadius): Radius = Limit(vRadius, 0, 36); break;
                case "Zoom" when int.TryParse(value, out int vZoom): Zoom = Limit(vZoom, 100, 150); break;
                case "AutoStart" when flag || bool.TryParse(value, out _):
                    AutoStart = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                    break;
                case "Language" when value is "zh-CN" or "en-US":
                    Language = value;
                    break;
                case "AutoHide" when flag || bool.TryParse(value, out _):
                    AutoHide = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                    break;
                default: hasInvalidEntry = true; continue;
            }
            hasValidEntry = true;
        }
        if (!hasValidEntry)
        {
            OfferLayout = false;
            FollowTheme = SmartHide = true;
            return false;
        }
        partial = hasInvalidEntry;
        if (!hasTime) IdleMs = SmartHide ? 1500 : Delay * 1000;
        if (!hasStatusMode) StatusMode = StatusAutoHide ? 1 : AutoHide && !SmartHide ? 2 : 0;
        return true;
    }

    internal void SetRememberVisibility(bool remember, bool desktopHidden, bool taskbarHidden)
    {
        RememberVisibility = remember;
        HideDesktop = remember && desktopHidden;
        HideTaskbar = remember && taskbarHidden;
    }

    internal string? SaveError { get; private set; }

    /// <summary>一次替换全部设置。失败时保留本次修改供界面重试。</summary>
    public void Save() => SaveCore(false);

    // 只有用户点重试才允许替换启动时无法读取的文件，原文件另存，既有备份不动。
    internal void RetrySave() => SaveCore(true);

    private void SaveCore(bool retry)
    {
        string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? ".");

            if (ReadBlocked)
            {
                if (!retry) throw new IOException(Language == "en-US"
                    ? "Original settings unavailable. Check file access and retry in Settings."
                    : "启动时无法读取原设置，请检查文件权限或占用后在设置中重试。");
                foreach (var path in new[] { _path, _path + ".bak" })
                    if (File.Exists(path)) File.OpenRead(path).Dispose();
            }
            var sb = new StringBuilder();
            sb.AppendLine("SettingsVersion=1");
            sb.AppendLine("AutoStart=" + (AutoStart ? "1" : "0"));
            sb.AppendLine("Language=" + Language);
            sb.AppendLine("LayoutReviewed=" + (OfferLayout ? "0" : "1"));
            sb.AppendLine("AutoHide=" + (AutoHide ? "1" : "0"));
            sb.AppendLine("SmartHide=" + (SmartHide ? "1" : "0"));

            sb.AppendLine("ShowDesktopToggle=" + (ShowDesktopToggle ? "1" : "0"));
            sb.AppendLine("ShowTaskbarToggle=" + (ShowTaskbarToggle ? "1" : "0"));
            sb.AppendLine("RememberVisibility=" + (RememberVisibility ? "1" : "0"));
            sb.AppendLine("HideDesktop=" + (HideDesktop ? "1" : "0"));
            sb.AppendLine("HideTaskbar=" + (HideTaskbar ? "1" : "0"));
            sb.AppendLine("Collect=" + (Collect ? "1" : "0"));
            sb.AppendLine("WatchDesktop=" + (WatchDesktop ? "1" : "0"));
            sb.AppendLine("WatchFolder=" + (string.IsNullOrWhiteSpace(WatchFolder) ? "桌面新增" : WatchFolder));
            sb.AppendLine("Status=" + (Status ? "1" : "0"));
            sb.AppendLine("Running=" + (Running ? "1" : "0"));
            sb.AppendLine("AutoOverflow=" + (AutoOverflow ? "1" : "0"));
            sb.AppendLine("ListOnly=" + (ListOnly ? "1" : "0"));
            sb.AppendLine("UpdateChannel=" + UpdateChannel);
            sb.AppendLine("LastUpdateCheckUtc=" + LastUpdateCheckUtc);
            sb.AppendLine("WidthPercent=" + WidthPercent);
            sb.AppendLine("MinimumSize=" + MinimumSize);
            foreach (var entry in _launchModes)
                sb.AppendLine($"LaunchMode={entry.Value}|{entry.Key}");
            sb.AppendLine("Glass=" + (Glass ? "1" : "0"));
            sb.AppendLine("WindowBackdrop=" + (WindowBackdrop ? "1" : "0"));
            sb.AppendLine("Search=" + (Search ? "1" : "0"));
            sb.AppendLine("Start=" + (Start ? "1" : "0"));
            sb.AppendLine("StatusAutoHide=" + (StatusMode == 1 ? "1" : "0"));
            sb.AppendLine("Alpha=" + Alpha);
            sb.AppendLine("Size=" + Size);
            sb.AppendLine("Gap=" + Gap);
            sb.AppendLine("Delay=" + Delay);
            sb.AppendLine("Radius=" + Radius);
            sb.AppendLine("Zoom=" + Zoom);
            sb.AppendLine("FollowTheme=" + (FollowTheme ? "1" : "0"));
            sb.AppendLine("Motion=" + (Motion ? "1" : "0"));
            sb.AppendLine("HoverStyle=" + HoverStyle);
            sb.AppendLine("Influence=" + Influence);
            sb.AppendLine("Hover=" + (Hover ? "1" : "0"));
            sb.AppendLine("FolderHover=" + (FolderHover ? "1" : "0"));
            sb.AppendLine("Lift=" + Lift);
            sb.AppendLine("HoverMs=" + HoverMs);
            sb.AppendLine("IdleMs=" + IdleMs);
            sb.AppendLine("DesktopIdleMs=" + DesktopIdleMs);
            sb.AppendLine("EdgeMs=" + EdgeMs);
            sb.AppendLine("EdgePixels=" + EdgePixels);
            sb.AppendLine("KeepDesktop=" + (KeepDesktop ? "1" : "0"));
            sb.AppendLine("DodgeMaximized=" + (DodgeMaximized ? "1" : "0"));
            sb.AppendLine("DodgeWindows=" + (DodgeWindows ? "1" : "0"));
            sb.AppendLine("BlockFullScreen=" + (BlockFullScreen ? "1" : "0"));
            sb.AppendLine("KeepHover=" + (KeepHover ? "1" : "0"));
            sb.AppendLine("KeepFolder=" + (KeepFolder ? "1" : "0"));
            sb.AppendLine("KeepDrag=" + (KeepDrag ? "1" : "0"));
            sb.AppendLine("StatusMode=" + StatusMode);
            sb.AppendLine("StatusStyle=" + StatusStyle);
            sb.AppendLine("Direction=" + Direction);
            sb.AppendLine("RevealEffect=" + RevealEffect);
            sb.AppendLine("HideEffect=" + HideEffect);
            sb.AppendLine("Speed=" + Speed);
            sb.AppendLine("Bounce=" + Bounce);
            sb.AppendLine("Stagger=" + Stagger);
            sb.AppendLine("Tint=" + Tint);
            sb.AppendLine("SettingsEnd=1");
            File.WriteAllText(temp, sb.ToString(), Encoding.UTF8);
            string? backup = ReadBlocked ? _path + "." + Guid.NewGuid().ToString("N") + ".original"
                : Recovery == RecoveryKind.None ? _path + ".bak" : null;
            if (File.Exists(_path)) File.Replace(temp, _path, backup);
            else File.Move(temp, _path);
            ReadBlocked = false;
            Recovery = RecoveryKind.None;
            SaveError = null;
        }
        catch (Exception ex)
        {
            SaveError = ex.Message;
            LogService.Error("保存设置失败", ex);
            try { File.Delete(temp); }
            catch (Exception cleanup) { LogService.Warn("未能清理设置临时文件：" + cleanup.Message); }
        }
    }
}
