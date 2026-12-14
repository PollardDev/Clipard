using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Clipard.Core.Models;

namespace Clipard.Capture.Interop
{
    /// <summary>
    /// Finds the windows and monitors a user can capture, with friendly names
    /// (process name + window title) instead of raw handles.
    /// </summary>
    public static class CaptureTargetEnumerator
    {
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out Rect rect);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

        private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
            public int Width => Right - Left;
            public int Height => Bottom - Top;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MonitorInfoEx
        {
            public int Size;
            public Rect Monitor;
            public Rect Work;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
        }

        private const int GwlExStyle = -20;
        private const int WsExToolWindow = 0x00000080;
        private const int DwmwaCloaked = 14;

        public static IReadOnlyList<CaptureTargetInfo> GetTargets(CaptureSourceKind kind)
        {
            return kind == CaptureSourceKind.Monitor ? GetMonitors() : GetWindows();
        }

        public static IReadOnlyList<CaptureTargetInfo> GetWindows()
        {
            var results = new List<CaptureTargetInfo>();
            var ownPid = (uint)Process.GetCurrentProcess().Id;

            EnumWindows((hwnd, _) =>
            {
                try
                {
                    if (!IsWindowVisible(hwnd)) return true;
                    if (GetWindowTextLength(hwnd) == 0) return true;

                    var exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
                    if ((exStyle & WsExToolWindow) != 0) return true;

                    if (!GetClientRect(hwnd, out var client) || client.Width < 64 || client.Height < 64) return true;

                    DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int));
                    if (cloaked != 0) return true;

                    GetWindowThreadProcessId(hwnd, out uint pid);
                    if (pid == ownPid) return true;

                    string processName = "Window";
                    try
                    {
                        using (var process = Process.GetProcessById((int)pid))
                        {
                            processName = process.ProcessName;
                        }
                    }
                    catch
                    {
                        // The process may have just exited; the handle is still usable.
                    }

                    var title = new StringBuilder(GetWindowTextLength(hwnd) + 1);
                    GetWindowText(hwnd, title, title.Capacity);

                    results.Add(new CaptureTargetInfo(
                        hwnd.ToInt64().ToString(),
                        title.ToString(),
                        processName + "  ·  " + client.Width + " × " + client.Height,
                        CaptureSourceKind.Window));
                }
                catch
                {
                    // One odd window must not stop the enumeration.
                }
                return true;
            }, IntPtr.Zero);

            results.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase));
            return results;
        }

        public static IReadOnlyList<CaptureTargetInfo> GetMonitors()
        {
            var results = new List<CaptureTargetInfo>();
            var count = 0;

            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
            {
                var info = new MonitorInfoEx { Size = Marshal.SizeOf(typeof(MonitorInfoEx)) };
                if (GetMonitorInfo(monitor, ref info))
                {
                    count++;
                    bool primary = (info.Flags & 1) != 0;
                    results.Add(new CaptureTargetInfo(
                        monitor.ToInt64().ToString(),
                        primary ? "Primary display" : "Display " + count,
                        info.DeviceName + "  ·  " + info.Monitor.Width + " × " + info.Monitor.Height,
                        CaptureSourceKind.Monitor));
                }
                return true;
            }, IntPtr.Zero);

            return results;
        }
    }
}
