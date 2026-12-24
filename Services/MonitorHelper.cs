using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using DefiladeReconAssistant.Models;

namespace DefiladeReconAssistant.Services;

public static class MonitorHelper
{
    public static ScreenRect GetVirtualScreenBounds()
    {
        int left = WinApi.GetSystemMetrics(WinApi.SM_XVIRTUALSCREEN);
        int top = WinApi.GetSystemMetrics(WinApi.SM_YVIRTUALSCREEN);
        int width = WinApi.GetSystemMetrics(WinApi.SM_CXVIRTUALSCREEN);
        int height = WinApi.GetSystemMetrics(WinApi.SM_CYVIRTUALSCREEN);
        return new ScreenRect(left, top, left + Math.Max(1, width), top + Math.Max(1, height));
    }

    public static ScreenPoint GetCursorPhysicalPosition()
    {
        if (WinApi.GetCursorPos(out var pt))
        {
            return new ScreenPoint(pt.X, pt.Y);
        }
        return new ScreenPoint(0, 0);
    }

    public static ScreenRect GetMonitorBoundsAtPoint(ScreenPoint point)
    {
        var pt = new WinApi.POINT
        {
            X = (int)Math.Round(point.X),
            Y = (int)Math.Round(point.Y)
        };
        IntPtr hMon = WinApi.MonitorFromPoint(pt, WinApi.MONITOR_DEFAULTTONEAREST);
        return GetMonitorBounds(hMon);
    }

    /// <summary>
    /// Finds the monitor hosting the active game window (or cursor), even on multi-monitor setups
    /// where the control panel lives on a secondary monitor.
    /// </summary>
    public static ScreenRect GetActiveGameMonitorBounds(Window? appMainWindow, bool preferCursorMonitor)
    {
        if (preferCursorMonitor && WinApi.GetCursorPos(out var cursorPt))
        {
            IntPtr hMonCursor = WinApi.MonitorFromPoint(cursorPt, WinApi.MONITOR_DEFAULTTONEAREST);
            return GetMonitorBounds(hMonCursor);
        }

        uint currentPid = (uint)Environment.ProcessId;
        IntPtr fg = WinApi.GetForegroundWindow();
        if (fg != IntPtr.Zero)
        {
            WinApi.GetWindowThreadProcessId(fg, out uint fgPid);
            if (fgPid != currentPid && IsCandidateGameWindow(fg))
            {
                return GetMonitorBounds(WinApi.MonitorFromWindow(fg, WinApi.MONITOR_DEFAULTTONEAREST));
            }
        }

        // Walk Z-order below foreground/main window to find the topmost visible external window
        IntPtr startHwnd = appMainWindow is not null
            ? new WindowInteropHelper(appMainWindow).Handle
            : fg;

        IntPtr hwnd = startHwnd;
        int guard = 0;
        while (hwnd != IntPtr.Zero && guard++ < 256)
        {
            hwnd = WinApi.GetWindow(hwnd, WinApi.GW_HWNDNEXT);
            if (hwnd == IntPtr.Zero) break;

            WinApi.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == currentPid) continue;

            if (IsCandidateGameWindow(hwnd))
            {
                return GetMonitorBounds(WinApi.MonitorFromWindow(hwnd, WinApi.MONITOR_DEFAULTTONEAREST));
            }
        }

        if (WinApi.GetCursorPos(out var fallbackPt))
        {
            return GetMonitorBounds(WinApi.MonitorFromPoint(fallbackPt, WinApi.MONITOR_DEFAULTTONEAREST));
        }

        return GetVirtualScreenBounds();
    }

    private static bool IsCandidateGameWindow(IntPtr hwnd)
    {
        if (!WinApi.IsWindowVisible(hwnd) || WinApi.IsIconic(hwnd))
            return false;

        if (WinApi.DwmGetWindowAttribute(hwnd, WinApi.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            return false;

        int exStyle = WinApi.GetWindowLongAuto(hwnd, WinApi.GWL_EXSTYLE).ToInt32();
        if ((exStyle & WinApi.WS_EX_TOOLWINDOW) != 0)
            return false;

        if (!WinApi.GetWindowRect(hwnd, out var rect))
            return false;

        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        return width >= 400 && height >= 300;
    }

    private static ScreenRect GetMonitorBounds(IntPtr hMonitor)
    {
        var mi = new WinApi.MONITORINFO
        {
            cbSize = (uint)Marshal.SizeOf<WinApi.MONITORINFO>()
        };
        if (hMonitor != IntPtr.Zero && WinApi.GetMonitorInfo(hMonitor, ref mi))
        {
            return new ScreenRect(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom);
        }
        return GetVirtualScreenBounds();
    }

    /// <summary>
    /// Gets the DPI scale matrix (DIPs -> physical pixels) via PresentationSource.CompositionTarget.TransformToDevice.
    /// </summary>
    public static Matrix GetTransformToDevice(Visual visual)
    {
        var source = PresentationSource.FromVisual(visual);
        if (source?.CompositionTarget is not null)
        {
            return source.CompositionTarget.TransformToDevice;
        }
        return Matrix.Identity;
    }

    /// <summary>
    /// Gets the inverse DPI scale matrix (physical pixels -> DIPs) via PresentationSource.CompositionTarget.TransformFromDevice.
    /// </summary>
    public static Matrix GetTransformFromDevice(Visual visual)
    {
        var source = PresentationSource.FromVisual(visual);
        if (source?.CompositionTarget is not null)
        {
            return source.CompositionTarget.TransformFromDevice;
        }
        return Matrix.Identity;
    }

    /// <summary>
    /// Converts a WPF DIP point inside <paramref name="window"/> to physical screen pixels
    /// using CompositionTarget.TransformToDevice and the window's physical screen origin.
    /// </summary>
    public static ScreenPoint DipToPhysicalScreen(Window window, Point dipPoint)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        Matrix toDevice = GetTransformToDevice(window);
        Vector offsetPhys = toDevice.Transform(new Vector(dipPoint.X, dipPoint.Y));

        if (hwnd != IntPtr.Zero && WinApi.GetWindowRect(hwnd, out var rect))
        {
            return new ScreenPoint(rect.Left + offsetPhys.X, rect.Top + offsetPhys.Y);
        }

        Point fallback = window.PointToScreen(dipPoint);
        return new ScreenPoint(fallback.X, fallback.Y);
    }

    /// <summary>
    /// Converts physical screen pixels to a WPF DIP point relative to <paramref name="window"/>
    /// using CompositionTarget.TransformFromDevice and the window's physical screen origin.
    /// </summary>
    public static Point PhysicalScreenToDip(Window window, ScreenPoint physicalPoint)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        Matrix fromDevice = GetTransformFromDevice(window);

        if (hwnd != IntPtr.Zero && WinApi.GetWindowRect(hwnd, out var rect))
        {
            Vector deltaPhys = new(physicalPoint.X - rect.Left, physicalPoint.Y - rect.Top);
            Vector dip = fromDevice.Transform(deltaPhys);
            return new Point(dip.X, dip.Y);
        }

        return window.PointFromScreen(new Point(physicalPoint.X, physicalPoint.Y));
    }

    /// <summary>
    /// Converts a physical pixel size/vector to WPF DIPs for the given window.
    /// </summary>
    public static Vector PhysicalSizeToDip(Visual visual, double physX, double physY)
    {
        Matrix fromDevice = GetTransformFromDevice(visual);
        return fromDevice.Transform(new Vector(physX, physY));
    }

    /// <summary>
    /// Converts a WPF DIP size/vector to physical pixels for the given window.
    /// </summary>
    public static Vector DipSizeToPhysical(Visual visual, double dipX, double dipY)
    {
        Matrix toDevice = GetTransformToDevice(visual);
        return toDevice.Transform(new Vector(dipX, dipY));
    }
}
