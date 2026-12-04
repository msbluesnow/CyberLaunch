using System.Runtime.InteropServices;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Display;

public sealed unsafe class MonitorService : IMonitorService
{
    private static readonly NativeMethods.MonitorEnumProc EnumMonitorsCallback = OnMonitorEnumerated;
    private readonly ILogger? _logger;
    private bool _disposed;

    public MonitorService(ILogger? logger = null)
    {
        _logger = logger;
    }

    public event EventHandler? DisplaysChanged;

    public IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var monitors = new List<MonitorInfo>();
        var handle = GCHandle.Alloc(monitors);
        try
        {
            NativeMethods.EnumDisplayMonitors(
                nint.Zero,
                null,
                EnumMonitorsCallback,
                GCHandle.ToIntPtr(handle));
        }
        catch (Exception ex)
        {
            _logger?.Error("Failed to enumerate display monitors.", ex);
        }
        finally
        {
            handle.Free();
        }

        return monitors;
    }

    public PointPx GetCursorPositionPx()
    {
        if (NativeMethods.GetCursorPos(out var pt))
        {
            return new PointPx(pt.X, pt.Y);
        }

        return new PointPx(0, 0);
    }

    public bool SetCursorPositionPx(PointPx position)
    {
        return NativeMethods.SetCursorPos(position.X, position.Y);
    }

    public MonitorInfo GetMonitorAtCursor()
    {
        var cursor = GetCursorPositionPx();
        var monitors = GetMonitors();

        var hMonitor = NativeMethods.MonitorFromPoint(
            new NativeMethods.POINT { X = cursor.X, Y = cursor.Y },
            NativeMethods.MONITOR_DEFAULTTONEAREST);

        if (hMonitor != nint.Zero)
        {
            NativeMethods.MONITORINFOEXW mi = default;
            mi.cbSize = (uint)sizeof(NativeMethods.MONITORINFOEXW);
            if (NativeMethods.GetMonitorInfoW(hMonitor, &mi))
            {
                var deviceName = ReadFixedString(mi.szDevice, 32);
                var matched = monitors.FirstOrDefault(m =>
                    m.DeviceName.Equals(deviceName, StringComparison.OrdinalIgnoreCase));
                if (matched is not null)
                {
                    return matched;
                }
            }
        }

        var containing = monitors.FirstOrDefault(m =>
            cursor.X >= m.BoundsPx.Left &&
            cursor.X < m.BoundsPx.Right &&
            cursor.Y >= m.BoundsPx.Top &&
            cursor.Y < m.BoundsPx.Bottom);

        return containing
            ?? monitors.FirstOrDefault(m => m.IsPrimary)
            ?? monitors.FirstOrDefault()
            ?? new MonitorInfo(
                @"\\.\DISPLAY1",
                "Primary Display",
                true,
                new RectPx(0, 0, 1920, 1080),
                new RectPx(0, 0, 1920, 1040),
                96,
                96);
    }

    public MonitorInfo? FindMonitorByDevice(string? deviceName)
    {
        var monitors = GetMonitors();
        if (monitors.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            var exact = monitors.FirstOrDefault(m =>
                m.DeviceName.Equals(deviceName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
            {
                return exact;
            }
        }

        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    public void NotifyDisplayChanged()
    {
        if (_disposed)
        {
            return;
        }

        DisplaysChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _disposed = true;
    }

    private static bool OnMonitorEnumerated(nint hMonitor, nint hdcMonitor, NativeMethods.RECT* lprcMonitor, nint dwData)
    {
        var list = (List<MonitorInfo>?)GCHandle.FromIntPtr(dwData).Target;
        if (list is null)
        {
            return true;
        }

        NativeMethods.MONITORINFOEXW mi = default;
        mi.cbSize = (uint)sizeof(NativeMethods.MONITORINFOEXW);
        if (!NativeMethods.GetMonitorInfoW(hMonitor, &mi))
        {
            return true;
        }

        var deviceName = ReadFixedString(mi.szDevice, 32);
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            deviceName = $@"\\.\DISPLAY{list.Count + 1}";
        }

        var friendlyName = ResolveFriendlyName(deviceName);
        var (dpiX, dpiY) = QueryDpi(hMonitor);

        var boundsPx = new RectPx(
            mi.rcMonitor.Left,
            mi.rcMonitor.Top,
            mi.rcMonitor.Right - mi.rcMonitor.Left,
            mi.rcMonitor.Bottom - mi.rcMonitor.Top);

        var workAreaPx = new RectPx(
            mi.rcWork.Left,
            mi.rcWork.Top,
            mi.rcWork.Right - mi.rcWork.Left,
            mi.rcWork.Bottom - mi.rcWork.Top);

        var isPrimary = (mi.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0;
        list.Add(new MonitorInfo(deviceName, friendlyName, isPrimary, boundsPx, workAreaPx, dpiX, dpiY));
        return true;
    }

    private static (uint dpiX, uint dpiY) QueryDpi(nint hMonitor)
    {
        try
        {
            var hr = NativeMethods.GetDpiForMonitor(
                hMonitor,
                NativeMethods.MDT_EFFECTIVE_DPI,
                out var dpiX,
                out var dpiY);

            if (hr == 0 && dpiX > 0 && dpiY > 0)
            {
                return (dpiX, dpiY);
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }

        return (96, 96);
    }

    private static string ResolveFriendlyName(string deviceName)
    {
        NativeMethods.DISPLAY_DEVICEW dd = default;
        dd.cb = (uint)sizeof(NativeMethods.DISPLAY_DEVICEW);
        if (NativeMethods.EnumDisplayDevicesW(deviceName, 0, &dd, 0))
        {
            var str = ReadFixedString(dd.DeviceString, 128);
            if (!string.IsNullOrWhiteSpace(str))
            {
                return str;
            }
        }

        return deviceName;
    }

    private static string ReadFixedString(char* buffer, int maxLength)
    {
        var length = 0;
        while (length < maxLength && buffer[length] != '\0')
        {
            length++;
        }

        return new string(buffer, 0, length).Trim();
    }
}
