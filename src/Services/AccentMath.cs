using System;

namespace TuckDock.Services;

/// <summary>
/// 强调色可读性纯函数（无 UI 依赖，可单测）：深色底板强调色提亮到可读，
/// 供设置窗文字/滑环/描边使用；填色块仍用原色。
/// </summary>
internal static class AccentMath
{
    internal static (byte R, byte G, byte B) HexRgb(string hex)
    {
        var m = hex.TrimStart('#');
        return (Convert.ToByte(m.Substring(0, 2), 16), Convert.ToByte(m.Substring(2, 2), 16), Convert.ToByte(m.Substring(4, 2), 16));
    }

    internal static double Luminance(string hex)
    {
        var (r, g, b) = HexRgb(hex);
        return .299 * r + .587 * g + .114 * b;
    }

    /// <summary>lum&lt;120 时向白混合 55%，否则原样返回。</summary>
    internal static string ReadableAccent(string hex)
    {
        var (r, g, b) = HexRgb(hex);
        if (Luminance(hex) >= 120) return hex;
        return $"#{Mix(r):X2}{Mix(g):X2}{Mix(b):X2}";
        static byte Mix(byte c) => (byte)Math.Round(c + (255 - c) * .55);
    }
}
