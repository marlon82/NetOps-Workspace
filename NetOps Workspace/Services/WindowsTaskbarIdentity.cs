using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ACLISessionManager.Wpf.Services
{
    internal static class WindowsTaskbarIdentity
    {
        private const ushort VT_LPWSTR = 31;
        private static readonly PropertyKey AppUserModelId = new PropertyKey
        {
            FormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
            PropertyId = 5
        };

        public static void Apply(Window window, string applicationId)
        {
            if (window == null || string.IsNullOrWhiteSpace(applicationId)) return;
            try
            {
                var handle = new WindowInteropHelper(window).Handle;
                var interfaceId = typeof(IPropertyStore).GUID;
                if (SHGetPropertyStoreForWindow(handle, ref interfaceId, out var store) != 0 || store == null) return;
                var value = new PropVariant { VariantType = VT_LPWSTR, Pointer = Marshal.StringToCoTaskMemUni(applicationId) };
                var key = AppUserModelId;
                try { store.SetValue(ref key, ref value); store.Commit(); }
                finally { PropVariantClear(ref value); Marshal.ReleaseComObject(store); }
            }
            catch { }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey { public Guid FormatId; public uint PropertyId; }

        [StructLayout(LayoutKind.Explicit)]
        private struct PropVariant
        {
            [FieldOffset(0)] public ushort VariantType;
            [FieldOffset(8)] public IntPtr Pointer;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
            [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
            [PreserveSig] int Commit();
        }

        [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(IntPtr handle, ref Guid interfaceId, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore propertyStore);
        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);
    }
}
