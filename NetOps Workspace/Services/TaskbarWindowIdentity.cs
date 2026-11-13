using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ACLISessionManager.Wpf
{
    internal static class TaskbarWindowIdentity
    {
        // PKEY_AppUserModel_ID gives this window its own taskbar group while it remains in the main process.
        private static readonly PropertyKey AppUserModelId = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
        // PKEY_AppUserModel_RelaunchIconResource controls the icon Windows uses for that separate taskbar group.
        private static readonly PropertyKey RelaunchIconResource = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 3);
        private static readonly object IconFileLock = new();
        private static readonly object NativeIconLock = new();
        private static readonly Dictionary<IntPtr, NativeWindowIcons> NativeIcons = new();

        public static void Set(Window window, string identity)
        {
            try
            {
                var handle = new WindowInteropHelper(window).Handle;
                if (handle == IntPtr.Zero) return;
                var hr = SHGetPropertyStoreForWindow(handle, typeof(IPropertyStore).GUID, out var store);
                if (hr != 0 || store == null) return;
                var iconPath = EnsureTaskbarIcon(window.Icon, identity);
                if (!string.IsNullOrWhiteSpace(iconPath))
                {
                    // An explicit AppUserModelID can make Explorer fall back to the executable icon.
                    // Apply the generated tool icon to the HWND as well, so the live taskbar button,
                    // previews and Alt+Tab consistently use the icon of the individual tool.
                    ApplyNativeWindowIcon(window, handle, iconPath);
                    using var iconValue = PropVariant.FromString(iconPath + ",0");
                    var iconKey = RelaunchIconResource;
                    store.SetValue(ref iconKey, iconValue);
                }
                using var identityValue = PropVariant.FromString(identity);
                var identityKey = AppUserModelId;
                store.SetValue(ref identityKey, identityValue);
                store.Commit();
                Marshal.ReleaseComObject(store);
            }
            catch { }
        }

        private static void ApplyNativeWindowIcon(Window window, IntPtr handle, string iconPath)
        {
            try
            {
                var smallSize = Math.Max(16, GetSystemMetrics(SmCxSmallIcon));
                var largeSize = Math.Max(32, GetSystemMetrics(SmCxIcon));
                var small = LoadImage(IntPtr.Zero, iconPath, ImageIcon, smallSize, smallSize, LoadFromFile);
                var large = LoadImage(IntPtr.Zero, iconPath, ImageIcon, largeSize, largeSize, LoadFromFile);
                if (small == IntPtr.Zero && large == IntPtr.Zero) return;

                lock (NativeIconLock)
                {
                    if (NativeIcons.Remove(handle, out var previous)) previous.Dispose();
                    NativeIcons[handle] = new NativeWindowIcons(small, large);
                }

                if (small != IntPtr.Zero) SendMessage(handle, WmSetIcon, IconSmall, small);
                if (large != IntPtr.Zero) SendMessage(handle, WmSetIcon, IconBig, large);
                window.Closed += (_, __) => ReleaseNativeIcons(handle);
            }
            catch { }
        }

        private static void ReleaseNativeIcons(IntPtr handle)
        {
            lock (NativeIconLock)
            {
                if (NativeIcons.Remove(handle, out var icons)) icons.Dispose();
            }
        }

        private sealed class NativeWindowIcons : IDisposable
        {
            private readonly IntPtr small;
            private readonly IntPtr large;

            public NativeWindowIcons(IntPtr small, IntPtr large)
            {
                this.small = small;
                this.large = large;
            }

            public void Dispose()
            {
                if (small != IntPtr.Zero) DestroyIcon(small);
                if (large != IntPtr.Zero && large != small) DestroyIcon(large);
            }
        }

        private static string EnsureTaskbarIcon(ImageSource source, string identity)
        {
            if (source == null || string.IsNullOrWhiteSpace(identity)) return null;
            var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(4) ?? "current";
            var safeName = new string(identity.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character).ToArray());
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetOps Workspace", "TaskbarIcons");
            var path = Path.Combine(folder, safeName + "-" + version + ".ico");
            lock (IconFileLock)
            {
                Directory.CreateDirectory(folder);
                const int size = 64;
                const int inset = 4;
                var sourceWidth = source.Width > 0 && !double.IsNaN(source.Width) ? source.Width : size;
                var sourceHeight = source.Height > 0 && !double.IsNaN(source.Height) ? source.Height : size;
                var scale = Math.Min((size - inset * 2d) / sourceWidth, (size - inset * 2d) / sourceHeight);
                var drawWidth = Math.Max(1, sourceWidth * scale);
                var drawHeight = Math.Max(1, sourceHeight * scale);
                var visual = new DrawingVisual();
                using (var drawing = visual.RenderOpen())
                    drawing.DrawImage(source, new Rect((size - drawWidth) / 2d, (size - drawHeight) / 2d, drawWidth, drawHeight));
                var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var png = new MemoryStream();
                encoder.Save(png);
                var pngBytes = png.ToArray();
                var temporary = path + ".tmp";
                using (var stream = File.Create(temporary))
                using (var writer = new BinaryWriter(stream))
                {
                    writer.Write((ushort)0);
                    writer.Write((ushort)1);
                    writer.Write((ushort)1);
                    writer.Write((byte)size);
                    writer.Write((byte)size);
                    writer.Write((byte)0);
                    writer.Write((byte)0);
                    writer.Write((ushort)1);
                    writer.Write((ushort)32);
                    writer.Write(pngBytes.Length);
                    writer.Write(22);
                    writer.Write(pngBytes);
                }
                File.Move(temporary, path, true);
                return path;
            }
        }

        [DllImport("shell32.dll")]
        private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, [Out, MarshalAs(UnmanagedType.Interface)] out IPropertyStore propertyStore);

        private const uint WmSetIcon = 0x0080;
        private const int IconSmall = 0;
        private const int IconBig = 1;
        private const uint ImageIcon = 1;
        private const uint LoadFromFile = 0x0010;
        private const int SmCxIcon = 11;
        private const int SmCxSmallIcon = 49;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int width, int height, uint loadFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, uint message, int parameter, IntPtr value);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr icon);

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            uint GetCount();
            void GetAt(uint propertyIndex, out PropertyKey key);
            void GetValue(ref PropertyKey key, [Out] PropVariant value);
            void SetValue(ref PropertyKey key, [In] PropVariant value);
            void Commit();
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey
        {
            public Guid FormatId;
            public uint PropertyId;
            public PropertyKey(Guid formatId, uint propertyId) { FormatId = formatId; PropertyId = propertyId; }
        }

        [StructLayout(LayoutKind.Explicit)]
        private sealed class PropVariant : IDisposable
        {
            [FieldOffset(0)] private ushort valueType;
            [FieldOffset(8)] private IntPtr pointerValue;
            public static PropVariant FromString(string value) => new() { valueType = 31, pointerValue = Marshal.StringToCoTaskMemUni(value) };
            public void Dispose() { PropVariantClear(this); GC.SuppressFinalize(this); }
            ~PropVariant() => PropVariantClear(this);
            [DllImport("ole32.dll")] private static extern int PropVariantClear([In, Out] PropVariant variant);
        }
    }
}
