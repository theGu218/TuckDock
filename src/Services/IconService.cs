using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static TuckDock.Services.NativeMethods;

namespace TuckDock.Services
{
    /// <summary>
    /// 从任意文件提取真实图标（c6：256px + 缓存）。
    ///
    /// 优先取系统的超大图标（SHIL_JUMBO，256×256），高 DPI 下不糊；
    /// 识别左上角小图，比较系统大图和裁剪后的有效分辨率，最后回退到 SHGetFileInfo。
    /// 结果按路径缓存，Render 重建控件时不再重复提取（网络路径尤其慢）。
    /// </summary>
    public static class IconService
    {
        private static readonly Dictionary<string, (ImageSource? Image, DateTime Stamp, DateTime Refresh, DateTime RefStamp)> Cache =
            new(StringComparer.OrdinalIgnoreCase);

        private static readonly object Gate = new();

        public static ImageSource? GetIcon(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            // 本地快捷方式变更后，下次取图立即刷新。避免为 UNC 路径额外访问文件系统。
            bool shortcut = ShortcutStore.IsShortcut(path);
            var stamp = default(DateTime);
            if (shortcut && path.Length > 2 && path[1] == ':')
            {
                try { stamp = File.GetLastWriteTimeUtc(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
            }

            // 引用的图标文件/目标独立更新时也要刷新：把它们的修改时间并入缓存校验。
            var plan = shortcut ? ShortcutResolver.For(path) : null;
            var refStamp = ReferenceStamp(plan);

            lock (Gate)
            {
                if (Cache.TryGetValue(path, out var cached) && cached.Stamp == stamp && cached.RefStamp == refStamp &&
                    DateTime.UtcNow < cached.Refresh)
                {
                    return cached.Image;
                }
            }

            ImageSource? icon = Load(path, plan);

            lock (Gate)
            {
                // 失败只做短时间负缓存；真实图标按快捷方式/普通文件分别缓存。
                var refresh = icon == null ? DateTime.UtcNow.AddSeconds(5) :
                    shortcut ? DateTime.UtcNow.AddMinutes(5) : DateTime.MaxValue;
                Cache[path] = (icon, stamp, refresh, refStamp);
            }

            return icon;
        }

        /// <summary>路径内容变化后（例如换了图标）清掉缓存。</summary>
        public static void Invalidate(string path)
        {
            lock (Gate)
            {
                Cache.Remove(path);
            }
        }

        private static DateTime ReferenceStamp(IconPlan? plan)
        {
            var stamp = default(DateTime);
            foreach (var file in new[] { plan?.ExplicitFile, plan?.TargetExe })
            {
                if (file == null) continue;
                try
                {
                    var write = File.GetLastWriteTimeUtc(file);
                    if (write > stamp) stamp = write;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
            }
            return stamp;
        }

        /// <summary>
        /// 提取顺序：显式图标资源 → Steam 兜底 → .lnk 目标 exe → Shell 图像列表 → 32px 回退。
        /// 泛型（默认未知文件/默认 exe）图标视为失败，继续下一来源；全部失败返回 null 交界面占位。
        /// </summary>
        private static BitmapSource? Load(string path, IconPlan? plan)
        {
            // 目标已失效且无显式图标/Steam 兜底：直接占位，不再取泛型图。
            if (plan is { TargetMissing: true, HasExplicit: false } && LoadSteam(plan) == null) return null;
            var icon = IconNormalizer.Choose(IsGeneric,
                () => plan is { HasExplicit: true } ? ExtractIcon(plan.ExplicitFile!, plan.ExplicitIndex) : null,
                () => LoadSteam(plan),
                () => plan?.TargetExe is { } target ? LoadFromList(target, SHIL_JUMBO) : null,
                () => LoadFromList(path, SHIL_JUMBO),
                () => LoadFromList(path, SHIL_EXTRALARGE),
                () => LoadLarge(path));
            if (icon?.CanFreeze == true) icon.Freeze();
            return icon;
        }

        /// <summary>Steam 游戏 .url 的三层兜底：games 同名图标 → librarycache 图标 → steam.exe 图标。</summary>
        private static BitmapSource? LoadSteam(IconPlan? plan)
        {
            if (plan is not { Url: { } url } || plan.HasExplicit) return null;
            string? baseName = plan.ExplicitFile == null ? null : Path.GetFileName(plan.ExplicitFile);
            foreach (var candidate in ShortcutResolver.SteamCandidates(url, ShortcutResolver.SteamPath(), baseName))
            {
                if (!File.Exists(candidate)) continue;
                if (candidate.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                    candidate.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var image = new BitmapImage();
                        image.BeginInit();
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        image.UriSource = new Uri(candidate);
                        image.EndInit();
                        image.Freeze();
                        return image;
                    }
                    catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException) { continue; }
                }
                if (ExtractIcon(candidate, 0) is { } extracted) return extracted;
            }
            return null;
        }

        /// <summary>直接从 .ico/.exe/.dll 提取 256px 图标；负索引为资源 ID。</summary>
        private static BitmapSource? ExtractIcon(string file, int index)
        {
            IntPtr hIcon = IntPtr.Zero;
            try
            {
                uint count = PrivateExtractIconsW(file, index, 256, 256, out hIcon, out _, 1, 0);
                if (count == 0 || hIcon == IntPtr.Zero)
                {
                    hIcon = IntPtr.Zero;
                    if (ExtractIconExW(file, index, out IntPtr large, out _, 1) <= 0 || large == IntPtr.Zero) return null;
                    hIcon = large;
                }
                return Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
            finally
            {
                if (hIcon != IntPtr.Zero) DestroyIcon(hIcon);
            }
        }

        private static HashSet<string>? _genericSignatures;

        /// <summary>与系统默认未知文件/默认 exe 图标一致的候选视为提取失败。按原始尺寸比较，避免缩放插值差异。</summary>
        private static bool IsGeneric(BitmapSource? source)
        {
            if (source == null) return false;
            var signatures = _genericSignatures ??= BuildGenericSignatures();
            return signatures.Contains(Signature(source));
        }

        private static HashSet<string> BuildGenericSignatures()
        {
            var set = new HashSet<string>();
            foreach (var dummy in new[] { "TuckDock.__unknown__", "TuckDock.__generic__.exe" })
            {
                foreach (var icon in new[]
                {
                    LoadFromList(dummy, SHIL_JUMBO, SHGFI_USEFILEATTRIBUTES, FILE_ATTRIBUTE_NORMAL),
                    LoadFromList(dummy, SHIL_EXTRALARGE, SHGFI_USEFILEATTRIBUTES, FILE_ATTRIBUTE_NORMAL),
                    LoadLarge(dummy, SHGFI_USEFILEATTRIBUTES, FILE_ATTRIBUTE_NORMAL),
                })
                {
                    if (icon != null) set.Add(Signature(icon));
                }
            }
            return set;
        }

        /// <summary>原始尺寸像素哈希（宽度参与哈希），同尺寸同源渲染才相等。</summary>
        private static string Signature(BitmapSource source)
        {
            BitmapSource bitmap = source.Format == PixelFormats.Bgra32 || source.Format == PixelFormats.Pbgra32
                ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int stride = bitmap.PixelWidth * 4;
            var pixels = new byte[stride * bitmap.PixelHeight];
            bitmap.CopyPixels(pixels, stride, 0);
            ulong hash = 14695981039346656037;
            hash ^= (ulong)bitmap.PixelWidth; hash *= 1099511628211;
            hash ^= (ulong)bitmap.PixelHeight; hash *= 1099511628211;
            foreach (byte b in pixels) { hash ^= b; hash *= 1099511628211; }
            return hash.ToString("x16");
        }

        private static BitmapSource? LoadFromList(string path, int listSize, uint extraFlags = 0, uint attributes = 0)
        {
            SHFILEINFO info = new();
            IntPtr result = SHGetFileInfo(
                path, attributes, ref info, (uint)Marshal.SizeOf(info),
                SHGFI_SYSICONINDEX | extraFlags);

            if (result == IntPtr.Zero)
            {
                return null;
            }

            Guid iid = IID_IImageList;
            if (SHGetImageList(listSize, ref iid, out IImageList? imageList) != 0 || imageList is null)
            {
                return null;
            }

            IntPtr hIcon = IntPtr.Zero;
            try
            {
                if (imageList.GetIcon(info.iIcon, ILD_TRANSPARENT, out hIcon) != 0 || hIcon == IntPtr.Zero)
                {
                    return null;
                }

                return Imaging.CreateBitmapSourceFromHIcon(
                    hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
            }
            finally
            {
                if (hIcon != IntPtr.Zero)
                {
                    DestroyIcon(hIcon);
                }
                Marshal.ReleaseComObject(imageList);
            }
        }

        /// <summary>回退：SHGetFileInfo 的大图标（32px）。</summary>
        private static BitmapSource? LoadLarge(string path, uint extraFlags = 0, uint attributes = 0)
        {
            SHFILEINFO info = new();
            IntPtr result = SHGetFileInfo(
                path, attributes, ref info, (uint)Marshal.SizeOf(info),
                SHGFI_ICON | SHGFI_LARGEICON | extraFlags);

            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return Imaging.CreateBitmapSourceFromHIcon(
                    info.hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
            }
            finally
            {
                DestroyIcon(info.hIcon);
            }
        }

        /// <summary>按名称/扩展名取系统外壳图标（useAttributes=true 时文件不必存在），结果已冻结可直接用于 UI。</summary>
        internal static BitmapSource? GetShellIcon(string name, uint attributes, bool useAttributes)
        {
            try
            {
                var source = LoadLarge(name, useAttributes ? SHGFI_USEFILEATTRIBUTES : 0, attributes);
                if (source?.CanFreeze == true) source.Freeze();
                return source;
            }
            catch (Exception ex)
            {
                LogService.Warn("读取 shell 图标失败：" + ex.Message);
                return null;
            }
        }

        [ComImport]
        [Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IImageList
        {
            [PreserveSig]
            int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);

            [PreserveSig]
            int ReplaceIcon(int i, IntPtr hicon, ref int pi);

            [PreserveSig]
            int SetOverlayImage(int iImage, int iOverlay);

            [PreserveSig]
            int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);

            [PreserveSig]
            int AddMasked(IntPtr hbmImage, int crMask, ref int pi);

            [PreserveSig]
            int Draw(IntPtr pimldp);

            [PreserveSig]
            int Remove(int i);

            [PreserveSig]
            int GetIcon(int i, int flags, out IntPtr picon);
        }

        private static readonly Guid IID_IImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");

        private const int SHIL_EXTRALARGE = 0x2;
        private const int SHIL_JUMBO = 0x4;
        private const int ILD_TRANSPARENT = 0x1;

        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_LARGEICON = 0x000000000;
        private const uint SHGFI_SYSICONINDEX = 0x000004000;
        private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
        private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

        [DllImport("shell32.dll")]
        private static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList? ppv);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint PrivateExtractIconsW(string file, int index, int width, int height, out IntPtr icon, out int id, uint count, uint flags);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int ExtractIconExW(string file, int index, out IntPtr large, out IntPtr small, uint count);
    }
}
