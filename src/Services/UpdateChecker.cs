using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TuckDock.Services;

internal sealed class UpdateAsset
{
    internal string Name = "";
    internal string Url = "";
    internal long Size;
    internal string Sha256 = "";
}

internal sealed class ReleaseInfo
{
    internal string Tag = "";
    internal bool Prerelease;
    internal string Notes = "";
    internal List<UpdateAsset> Assets = new();
}

/// <summary>读取 GitHub Releases 列表（/releases/latest 排除预发布，故读列表自行筛选）。</summary>
internal static class UpdateChecker
{
    internal static string CurrentVersion
    {
        get
        {
            var info = typeof(UpdateChecker).Assembly
                .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().First().InformationalVersion;
            return info.Split('+')[0];
        }
    }

    private const string Api = "https://api.github.com/repos/theGu218/TuckDock/releases?per_page=30";

    internal static async Task<List<ReleaseInfo>?> FetchAsync()
    {
        try
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls13;
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("TuckDock-Updater");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            string json = await http.GetStringAsync(Api);
            return ParseReleases(json);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            LogService.Warn("检查更新失败（静默降级）：" + ex.Message);
            return null;
        }
    }

    internal static List<ReleaseInfo> ParseReleases(string json)
    {
        var result = new List<ReleaseInfo>();
        var serializer = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        var list = serializer.Deserialize<System.Collections.ArrayList>(json);
        if (list == null) return result;
        foreach (var item in list.OfType<Dictionary<string, object>>())
        {
            if (item.TryGetValue("draft", out object? d) && d is bool db && db) continue;
            string tag = item.TryGetValue("tag_name", out object? t) ? t as string ?? "" : "";
            if (tag.Length == 0) continue;
            var release = new ReleaseInfo
            {
                Tag = tag,
                Prerelease = item.TryGetValue("prerelease", out object? p) && p is bool pb && pb,
                Notes = item.TryGetValue("body", out object? b) ? b as string ?? "" : "",
            };
            if (item.TryGetValue("assets", out object? a) && a is System.Collections.ArrayList assets)
            {
                foreach (var asset in assets.OfType<Dictionary<string, object>>())
                {
                    release.Assets.Add(new UpdateAsset
                    {
                        Name = asset.TryGetValue("name", out object? n) ? n as string ?? "" : "",
                        Url = asset.TryGetValue("browser_download_url", out object? u) ? u as string ?? "" : "",
                        Size = asset.TryGetValue("size", out object? s) ? Convert.ToInt64(s ?? 0) : 0,
                    });
                }
            }
            result.Add(release);
        }
        return result;
    }

    /// <summary>通道筛选 + 取最新：channel 0 仅正式版，1 含预发布。纯函数部分便于单测。</summary>
    internal static ReleaseInfo? SelectLatest(List<ReleaseInfo> releases, int channel, string currentVersion)
    {
        ReleaseInfo? best = null;
        foreach (var release in releases)
        {
            bool prerelease = release.Prerelease || VersionCompare.IsPrerelease(release.Tag);
            if (channel == 0 && prerelease) continue;
            if (VersionCompare.Compare(release.Tag, currentVersion) <= 0) continue;
            if (best == null || VersionCompare.Compare(release.Tag, best.Tag) > 0) best = release;
        }
        return best;
    }
}


/// <summary>语义化版本比较（含预发布）：preview.10 &gt; preview.9；正式版高于同号预发布。</summary>
internal static class VersionCompare
{
    internal static bool TryParse(string text, out int[] core, out string[] pre)
    {
        core = Array.Empty<int>();
        pre = Array.Empty<string>();
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim().TrimStart('v', 'V');
        string[] parts = text.Split(new[] { '-' }, 2);
        string[] nums = parts[0].Split('.');
        if (nums.Length is < 2 or > 3) return false;
        core = new int[3];
        for (int i = 0; i < nums.Length; i++)
        {
            if (!int.TryParse(nums[i], out int n) || n < 0) return false;
            core[i] = n;
        }
        if (parts.Length == 2)
        {
            if (parts[1].Length == 0) return false;
            pre = parts[1].Split('.');
            if (pre.Any(s => s.Length == 0)) return false;
        }
        return true;
    }

    internal static int Compare(string a, string b)
    {
        bool okA = TryParse(a, out int[] ca, out string[] pa);
        bool okB = TryParse(b, out int[] cb, out string[] pb);
        if (!okA && !okB) return 0;
        if (!okA) return -1;
        if (!okB) return 1;
        for (int i = 0; i < 3; i++)
            if (ca[i] != cb[i]) return ca[i].CompareTo(cb[i]);
        if (pa.Length == 0 && pb.Length == 0) return 0;
        if (pa.Length == 0) return 1;
        if (pb.Length == 0) return -1;
        int len = Math.Min(pa.Length, pb.Length);
        for (int i = 0; i < len; i++)
        {
            bool na = int.TryParse(pa[i], out int ia);
            bool nb = int.TryParse(pb[i], out int ib);
            if (na && nb) { if (ia != ib) return ia.CompareTo(ib); }
            else if (na) return -1;
            else if (nb) return 1;
            else { int c = string.CompareOrdinal(pa[i], pb[i]); if (c != 0) return c; }
        }
        return pa.Length.CompareTo(pb.Length);
    }

    internal static bool IsPrerelease(string text) => TryParse(text, out _, out string[] pre) && pre.Length > 0;
}
