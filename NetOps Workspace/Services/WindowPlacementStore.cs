using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ACLISessionManager.Wpf.Services
{
    internal static class WindowPlacementStore
    {
        private sealed class Marker
        {
            public bool Restored { get; set; }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int x, int y, int cx, int cy, uint flags);

        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;

        private sealed class Placement
        {
            public double Left { get; set; }
            public double Top { get; set; }
            public double Width { get; set; }
            public double Height { get; set; }
            public bool Maximized { get; set; }
        }

        private static readonly object Sync = new();
        private static readonly ConditionalWeakTable<Window, Marker> Attached = new();
        private static Dictionary<string, Placement> placements;
        private static string FileName => Path.Combine(ApplicationDataPath.Root, "window-placements.json");

        public static void Attach(Window window, string key = null)
        {
            if (window == null || Attached.TryGetValue(window, out _)) return;
            if (window.ResizeMode is not (ResizeMode.CanResize or ResizeMode.CanResizeWithGrip)
                || window.SizeToContent != SizeToContent.Manual)
                return;

            var marker = new Marker();
            Attached.Add(window, marker);
            var placementKey = string.IsNullOrWhiteSpace(key)
                ? window.GetType().FullName ?? window.GetType().Name
                : key.Trim();

            // Apply the saved WPF bounds immediately. When Attach is called from
            // SourceInitialized this happens before Windows paints the first frame,
            // avoiding a visible jump from the XAML startup position.
            marker.Restored = Restore(window, placementKey);
            window.Closing += (_, __) => Save(window, placementKey);
        }

        internal static bool HasRestoredPlacement(Window window) =>
            window != null && Attached.TryGetValue(window, out var marker) && marker.Restored;

        private static bool Restore(Window window, string key)
        {
            Placement saved;
            lock (Sync)
            {
                EnsureLoaded();
                if (!placements.TryGetValue(key, out saved)) return false;
            }

            if (!IsFinite(saved.Width) || !IsFinite(saved.Height) || saved.Width < 100 || saved.Height < 100)
                return false;

            var width = Clamp(saved.Width, Math.Max(100, window.MinWidth), EffectiveMaximum(window.MaxWidth));
            var height = Clamp(saved.Height, Math.Max(100, window.MinHeight), EffectiveMaximum(window.MaxHeight));
            width = Math.Min(width, Math.Max(100, SystemParameters.VirtualScreenWidth));
            height = Math.Min(height, Math.Max(100, SystemParameters.VirtualScreenHeight));

            var visibleEdge = 80d;
            var minLeft = SystemParameters.VirtualScreenLeft - width + visibleEdge;
            var maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - visibleEdge;
            var minTop = SystemParameters.VirtualScreenTop;
            var maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - visibleEdge;

            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Width = width;
            window.Height = height;
            window.Left = Clamp(IsFinite(saved.Left) ? saved.Left : minLeft, minLeft, maxLeft);
            window.Top = Clamp(IsFinite(saved.Top) ? saved.Top : minTop, minTop, maxTop);
            window.WindowState = saved.Maximized ? WindowState.Maximized : WindowState.Normal;
            ApplyNativeBounds(window);
            return true;
        }

        private static void ApplyNativeBounds(Window window)
        {
            if (window.WindowState != WindowState.Normal) return;
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;

            var source = HwndSource.FromHwnd(handle);
            var transform = source?.CompositionTarget?.TransformToDevice ?? System.Windows.Media.Matrix.Identity;
            var topLeft = transform.Transform(new Point(window.Left, window.Top));
            var bottomRight = transform.Transform(new Point(window.Left + window.Width, window.Top + window.Height));
            SetWindowPos(handle, IntPtr.Zero,
                (int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y),
                Math.Max(1, (int)Math.Round(bottomRight.X - topLeft.X)),
                Math.Max(1, (int)Math.Round(bottomRight.Y - topLeft.Y)),
                SwpNoZOrder | SwpNoActivate);
        }

        private static void Save(Window window, string key)
        {
            try
            {
                var bounds = window.WindowState == WindowState.Normal
                    ? new Rect(window.Left, window.Top, window.ActualWidth > 0 ? window.ActualWidth : window.Width,
                        window.ActualHeight > 0 ? window.ActualHeight : window.Height)
                    : window.RestoreBounds;
                if (!IsFinite(bounds.Width) || !IsFinite(bounds.Height) || bounds.Width < 100 || bounds.Height < 100)
                    return;

                lock (Sync)
                {
                    EnsureLoaded();
                    placements[key] = new Placement
                    {
                        Left = bounds.Left,
                        Top = bounds.Top,
                        Width = bounds.Width,
                        Height = bounds.Height,
                        Maximized = window.WindowState == WindowState.Maximized
                    };
                    Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
                    var temporary = FileName + ".tmp";
                    File.WriteAllText(temporary, JsonConvert.SerializeObject(placements, Formatting.Indented));
                    File.Move(temporary, FileName, true);
                }
            }
            catch
            {
                // Window placement is a convenience feature and must never block shutdown.
            }
        }

        private static void EnsureLoaded()
        {
            if (placements != null) return;
            try
            {
                placements = File.Exists(FileName)
                    ? JsonConvert.DeserializeObject<Dictionary<string, Placement>>(File.ReadAllText(FileName))
                    : null;
            }
            catch { placements = null; }
            placements ??= new Dictionary<string, Placement>(StringComparer.Ordinal);
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        private static double EffectiveMaximum(double value) => IsFinite(value) && value >= 100 ? value : double.MaxValue;
        private static double Clamp(double value, double minimum, double maximum) => Math.Max(minimum, Math.Min(maximum, value));
    }
}
