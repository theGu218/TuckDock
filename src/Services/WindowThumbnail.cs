using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TuckDock.Services;

// DWM 直接将源窗口合成到预览窗。只持有注册句柄，绝不复制或写出源图像。
internal sealed class WindowThumbnail : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Box { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Properties
    {
        internal int Flags;
        internal Box Destination, Source;
        internal byte Opacity;
        internal int Visible, ClientOnly;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Dimensions { internal int Width, Height; }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr target, IntPtr source, out IntPtr handle);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr handle, out Dimensions size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr handle, ref Properties properties);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr handle);
    private IntPtr _handle;

    internal static (int X, int Y, int Width, int Height) FitRect(
        int sourceW, int sourceH, int areaX, int areaY, int areaW, int areaH, bool allowUpscale)
    {
        if (sourceW <= 0 || sourceH <= 0 || areaW <= 0 || areaH <= 0) return (areaX, areaY, 0, 0);
        double scale = Math.Min((double)areaW / sourceW, (double)areaH / sourceH);
        if (!allowUpscale) scale = Math.Min(scale, 1.0);
        int w = Math.Max(1, (int)Math.Round(sourceW * scale));
        int h = Math.Max(1, (int)Math.Round(sourceH * scale));
        int x = areaX + (areaW - w) / 2;
        int y = areaY + (areaH - h) / 2;
        return (x, y, w, h);
    }

    internal static WindowThumbnail? Attach(Window panel, FrameworkElement slot, AppWindow source)
    {
        if (!source.Live || slot.ActualHeight < 1 || slot.ActualWidth < 1) return null;
        var top = slot.PointToScreen(new Point()) - panel.PointToScreen(new Point());
        var space = slot.PointToScreen(new Point(slot.ActualWidth, slot.ActualHeight)) - slot.PointToScreen(new Point());
        var target = new WindowInteropHelper(panel).Handle;
        if (DwmRegisterThumbnail(target, source.Handle, out var handle) != 0) return null;
        if (DwmQueryThumbnailSourceSize(handle, out var size) == 0 && size.Width > 0 && size.Height > 0)
        {
            var (x, y, w, h) = FitRect(size.Width, size.Height,
                (int)Math.Round(top.X), (int)Math.Round(top.Y),
                (int)Math.Round(space.X), (int)Math.Round(space.Y), allowUpscale: true);
            const int destination = 1, visible = 8;
            var properties = new Properties { Flags = destination | visible, Visible = 1,
                Destination = new Box { Left = x, Top = y, Right = x + w, Bottom = y + h } };
            if (DwmUpdateThumbnailProperties(handle, ref properties) == 0)
                return new WindowThumbnail { _handle = handle };
        }
        DwmUnregisterThumbnail(handle);
        return null;
    }

    /// <summary>
    /// 为全屏实时预览浮层注册 DWM 缩略图，并返回在给定主屏物理尺寸内等比适配后的目标矩形（物理像素）。
    /// 若源窗口暂时无法合成（例如最小化且无缓存帧），直接返回 null 以优雅降级。
    /// </summary>
    internal static WindowThumbnail? AttachFull(
        Window overlay, AppWindow source, int screenW, int screenH, int framePadding,
        out int overlayX, out int overlayY, out int overlayW, out int overlayH)
    {
        overlayX = overlayY = overlayW = overlayH = 0;
        if (!source.Live || screenW <= 0 || screenH <= 0) return null;
        var target = new WindowInteropHelper(overlay).Handle;
        if (target == IntPtr.Zero || DwmRegisterThumbnail(target, source.Handle, out var handle) != 0) return null;
        if (DwmQueryThumbnailSourceSize(handle, out var size) == 0 && size.Width > 0 && size.Height > 0)
        {
            int maxW = Math.Max(1, screenW - framePadding * 2);
            int maxH = Math.Max(1, screenH - framePadding * 2);
            var (x, y, w, h) = FitRect(size.Width, size.Height, framePadding, framePadding, maxW, maxH, allowUpscale: false);
            overlayX = Math.Max(0, x - framePadding);
            overlayY = Math.Max(0, y - framePadding);
            overlayW = w + framePadding * 2;
            overlayH = h + framePadding * 2;
            const int destination = 1, visible = 8;
            var properties = new Properties
            {
                Flags = destination | visible,
                Visible = 1,
                Destination = new Box { Left = framePadding, Top = framePadding, Right = framePadding + w, Bottom = framePadding + h },
            };
            if (DwmUpdateThumbnailProperties(handle, ref properties) == 0)
                return new WindowThumbnail { _handle = handle };
        }
        DwmUnregisterThumbnail(handle);
        return null;
    }

    /// <summary>翻页、关闭或失去源窗口时释放 DWM 注册。</summary>
    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        DwmUnregisterThumbnail(_handle);
        _handle = IntPtr.Zero;
    }
}
