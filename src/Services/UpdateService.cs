using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace TuckDock.Services;

/// <summary>当前程序的分发形态。</summary>
public enum InstallKind
{
    Portable,
    Installer,
}

/// <summary>生成外部更新脚本所需的完整参数。</summary>
internal sealed class UpdatePlan
{
    internal InstallKind Kind;
    internal int ProcessId;
    internal string PackagePath = "";
    internal string TargetDir = "";
    internal string TargetExe = "";
    internal string WorkDir = "";
}

/// <summary>
/// 统一管理后台检查更新、下载进度、SHA-256 校验与无感应用更新（兼容安装版与便携版）。
/// 纯判定与脚本生成函数不依赖 UI，可直接由单元测试覆盖。
/// </summary>
internal sealed class UpdateService
{
    private const string UninstallSubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{9F3C2A41-6B7E-4D51-9A2E-6C0E1D7B4A10}_is1";
    private static readonly string[] PortableWhitelist = { "TuckDock.exe", "TuckDock.exe.config", "README.md", "LICENSE" };

    private CancellationTokenSource? _downloadCts;
    private string? _activeWorkDir;

    internal event Action? StateChanged;

    internal ReleaseInfo? Latest { get; private set; }
    internal bool HasUpdate => Latest != null;
    internal bool IsChecking { get; private set; }
    internal bool IsDownloading { get; private set; }
    internal bool IsApplying { get; private set; }
    internal int ProgressPercent { get; private set; }
    internal long DownloadedBytes { get; private set; }
    internal long TotalBytes { get; private set; }
    internal string? StatusText { get; private set; }
    internal string? ErrorText { get; private set; }

    internal void RaiseChanged() => StateChanged?.Invoke();

    /// <summary>检查当前通道是否存在新版本；静默模式不覆盖正常状态或弹窗报错。</summary>
    internal async Task<ReleaseInfo?> CheckAsync(AppSettings prefs, Action? savePrefs, bool silent)
    {
        if (IsChecking || IsDownloading || IsApplying) return Latest;
        IsChecking = true;
        if (!silent)
        {
            ErrorText = null;
            StatusText = Strings.L("正在检查更新…", "Checking for updates…");
        }
        RaiseChanged();

        try
        {
            var releases = await UpdateChecker.FetchAsync();
            if (releases == null)
            {
                if (!silent)
                {
                    ErrorText = Strings.L("检查失败，请检查网络后稍后重试。", "Update check failed. Check your network and try again.");
                    StatusText = null;
                }
                return Latest;
            }

            prefs.LastUpdateCheckUtc = DateTime.UtcNow.Ticks;
            savePrefs?.Invoke();

            Latest = UpdateChecker.SelectLatest(releases, prefs.UpdateChannel, UpdateChecker.CurrentVersion);
            ErrorText = null;
            StatusText = Latest == null
                ? Strings.L("当前已是最新版本。", "You are already on the latest version.")
                : Strings.L($"发现新版本 {Latest.Tag}，可一键更新。", $"New version {Latest.Tag} is available.");
            return Latest;
        }
        catch (Exception ex)
        {
            LogService.Warn("检查更新异常：" + ex.Message);
            if (!silent)
            {
                ErrorText = Strings.L("检查更新时发生错误，请稍后重试。", "Error while checking for updates.");
                StatusText = null;
            }
            return Latest;
        }
        finally
        {
            IsChecking = false;
            RaiseChanged();
        }
    }

    /// <summary>下载目标发行包、校验 SHA-256、拉起隐藏更新脚本并请求主程序优雅退出。</summary>
    internal async Task<bool> DownloadAndApplyAsync(Action requestGracefulExit)
    {
        if (Latest == null || IsDownloading || IsApplying) return false;
        var release = Latest;
        string currentExe = Process.GetCurrentProcess().MainModule?.FileName ?? AppDomain.CurrentDomain.BaseDirectory;
        string targetDir = Path.GetDirectoryName(currentExe) ?? AppDomain.CurrentDomain.BaseDirectory;
        InstallKind kind = DetectInstallKind(currentExe, ReadInstalledLocationFromRegistry());

        var (pkg, sums) = SelectAssets(release, kind);
        if (pkg == null)
        {
            ErrorText = Strings.L("该发布版本缺少适配当前运行方式的更新包，可手动前往发布页下载。", "No matching update package found in this release.");
            RaiseChanged();
            return false;
        }

        if (kind == InstallKind.Portable && !CanWriteDirectory(targetDir))
        {
            ErrorText = Strings.L("当前便携版目录没有写入权限，请移至普通用户目录或手动前往发布页更新。", "No write permission to the portable folder.");
            RaiseChanged();
            return false;
        }

        string workDir = Path.Combine(Path.GetTempPath(), "TuckDock-Update-" + SanitizeTag(release.Tag) + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(workDir);
        _activeWorkDir = workDir;
        _downloadCts = new CancellationTokenSource();
        var ct = _downloadCts.Token;

        IsDownloading = true;
        ErrorText = null;
        ProgressPercent = 0;
        DownloadedBytes = 0;
        TotalBytes = pkg.Size;
        StatusText = Strings.L($"正在下载 {pkg.Name}…", $"Downloading {pkg.Name}…");
        RaiseChanged();

        try
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls13;
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("TuckDock-Updater");

            string? expectedHash = null;
            if (sums != null)
            {
                string sumsText = await FetchTextAsync(http, sums.Url, ct);
                expectedHash = ParseSha256Sums(sumsText, pkg.Name);
                if (expectedHash == null)
                {
                    throw new InvalidOperationException(Strings.L("无法在 SHA256SUMS.txt 中找到对应文件的校验值。", "Checksum entry not found in SHA256SUMS.txt."));
                }
            }

            string pkgPath = Path.Combine(workDir, pkg.Name);
            await DownloadFileWithProgressAsync(http, pkg.Url, pkgPath, pkg.Size, ct);

            StatusText = Strings.L("正在校验文件完整性…", "Verifying package integrity…");
            ProgressPercent = 100;
            RaiseChanged();

            if (expectedHash != null)
            {
                string actualHash = ComputeFileSha256(pkgPath);
                if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(Strings.L("安装包 SHA-256 校验未通过，文件可能已损坏，请重试。", "SHA-256 verification failed. Please retry."));
                }
            }

            var plan = new UpdatePlan
            {
                Kind = kind,
                ProcessId = Process.GetCurrentProcess().Id,
                PackagePath = pkgPath,
                TargetDir = targetDir,
                TargetExe = currentExe,
                WorkDir = workDir,
            };

            string scriptPath = Path.Combine(workDir, "apply-update.ps1");
            WriteUtf8Bom(scriptPath, BuildUpdateScript(plan));

            IsDownloading = false;
            IsApplying = true;
            StatusText = Strings.L("校验通过，正在退出并应用更新…", "Verified. Closing to apply update…");
            RaiseChanged();

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = workDir,
            };
            Process.Start(psi);
            LogService.Info($"已启动更新脚本（{kind}，目标版本 {release.Tag}），准备优雅退出");

            // 不在 finally 删除 workDir，交由更新脚本完成后自行清理。
            _activeWorkDir = null;
            requestGracefulExit();
            return true;
        }
        catch (OperationCanceledException)
        {
            ErrorText = null;
            StatusText = Strings.L("已取消下载。", "Download cancelled.");
            CleanupDir(workDir);
            return false;
        }
        catch (Exception ex)
        {
            LogService.Warn("应用内更新失败：" + ex.Message);
            ErrorText = Strings.L("更新失败：", "Update failed: ") + ex.Message;
            StatusText = null;
            CleanupDir(workDir);
            return false;
        }
        finally
        {
            IsDownloading = false;
            _downloadCts?.Dispose();
            _downloadCts = null;
            _activeWorkDir = null;
            RaiseChanged();
        }
    }

    internal void CancelDownload()
    {
        try { _downloadCts?.Cancel(); }
        catch { /* 忽略并发释放 */ }
    }

    private async Task<string> FetchTextAsync(HttpClient http, string url, CancellationToken ct)
    {
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync();
    }

    private async Task DownloadFileWithProgressAsync(HttpClient http, string url, string destPath, long fallbackTotal, CancellationToken ct)
    {
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? fallbackTotal;
        TotalBytes = total;

        using var input = await resp.Content.ReadAsStreamAsync();
        using var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        byte[] buffer = new byte[81920];
        long readTotal = 0;
        var sw = Stopwatch.StartNew();
        long lastNotifyMs = 0;

        while (true)
        {
            int n = await input.ReadAsync(buffer, 0, buffer.Length, ct);
            if (n <= 0) break;
            await output.WriteAsync(buffer, 0, n, ct);
            readTotal += n;

            if (sw.ElapsedMilliseconds - lastNotifyMs >= 100 || (total > 0 && readTotal >= total))
            {
                lastNotifyMs = sw.ElapsedMilliseconds;
                DownloadedBytes = readTotal;
                ProgressPercent = total > 0 ? (int)Math.Min(99, readTotal * 100 / total) : 0;
                StatusText = total > 0
                    ? Strings.L($"正在下载 {FormatBytes(readTotal)} / {FormatBytes(total)} ({ProgressPercent}%)",
                                $"Downloading {FormatBytes(readTotal)} / {FormatBytes(total)} ({ProgressPercent}%)")
                    : Strings.L($"正在下载 {FormatBytes(readTotal)}…", $"Downloading {FormatBytes(readTotal)}…");
                RaiseChanged();
            }
        }
        DownloadedBytes = readTotal;
    }

    /// <summary>判断当前程序是 Inno 安装版还是便携版。</summary>
    public static InstallKind DetectInstallKind(string exePath, string? registryInstallDir)
    {
        string dir = Path.GetDirectoryName(exePath) ?? "";
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            if (File.Exists(Path.Combine(dir, "unins000.exe")) ||
                Directory.GetFiles(dir, "unins*.exe").Length > 0)
            {
                return InstallKind.Installer;
            }
        }

        if (!string.IsNullOrWhiteSpace(registryInstallDir) && !string.IsNullOrWhiteSpace(dir))
        {
            string a = Path.GetFullPath(dir).TrimEnd('\\', '/');
            string b = Path.GetFullPath(registryInstallDir!).TrimEnd('\\', '/');
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
            {
                return InstallKind.Installer;
            }
        }

        return InstallKind.Portable;
    }

    /// <summary>读取当前用户 Inno Setup 注册表安装目录。</summary>
    internal static string? ReadInstalledLocationFromRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallSubKey, writable: false);
            return key?.GetValue("InstallLocation") as string;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>从 Release 附件中选出对应分发形态的安装包与 SHA256SUMS.txt。</summary>
    internal static (UpdateAsset? Package, UpdateAsset? Checksums) SelectAssets(ReleaseInfo release, InstallKind kind)
    {
        string suffix = kind == InstallKind.Installer ? "-setup.exe" : "-portable.zip";
        UpdateAsset? pkg = release.Assets.FirstOrDefault(a =>
            a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(a.Url));
        UpdateAsset? sums = release.Assets.FirstOrDefault(a =>
            string.Equals(a.Name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(a.Url));
        return (pkg, sums);
    }

    /// <summary>解析 SHA256SUMS.txt，提取指定文件名的 64 位小写十六进制哈希。</summary>
    public static string? ParseSha256Sums(string content, string fileName)
    {
        if (string.IsNullOrWhiteSpace(content) || string.IsNullOrWhiteSpace(fileName)) return null;
        string cleaned = content.TrimStart('\uFEFF');
        foreach (string rawLine in cleaned.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length < 66) continue;
            var m = Regex.Match(line, @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
            if (!m.Success) continue;
            string name = m.Groups[2].Value.Trim();
            if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase))
            {
                return m.Groups[1].Value.ToLowerInvariant();
            }
        }
        return null;
    }

    /// <summary>将 GitHub Release Markdown 整理成清爽易读的展示文案。</summary>
    public static string FormatReleaseNotes(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return Strings.L("本次发布包含功能优化与问题修复。", "Includes improvements and bug fixes.");
        }

        var lines = new List<string>();
        foreach (string raw in markdown!.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0)
            {
                if (lines.Count > 0 && lines[lines.Count - 1].Length > 0) lines.Add("");
                continue;
            }
            // 跳过最顶部与版本号重复的一级标题或纯分割线
            if (line.StartsWith("# ") || line == "---") continue;
            // 跳过文末“完整对比”长链接行，保持界面精简
            if (line.StartsWith("**完整对比**") || line.StartsWith("Full Changelog")) continue;

            if (line.StartsWith("### "))
            {
                line = "【" + CleanInlineMarkdown(line.Substring(4).Trim()) + "】";
            }
            else if (line.StartsWith("## "))
            {
                line = "【" + CleanInlineMarkdown(line.Substring(3).Trim()) + "】";
            }
            else if (line.StartsWith("- ") || line.StartsWith("* "))
            {
                line = "• " + CleanInlineMarkdown(line.Substring(2).Trim());
            }
            else if (line.StartsWith("> "))
            {
                line = CleanInlineMarkdown(line.Substring(2).Trim());
            }
            else
            {
                line = CleanInlineMarkdown(line);
            }

            if (line.Length > 0) lines.Add(line);
        }

        while (lines.Count > 0 && lines[0].Length == 0) lines.RemoveAt(0);
        while (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines.Count > 0
            ? string.Join(Environment.NewLine, lines)
            : Strings.L("本次发布包含功能优化与问题修复。", "Includes improvements and bug fixes.");
    }

    private static string CleanInlineMarkdown(string text)
    {
        // [label](url) -> label
        text = Regex.Replace(text, @"\[([^\]]+)\]\([^\)]+\)", "$1");
        text = text.Replace("**", "").Replace("`", "");
        return text.Trim();
    }

    /// <summary>生成 PowerShell 5.1 无感更新脚本（支持安装版静默升级与便携版备份回滚）。</summary>
    internal static string BuildUpdateScript(UpdatePlan plan)
    {
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"$oldPid = {plan.ProcessId}");
        sb.AppendLine($"$pkg = {Q(plan.PackagePath)}");
        sb.AppendLine($"$targetDir = {Q(plan.TargetDir)}");
        sb.AppendLine($"$targetExe = {Q(plan.TargetExe)}");
        sb.AppendLine($"$workDir = {Q(plan.WorkDir)}");
        sb.AppendLine();
        sb.AppendLine("# 1. 等待旧主进程优雅退出并释放文件锁");
        sb.AppendLine("for ($i = 0; $i -lt 80; $i++) {");
        sb.AppendLine("  if (-not (Get-Process -Id $oldPid -ErrorAction SilentlyContinue)) { break }");
        sb.AppendLine("  Start-Sleep -Milliseconds 250");
        sb.AppendLine("}");
        sb.AppendLine("Start-Sleep -Milliseconds 300");
        sb.AppendLine();

        if (plan.Kind == InstallKind.Installer)
        {
            sb.AppendLine("# 2. 安装版：静默覆盖升级（自动沿用原有目录与自启勾选）");
            sb.AppendLine("$p = Start-Process -FilePath $pkg -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/CLOSEAPPLICATIONS' -Wait -PassThru");
            sb.AppendLine("if ($p.ExitCode -eq 0 -and (Test-Path -LiteralPath $targetExe)) {");
            sb.AppendLine("  Start-Process -FilePath $targetExe");
            sb.AppendLine("}");
        }
        else
        {
            string whitelistLiteral = string.Join(", ", PortableWhitelist.Select(Q));
            sb.AppendLine("# 2. 便携版：备份白名单程序文件 -> 解压覆盖 -> 失败自动回滚（不碰用户数据）");
            sb.AppendLine("Add-Type -AssemblyName System.IO.Compression.FileSystem");
            sb.AppendLine("$extractDir = Join-Path $workDir 'extracted'");
            sb.AppendLine("$backupDir = Join-Path $workDir 'backup'");
            sb.AppendLine("[void][IO.Directory]::CreateDirectory($extractDir)");
            sb.AppendLine("[void][IO.Directory]::CreateDirectory($backupDir)");
            sb.AppendLine($"$whitelist = @({whitelistLiteral})");
            sb.AppendLine("$backedUp = @()");
            sb.AppendLine("try {");
            sb.AppendLine("  [IO.Compression.ZipFile]::ExtractToDirectory($pkg, $extractDir)");
            sb.AppendLine("  $newExe = Join-Path $extractDir 'TuckDock.exe'");
            sb.AppendLine("  if (-not (Test-Path -LiteralPath $newExe)) { throw 'Missing TuckDock.exe in package' }");
            sb.AppendLine("  foreach ($name in $whitelist) {");
            sb.AppendLine("    $cur = Join-Path $targetDir $name");
            sb.AppendLine("    if (Test-Path -LiteralPath $cur) {");
            sb.AppendLine("      Copy-Item -LiteralPath $cur -Destination (Join-Path $backupDir $name) -Force");
            sb.AppendLine("      $backedUp += $name");
            sb.AppendLine("    }");
            sb.AppendLine("  }");
            sb.AppendLine("  foreach ($name in $whitelist) {");
            sb.AppendLine("    $src = Join-Path $extractDir $name");
            sb.AppendLine("    if (Test-Path -LiteralPath $src) {");
            sb.AppendLine("      Copy-Item -LiteralPath $src -Destination (Join-Path $targetDir $name) -Force");
            sb.AppendLine("    }");
            sb.AppendLine("  }");
            sb.AppendLine("} catch {");
            sb.AppendLine("  foreach ($name in $backedUp) {");
            sb.AppendLine("    $bak = Join-Path $backupDir $name");
            sb.AppendLine("    if (Test-Path -LiteralPath $bak) { Copy-Item -LiteralPath $bak -Destination (Join-Path $targetDir $name) -Force -ErrorAction SilentlyContinue }");
            sb.AppendLine("  }");
            sb.AppendLine("}");
            sb.AppendLine("if (Test-Path -LiteralPath $targetExe) { Start-Process -FilePath $targetExe }");
        }

        sb.AppendLine();
        sb.AppendLine("# 3. 清理临时下载与脚本目录");
        sb.AppendLine("Start-Sleep -Seconds 2");
        sb.AppendLine("Remove-Item -LiteralPath $workDir -Recurse -Force -ErrorAction SilentlyContinue");
        return sb.ToString();
    }

    internal static string ComputeFileSha256(string path)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(path);
        byte[] hash = sha.ComputeHash(fs);
        var sb = new StringBuilder(64);
        foreach (byte b in hash) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    internal static bool CanWriteDirectory(string dir) => NativeMethods.IsDirectoryWritable(dir);

    internal static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
        return (bytes / (1024.0 * 1024.0)).ToString("0.00") + " MB";
    }

    private static string SanitizeTag(string tag)
        => Regex.Replace(tag, @"[^0-9A-Za-z._-]", "_");

    private static void WriteUtf8Bom(string path, string content)
        => File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

    private static void CleanupDir(string? dir)
    {
        if (string.IsNullOrEmpty(dir)) return;
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch { /* 忽略清理异常 */ }
    }
}
