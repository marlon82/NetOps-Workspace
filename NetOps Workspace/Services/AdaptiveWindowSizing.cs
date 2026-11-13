using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ACLISessionManager.Wpf.Services
{
    internal static class AdaptiveWindowSizing
    {
        private sealed class Marker { }
        private static readonly ConditionalWeakTable<Window, Marker> Applied = new();

        [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left; public int Top; public int Right; public int Bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MonitorInfo { public int Size; public Rect Monitor; public Rect Work; public uint Flags; }

        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        private const uint MonitorDefaultToNearest = 2;

        public static void Apply(Window window)
        {
            if (window == null || Applied.TryGetValue(window, out _)) return;
            Applied.Add(window, new Marker());
            // A stored user placement has priority over automatic DPI/monitor sizing.
            // It may already have been restored during SourceInitialized so the first
            // visible frame appears at the final position.
            if (WindowPlacementStore.HasRestoredPlacement(window)) return;
            var settings = AppSettings.Load();
            var isResizable = window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
            if (settings.StartWindowsMaximized && isResizable && window.SizeToContent == SizeToContent.Manual)
            {
                window.WindowState = WindowState.Maximized;
                return;
            }
            if (!isResizable || window.SizeToContent != SizeToContent.Manual || window.WindowState != WindowState.Normal) return;
            if (!TryGetWorkArea(window, out var workWidth, out var workHeight, out var pixelWidth, out var pixelHeight)) return;
            var scale = pixelWidth >= 3200 && pixelHeight >= 1700 ? 1.30
                : pixelWidth >= 2300 && pixelHeight >= 1250 ? 1.15
                : 1.0;
            if (scale <= 1.0) return;
            if (!double.IsNaN(window.Width) && window.Width > 0)
                window.Width = Math.Max(window.Width, Math.Min(window.Width * scale, workWidth * 0.94));
            if (!double.IsNaN(window.Height) && window.Height > 0)
                window.Height = Math.Max(window.Height, Math.Min(window.Height * scale, workHeight * 0.92));
        }

        private static bool TryGetWorkArea(Window window, out double width, out double height, out int pixelWidth, out int pixelHeight)
        {
            width = height = 0; pixelWidth = pixelHeight = 0;
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero && window.Owner != null) handle = new WindowInteropHelper(window.Owner).Handle;
            var monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return false;
            pixelWidth = Math.Max(0, info.Work.Right - info.Work.Left);
            pixelHeight = Math.Max(0, info.Work.Bottom - info.Work.Top);
            var source = PresentationSource.FromVisual(window);
            if (source?.CompositionTarget != null)
            {
                var dip = source.CompositionTarget.TransformFromDevice.Transform(new Point(pixelWidth, pixelHeight));
                width = dip.X; height = dip.Y;
            }
            else { width = pixelWidth; height = pixelHeight; }
            return width > 0 && height > 0;
        }
    }
}
