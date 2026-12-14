using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using SharpDX.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;

namespace Clipard.Capture.Interop
{
    internal static class DxgiInterfaceIds
    {
        /// <summary>IID of ID3D11Texture2D.</summary>
        public static readonly Guid Texture2D = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    }

    /// <summary>
    /// The handful of COM bridges Windows.Graphics.Capture needs from a desktop
    /// app: make a WinRT Direct3D device from our DXGI device, make a capture
    /// item from an HWND/HMONITOR, and unwrap a WinRT surface to a D3D texture.
    /// </summary>
    internal static class WinRtInterop
    {
        [ComImport]
        [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IGraphicsCaptureItemInterop
        {
            IntPtr CreateForWindow([In] IntPtr window, [In] ref Guid iid);
            IntPtr CreateForMonitor([In] IntPtr monitor, [In] ref Guid iid);
        }

        [ComImport]
        [Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDirect3DDxgiInterfaceAccess
        {
            [PreserveSig]
            int GetInterface(ref Guid iid, out IntPtr result);
        }

        [DllImport("d3d11.dll", ExactSpelling = true)]
        private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

        public static IDirect3DDevice CreateWinRtDevice(Device dxgiDevice)
        {
            if (dxgiDevice == null) throw new ArgumentNullException(nameof(dxgiDevice));

            IntPtr inspectable = IntPtr.Zero;
            try
            {
                int hr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out inspectable);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                return (IDirect3DDevice)Marshal.GetObjectForIUnknown(inspectable);
            }
            finally
            {
                if (inspectable != IntPtr.Zero) Marshal.Release(inspectable);
            }
        }

        private static readonly Guid GraphicsCaptureItemIid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");

        public static GraphicsCaptureItem CreateItemForWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) throw new ArgumentException("A window handle is required.", nameof(hwnd));

            var factory = GetItemInterop();
            var iid = GraphicsCaptureItemIid;
            IntPtr itemPtr = factory.CreateForWindow(hwnd, ref iid);
            try
            {
                return (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(itemPtr);
            }
            finally
            {
                Marshal.Release(itemPtr);
            }
        }

        public static GraphicsCaptureItem CreateItemForMonitor(IntPtr hmonitor)
        {
            if (hmonitor == IntPtr.Zero) throw new ArgumentException("A monitor handle is required.", nameof(hmonitor));

            var factory = GetItemInterop();
            var iid = GraphicsCaptureItemIid;
            IntPtr itemPtr = factory.CreateForMonitor(hmonitor, ref iid);
            try
            {
                return (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(itemPtr);
            }
            finally
            {
                Marshal.Release(itemPtr);
            }
        }

        /// <summary>
        /// The activation factory exposes IGraphicsCaptureItemInterop, but the
        /// CLR's WinRT projection does not always QueryInterface for a plain
        /// ComImport cast. Doing the QI by hand is the reliable route.
        /// </summary>
        private static IGraphicsCaptureItemInterop GetItemInterop()
        {
            object factory = WindowsRuntimeMarshal.GetActivationFactory(typeof(GraphicsCaptureItem));
            IntPtr unknown = Marshal.GetIUnknownForObject(factory);
            try
            {
                Guid iid = typeof(IGraphicsCaptureItemInterop).GUID;
                int hr = Marshal.QueryInterface(unknown, ref iid, out IntPtr interopPtr);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                try
                {
                    return (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(interopPtr);
                }
                finally
                {
                    Marshal.Release(interopPtr);
                }
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }

        /// <summary>
        /// Returns an AddRef'd native pointer to the DXGI interface behind a
        /// WinRT IDirect3DSurface. The caller owns the pointer.
        /// </summary>
        public static IntPtr GetDxgiInterface(object surface, Guid iid)
        {
            if (surface == null) throw new ArgumentNullException(nameof(surface));

            IntPtr unknown = Marshal.GetIUnknownForObject(surface);
            try
            {
                Guid accessIid = typeof(IDirect3DDxgiInterfaceAccess).GUID;
                IntPtr accessPtr;
                int hr = Marshal.QueryInterface(unknown, ref accessIid, out accessPtr);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                try
                {
                    var access = (IDirect3DDxgiInterfaceAccess)Marshal.GetObjectForIUnknown(accessPtr);
                    IntPtr result;
                    hr = access.GetInterface(ref iid, out result);
                    if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                    return result;
                }
                finally
                {
                    Marshal.Release(accessPtr);
                }
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }
    }
}
