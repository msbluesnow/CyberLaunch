using System.Runtime.InteropServices;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Display;

public sealed class Win32WindowPositioner : IWindowPositioner
{
    private readonly ILogger? _logger;

    public Win32WindowPositioner(ILogger? logger = null)
    {
        _logger = logger;
    }

    public void ApplyToolWindowStyle(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        var exStyle = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        var updated = (exStyle | NativeMethods.WS_EX_TOOLWINDOW) & ~NativeMethods.WS_EX_APPWINDOW;
        if (updated != exStyle)
        {
            _ = NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWL_EXSTYLE, new nint(updated));
            _ = NativeMethods.SetWindowPos(
                hwnd,
                nint.Zero,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE |
                NativeMethods.SWP_NOSIZE |
                NativeMethods.SWP_NOZORDER |
                NativeMethods.SWP_NOACTIVATE |
                NativeMethods.SWP_FRAMECHANGED);
        }
    }

    public void SetPhysicalBounds(nint hwnd, RectPx boundsPx, bool topmost = true, bool activate = false)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        var insertAfter = topmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_TOP;
        uint flags = 0;
        if (!topmost)
        {
            flags |= NativeMethods.SWP_NOZORDER;
        }

        if (!activate)
        {
            flags |= NativeMethods.SWP_NOACTIVATE;
        }

        if (!NativeMethods.SetWindowPos(
                hwnd,
                insertAfter,
                boundsPx.Left,
                boundsPx.Top,
                Math.Max(1, boundsPx.Width),
                Math.Max(1, boundsPx.Height),
                flags))
        {
            var err = Marshal.GetLastWin32Error();
            _logger?.Warn($"SetWindowPos failed for hwnd 0x{hwnd:X} (Win32 error {err}).");
        }
    }

    public void BringToFront(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        var fgHwnd = NativeMethods.GetForegroundWindow();
        var curTid = NativeMethods.GetCurrentThreadId();
        var fgTid = fgHwnd != nint.Zero ? NativeMethods.GetWindowThreadProcessId(fgHwnd, out _) : 0u;
        var attached = fgTid != 0 && fgTid != curTid && NativeMethods.AttachThreadInput(curTid, fgTid, true);
        try
        {
            _ = NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_SHOWWINDOW);
            _ = NativeMethods.BringWindowToTop(hwnd);
            _ = NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                _ = NativeMethods.AttachThreadInput(curTid, fgTid, false);
            }
        }
    }

    public void SetDwmTransitionsDisabled(nint hwnd, bool disabled)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        try
        {
            var value = disabled ? 1 : 0;
            var hr = NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_TRANSITIONS_FORCEDISABLED,
                ref value,
                sizeof(int));

            if (hr != 0)
            {
                _logger?.Warn($"DwmSetWindowAttribute(DWMWA_TRANSITIONS_FORCEDISABLED={value}) returned HRESULT 0x{hr:X8} for hwnd 0x{hwnd:X}.");
            }
        }
        catch (Exception ex)
        {
            _logger?.Warn($"DwmSetWindowAttribute failed for hwnd 0x{hwnd:X}: {ex.Message}");
        }
    }
}
