using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace TuckDock.Services;

/// <summary>
/// 应用偏好存于配置目录的 settings.txt，沿用 <c>key=value</c> 格式。
/// </summary>
public class AppSettings
{
    private const string FileName = "settings.txt";
    private readonly string _path;
    private readonly Dictionary<string, LaunchMode> _launchModes = new(StringComparer.OrdinalIgnoreCase);

    public AppSettings(string dataDirectory) => _path = Path.Combine(dataDirectory, FileName);

    // ---- 偏好属性（默认值即新用户推荐配置）----
    public bool AutoStart { get; set; }
    public string Language { get; set; } = "zh-CN";
    public bool AutoHide { get; set; } = true;
    internal bool SmartHide { get; set; } = true;
    public bool ShowDesktopToggle { get; set; }
    public bool ShowTaskbarToggle { get; set; }
    internal bool OfferLayout { get; private set; }
    public bool RememberVisibility { get; set; } = true;
    public bool HideDesktop { get; set; }
    public bool HideTaskbar { get; set; }
    public bool Collect { get; set; }
    public bool WatchDesktop { get; set; }
    internal string WatchFolder { get; set; } = "桌面新增";
    public bool Status { get; set; } = true;
    public bool Running { get; set; } = true;
    public bool MessageAlert { get; set; } = true;
    internal bool MessagePeek { get; set; } = true;
    internal bool MessageEdgeGlow { get; set; } = true;
    internal bool AutoOverflow { get; set; } = true;
    internal bool ListOnly { get; set; }
    internal int WidthPercent { get; set; } = 100;
    internal int MinimumSize { get; set; } = 36;
    public bool Glass { get; set; } = true;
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
    public int Zoom { get; set; } = 125;
    internal bool Motion { get; set; } = true;
    internal int HoverStyle { get; set; } = 1;
    internal int Influence { get; set; } = 35;
    internal bool Hover { get; set; } = true;
    internal bool FolderHover { get; set; } = true;
    internal int Lift { get; set; } = 6;
    internal int HoverMs { get; set; } = 160;
    internal int IdleMs { get; set; } = 1500;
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
    internal int Direction { get; set; } = 2;
    internal int RevealEffect { get; set; } = 0;
    internal int HideEffect { get; set; } = 0;
    internal int Speed { get; set; } = 100;
    internal int Bounce { get; set; } = 10;
    internal int Stagger { get; set; } = 35;

    public string FilePath => _path;
    internal enum RecoveryKind { None, Partial, Backup, Defaults }
    internal RecoveryKind Recovery { get; private set; }
    internal bool ReadBlocked { get; private set; }
    internal string? SaveError { get; private set; }

    internal LaunchMode ModeFor(string key) => _launchModes.TryGetValue(key, out var mode) ? mode : LaunchMode.Smart;

    internal void SetLaunchMode(string key, LaunchMode mode)
    {
        if (mode == LaunchMode.Smart) _launchModes.Remove(key);
        else _launchModes[key] = mode;
    }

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

    internal void ResetAppearance()
    {
        FollowTheme = Glass = true;
        WindowBackdrop = false;
        Tint = "#E3EFFF";
        Alpha = 62;
        Radius = 22;
    }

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

    internal void SetRememberVisibility(bool remember, bool desktopHidden, bool taskbarHidden)
    {
        RememberVisibility = remember;
        HideDesktop = remember && desktopHidden;
        HideTaskbar = remember && taskbarHidden;
    }

    /// <summary>计算当前实际生效的底板不透明度、毛玻璃与是否启用覆盖窗口胶囊增强。</summary>
    internal static (int Alpha, bool Glass, bool Enhanced) ResolveBackdrop(
        int userAlpha, bool userGlass, bool windowBackdrop, bool overWindow)
        => !windowBackdrop || !overWindow ? (userAlpha, userGlass, false) : (Math.Max(userAlpha, 78), true, true);

    // S3 档位换算（纯函数）：0=快/灵敏, 1=适中(默认), 2=慢/不易误触, 3=自定义。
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

    // ---- 表驱动配置读写定义（单一事实源，避免增改配置项时三处手写重复）----
    private sealed class BoolSpec(string key, Func<AppSettings, bool> get, Action<AppSettings, bool> set, bool allowWords = false)
    {
        internal readonly string Key = key;
        internal readonly Func<AppSettings, bool> Get = get;
        internal readonly Action<AppSettings, bool> Set = set;
        internal readonly bool AllowWords = allowWords;
    }

    private sealed class IntSpec(string key, int min, int max, Func<AppSettings, int> get, Action<AppSettings, int> set)
    {
        internal readonly string Key = key;
        internal readonly int Min = min, Max = max;
        internal readonly Func<AppSettings, int> Get = get;
        internal readonly Action<AppSettings, int> Set = set;
    }

    private static readonly BoolSpec[] BoolSpecs =
    {
        new("AutoStart", s => s.AutoStart, (s, v) => s.AutoStart = v, allowWords: true),
        new("LayoutReviewed", s => !s.OfferLayout, (s, v) => s.OfferLayout = !v),
        new("AutoHide", s => s.AutoHide, (s, v) => s.AutoHide = v, allowWords: true),
        new("SmartHide", s => s.SmartHide, (s, v) => s.SmartHide = v),
        new("ShowDesktopToggle", s => s.ShowDesktopToggle, (s, v) => s.ShowDesktopToggle = v),
        new("ShowTaskbarToggle", s => s.ShowTaskbarToggle, (s, v) => s.ShowTaskbarToggle = v),
        new("RememberVisibility", s => s.RememberVisibility, (s, v) => s.RememberVisibility = v),
        new("HideDesktop", s => s.HideDesktop, (s, v) => s.HideDesktop = v),
        new("HideTaskbar", s => s.HideTaskbar, (s, v) => s.HideTaskbar = v),
        new("Collect", s => s.Collect, (s, v) => s.Collect = v),
        new("WatchDesktop", s => s.WatchDesktop, (s, v) => s.WatchDesktop = v),
        new("Status", s => s.Status, (s, v) => s.Status = v),
        new("Running", s => s.Running, (s, v) => s.Running = v),
        new("MessageAlert", s => s.MessageAlert, (s, v) => s.MessageAlert = v),
        new("MessagePeek", s => s.MessagePeek, (s, v) => s.MessagePeek = v),
        new("MessageEdgeGlow", s => s.MessageEdgeGlow, (s, v) => s.MessageEdgeGlow = v),
        new("AutoOverflow", s => s.AutoOverflow, (s, v) => s.AutoOverflow = v),
        new("ListOnly", s => s.ListOnly, (s, v) => s.ListOnly = v),
        new("Glass", s => s.Glass, (s, v) => s.Glass = v),
        new("WindowBackdrop", s => s.WindowBackdrop, (s, v) => s.WindowBackdrop = v),
        new("Search", s => s.Search, (s, v) => s.Search = v),
        new("Start", s => s.Start, (s, v) => s.Start = v),
        new("StatusAutoHide", s => s.StatusMode == 1, (s, v) => s.StatusAutoHide = v),
        new("FollowTheme", s => s.FollowTheme, (s, v) => s.FollowTheme = v),
        new("Motion", s => s.Motion, (s, v) => s.Motion = v),
        new("Hover", s => s.Hover, (s, v) => s.Hover = v),
        new("FolderHover", s => s.FolderHover, (s, v) => s.FolderHover = v),
        new("KeepDesktop", s => s.KeepDesktop, (s, v) => s.KeepDesktop = v),
        new("DodgeMaximized", s => s.DodgeMaximized, (s, v) => s.DodgeMaximized = v),
        new("DodgeWindows", s => s.DodgeWindows, (s, v) => s.DodgeWindows = v),
        new("BlockFullScreen", s => s.BlockFullScreen, (s, v) => s.BlockFullScreen = v),
        new("KeepHover", s => s.KeepHover, (s, v) => s.KeepHover = v),
        new("KeepFolder", s => s.KeepFolder, (s, v) => s.KeepFolder = v),
        new("KeepDrag", s => s.KeepDrag, (s, v) => s.KeepDrag = v),
    };

    private static readonly IntSpec[] IntSpecs =
    {
        new("UpdateChannel", 0, 1, s => s.UpdateChannel, (s, v) => s.UpdateChannel = v),
        new("WidthPercent", 30, 100, s => s.WidthPercent, (s, v) => s.WidthPercent = v),
        new("MinimumSize", 36, 68, s => s.MinimumSize, (s, v) => s.MinimumSize = v),
        new("Alpha", 0, 100, s => s.Alpha, (s, v) => s.Alpha = v),
        new("Size", 36, 68, s => s.Size, (s, v) => s.Size = v),
        new("Gap", 2, 18, s => s.Gap, (s, v) => s.Gap = v),
        new("Delay", 2, 180, s => s.Delay, (s, v) => s.Delay = v),
        new("Radius", 0, 36, s => s.Radius, (s, v) => s.Radius = v),
        new("Zoom", 100, 150, s => s.Zoom, (s, v) => s.Zoom = v),
        new("HoverStyle", 0, 2, s => s.HoverStyle, (s, v) => s.HoverStyle = v),
        new("Influence", 0, 100, s => s.Influence, (s, v) => s.Influence = v),
        new("Lift", 0, 16, s => s.Lift, (s, v) => s.Lift = v),
        new("HoverMs", 60, 400, s => s.HoverMs, (s, v) => s.HoverMs = v),
        new("IdleMs", 200, 180000, s => s.IdleMs, (s, v) => s.IdleMs = v),
        new("DesktopIdleMs", 1000, 180000, s => s.DesktopIdleMs, (s, v) => s.DesktopIdleMs = v),
        new("EdgeMs", 0, 1000, s => s.EdgeMs, (s, v) => s.EdgeMs = v),
        new("EdgePixels", 1, 15, s => s.EdgePixels, (s, v) => s.EdgePixels = v),
        new("StatusMode", 0, 2, s => s.StatusMode, (s, v) => s.StatusMode = v),
        new("Direction", 0, 2, s => s.Direction, (s, v) => s.Direction = v),
        new("RevealEffect", 0, 3, s => s.RevealEffect, (s, v) => s.RevealEffect = v),
        new("HideEffect", 0, 3, s => s.HideEffect, (s, v) => s.HideEffect = v),
        new("Speed", 50, 200, s => s.Speed, (s, v) => s.Speed = v),
        new("Bounce", 0, 16, s => s.Bounce, (s, v) => s.Bounce = v),
        new("Stagger", 0, 90, s => s.Stagger, (s, v) => s.Stagger = v),
    };

    private static readonly Dictionary<string, BoolSpec> BoolByKey = BuildMap(BoolSpecs, s => s.Key);
    private static readonly Dictionary<string, IntSpec> IntByKey = BuildMap(IntSpecs, s => s.Key);

    private static Dictionary<string, T> BuildMap<T>(T[] items, Func<T, string> keyOf)
    {
        var map = new Dictionary<string, T>(items.Length, StringComparer.Ordinal);
        foreach (var item in items) map[keyOf(item)] = item;
        return map;
    }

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
            if (ex is not DecoderFallbackException) ReadBlocked = true;
            LogService.Warn("读取设置失败：" + ex.Message);
            return false;
        }
        if (text.IndexOf('\0') >= 0) return false;
        if (text.StartsWith("SettingsVersion=", StringComparison.Ordinal) &&
            !text.TrimEnd().EndsWith("\nSettingsEnd=1", StringComparison.Ordinal)) return false;

        bool hasTime = false, hasStatusMode = false, hasValidEntry = false, hasInvalidEntry = false;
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

            if (BoolByKey.TryGetValue(key, out var bSpec))
            {
                bool flag = value is "0" or "1";
                if (!flag && !(bSpec.AllowWords && bool.TryParse(value, out _)))
                {
                    hasInvalidEntry = true;
                    continue;
                }
                bSpec.Set(this, value == "1" || (bSpec.AllowWords && value.Equals("true", StringComparison.OrdinalIgnoreCase)));
            }
            else if (IntByKey.TryGetValue(key, out var iSpec))
            {
                if (!int.TryParse(value, out int n)) { hasInvalidEntry = true; continue; }
                if (n < iSpec.Min || n > iSpec.Max) hasInvalidEntry = true;
                iSpec.Set(this, Math.Max(iSpec.Min, Math.Min(iSpec.Max, n)));
                if (key == "IdleMs") hasTime = true;
                else if (key == "StatusMode") hasStatusMode = true;
            }
            else if (key == "Tint" && Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$"))
                Tint = value;
            else if (key == "Language" && value is "zh-CN" or "en-US")
                Language = value;
            else if (key == "LastUpdateCheckUtc" && long.TryParse(value, out long nCheck))
                LastUpdateCheckUtc = nCheck;
            else if (key == "WatchFolder")
            {
                if (value.Length is > 0 and <= 40 && value.IndexOf('\t') < 0) WatchFolder = value;
                else hasInvalidEntry = true;
            }
            else if (key == "LaunchMode")
            {
                int bar = value.IndexOf('|');
                if (bar > 0 && bar + 1 < value.Length && Enum.TryParse(value.Substring(0, bar), out LaunchMode mode)
                    && Enum.IsDefined(typeof(LaunchMode), mode))
                    SetLaunchMode(value.Substring(bar + 1), mode);
                else { hasInvalidEntry = true; continue; }
            }
            else if (key is not ("UpdateMode" or "UpdateFailedVersion"))
            {
                hasInvalidEntry = true;
                continue;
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
            sb.AppendLine("Language=" + Language);
            sb.AppendLine("WatchFolder=" + (string.IsNullOrWhiteSpace(WatchFolder) ? "桌面新增" : WatchFolder));
            sb.AppendLine("LastUpdateCheckUtc=" + LastUpdateCheckUtc);
            sb.AppendLine("Tint=" + Tint);
            foreach (var spec in BoolSpecs)
                sb.AppendLine(spec.Key + "=" + (spec.Get(this) ? "1" : "0"));
            foreach (var spec in IntSpecs)
                sb.AppendLine(spec.Key + "=" + spec.Get(this));
            foreach (var entry in _launchModes)
                sb.AppendLine($"LaunchMode={entry.Value}|{entry.Key}");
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
