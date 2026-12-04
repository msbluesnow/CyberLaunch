using System.Diagnostics;
using System.Runtime.InteropServices;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;
using Microsoft.Win32;

namespace CyberLaunch.Platform.Shell;

public sealed unsafe class TaskbarAppsDiscoveryService : ITaskbarAppsDiscoveryService
{
    private const string TaskbandRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband";

    private static readonly HashSet<string> IgnoredShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "Windows.UI.Core.CoreWindow",
        "DV2ControlHost",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland"
    };

    private static readonly HashSet<string> IgnoredProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CyberLaunch.App",
        "SearchHost",
        "StartMenuExperienceHost",
        "ShellExperienceHost",
        "TextInputHost",
        "LockApp"
    };

    private readonly ILogger? _logger;

    public TaskbarAppsDiscoveryService(ILogger? logger = null)
    {
        _logger = logger;
    }

    public IReadOnlyList<DiscoveredTaskbarApp> GetTaskbarApps()
    {
        var results = new List<DiscoveredTaskbarApp>();

        try
        {
            results.AddRange(CollectRunningApps());
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Failed to enumerate running taskbar applications: {ex.Message}");
        }

        try
        {
            results.AddRange(CollectPinnedApps());
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Failed to enumerate pinned taskbar applications: {ex.Message}");
        }

        return results;
    }

    private List<DiscoveredTaskbarApp> CollectRunningApps()
    {
        var currentPid = (uint)Environment.ProcessId;
        var grouped = new Dictionary<string, (DiscoveredTaskbarApp App, int WindowCount)>(StringComparer.OrdinalIgnoreCase);

        NativeMethods.EnumWindowsProc callback = (hwnd, lParam) =>
        {
            try
            {
                if (!IsEligibleTaskbarWindow(hwnd))
                {
                    return true;
                }

                _ = NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
                if (pid == 0 || pid == currentPid)
                {
                    return true;
                }

                var title = ReadWindowText(hwnd);
                if (string.IsNullOrWhiteSpace(title))
                {
                    return true;
                }

                var className = ReadClassName(hwnd);
                if (IgnoredShellClasses.Contains(className))
                {
                    return true;
                }

                var candidate = ResolveRunningWindowCandidate(hwnd, pid, title, className);
                if (candidate is null)
                {
                    return true;
                }

                var key = TaskbandFavoritesParser.BuildDeduplicationKey(
                    candidate.ActionType,
                    candidate.Target,
                    candidate.Arguments);

                if (grouped.TryGetValue(key, out var existing))
                {
                    var count = existing.WindowCount + 1;
                    var baseTitle = existing.App.Subtitle ?? title;
                    var subtitle = count > 1
                        ? $"{StripWindowCountSuffix(baseTitle)} (+{count - 1})"
                        : baseTitle;
                    grouped[key] = (existing.App with { Subtitle = subtitle }, count);
                }
                else
                {
                    grouped[key] = (candidate, 1);
                }
            }
            catch
            {
                // Skip individual inaccessible/protected windows cleanly.
            }

            return true;
        };

        _ = NativeMethods.EnumWindows(callback, nint.Zero);
        GC.KeepAlive(callback);

        return grouped.Values
            .Select(entry => entry.App)
            .OrderBy(app => app.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static bool IsEligibleTaskbarWindow(nint hwnd)
    {
        if (!NativeMethods.IsWindowVisible(hwnd))
        {
            return false;
        }

        if (NativeMethods.GetWindowTextLengthW(hwnd) <= 0)
        {
            return false;
        }

        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 &&
            cloaked != 0)
        {
            return false;
        }

        var exStyle = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        if ((exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0)
        {
            return false;
        }

        var isAppWindow = (exStyle & NativeMethods.WS_EX_APPWINDOW) != 0;
        if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 && !isAppWindow)
        {
            return false;
        }

        if (NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != nint.Zero && !isAppWindow)
        {
            return false;
        }

        return true;
    }

    private static DiscoveredTaskbarApp? ResolveRunningWindowCandidate(
        nint hwnd,
        uint pid,
        string windowTitle,
        string className)
    {
        var exePath = TryGetProcessImagePath(pid);
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return null;
        }

        var processFileName = Path.GetFileNameWithoutExtension(exePath);
        if (IgnoredProcessNames.Contains(processFileName))
        {
            return null;
        }

        // File Explorer windows -> canonical OpenFolder target
        if (processFileName.Equals("explorer", StringComparison.OrdinalIgnoreCase))
        {
            if (!className.Equals("CabinetWClass", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return new DiscoveredTaskbarApp(
                DisplayName: "Проводник",
                Target: "shell:MyComputerFolder",
                Arguments: string.Empty,
                WorkingDirectory: string.Empty,
                ActionType: ActionType.OpenFolder,
                Source: TaskbarAppSource.Running,
                Subtitle: windowTitle,
                IconTarget: "shell:MyComputerFolder");
        }

        // UWP / Store apps hosted inside ApplicationFrameHost.exe
        if (processFileName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
        {
            var hostedPid = FindHostedChildPid(hwnd, pid);
            if (hostedPid != 0)
            {
                var aumid = TryGetProcessAumid(hostedPid);
                if (!string.IsNullOrWhiteSpace(aumid))
                {
                    var shellTarget = $"shell:AppsFolder\\{aumid}";
                    return new DiscoveredTaskbarApp(
                        DisplayName: CleanDisplayName(windowTitle, aumid),
                        Target: shellTarget,
                        Arguments: string.Empty,
                        WorkingDirectory: string.Empty,
                        ActionType: ActionType.LaunchApp,
                        Source: TaskbarAppSource.Running,
                        Subtitle: windowTitle,
                        IconTarget: shellTarget);
                }

                var childExe = TryGetProcessImagePath(hostedPid);
                if (!string.IsNullOrWhiteSpace(childExe))
                {
                    exePath = childExe;
                    processFileName = Path.GetFileNameWithoutExtension(childExe);
                }
            }
            else
            {
                return null;
            }
        }

        // MSIX / packaged Win32 apps under WindowsApps -> launch via shell:AppsFolder\<AUMID> to avoid ACL errors
        if (exePath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
        {
            var aumid = TryGetProcessAumid(pid);
            if (!string.IsNullOrWhiteSpace(aumid))
            {
                var shellTarget = $"shell:AppsFolder\\{aumid}";
                var label = ResolveFriendlyAppName(exePath, processFileName, windowTitle);
                return new DiscoveredTaskbarApp(
                    DisplayName: label,
                    Target: shellTarget,
                    Arguments: string.Empty,
                    WorkingDirectory: string.Empty,
                    ActionType: ActionType.LaunchApp,
                    Source: TaskbarAppSource.Running,
                    Subtitle: windowTitle,
                    IconTarget: shellTarget);
            }
        }

        var friendlyName = ResolveFriendlyAppName(exePath, processFileName, windowTitle);
        return new DiscoveredTaskbarApp(
            DisplayName: friendlyName,
            Target: exePath,
            Arguments: string.Empty,
            WorkingDirectory: Path.GetDirectoryName(exePath) ?? string.Empty,
            ActionType: ActionType.LaunchApp,
            Source: TaskbarAppSource.Running,
            Subtitle: windowTitle,
            IconTarget: exePath);
    }

    private List<DiscoveredTaskbarApp> CollectPinnedApps()
    {
        var results = new List<DiscoveredTaskbarApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(DiscoveredTaskbarApp? candidate)
        {
            if (candidate is null || string.IsNullOrWhiteSpace(candidate.Target))
            {
                return;
            }

            var key = TaskbandFavoritesParser.BuildDeduplicationKey(
                candidate.ActionType,
                candidate.Target,
                candidate.Arguments);
            if (seen.Add(key))
            {
                results.Add(candidate);
            }
        }

        // 1. Primary: HKCU\...\Explorer\Taskband\Favorites (preserves exact taskbar order + includes UWP/MSIX apps)
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(TaskbandRegistryPath, writable: false);
            if (key?.GetValue("Favorites") is byte[] favoritesBlob && favoritesBlob.Length > 0)
            {
                var pidls = TaskbandFavoritesParser.ExtractPidlRecords(favoritesBlob);
                foreach (var pidlBytes in pidls)
                {
                    TryAdd(ResolvePinnedPidl(pidlBytes));
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Failed reading Taskband\\Favorites: {ex.Message}");
        }

        // 2. Supplemental: User Pinned\TaskBar\*.lnk shortcuts (catches any .lnk not decoded from Favorites)
        var pinnedDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

        if (Directory.Exists(pinnedDir))
        {
            foreach (var lnkPath in Directory.EnumerateFiles(pinnedDir, "*.lnk", SearchOption.TopDirectoryOnly))
            {
                TryAdd(ResolvePinnedShortcut(lnkPath, null));
            }
        }

        return results;
    }

    private static DiscoveredTaskbarApp? ResolvePinnedPidl(byte[] pidlBytes)
    {
        var ptr = Marshal.AllocCoTaskMem(pidlBytes.Length);
        try
        {
            Marshal.Copy(pidlBytes, 0, ptr, pidlBytes.Length);

            var displayName = TryGetShellName(ptr, NativeMethods.SIGDN_NORMALDISPLAY);
            var filePath = TryGetShellName(ptr, NativeMethods.SIGDN_FILESYSPATH);

            if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
            {
                if (filePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    return ResolvePinnedShortcut(filePath, displayName);
                }

                var label = CleanDisplayName(displayName, Path.GetFileNameWithoutExtension(filePath));
                return new DiscoveredTaskbarApp(
                    DisplayName: label,
                    Target: filePath,
                    Arguments: string.Empty,
                    WorkingDirectory: Path.GetDirectoryName(filePath) ?? string.Empty,
                    ActionType: ActionType.LaunchApp,
                    Source: TaskbarAppSource.Pinned,
                    Subtitle: Path.GetFileName(filePath),
                    IconTarget: filePath);
            }

            var parsingName = TryGetShellName(ptr, NativeMethods.SIGDN_DESKTOPABSOLUTEPARSING);
            var aumid = ExtractAumid(parsingName) ?? TaskbandFavoritesParser.TryExtractAumidFromUtf16(pidlBytes);

            if (!string.IsNullOrWhiteSpace(aumid))
            {
                if (aumid.Equals("Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase))
                {
                    return new DiscoveredTaskbarApp(
                        DisplayName: string.IsNullOrWhiteSpace(displayName) ? "Проводник" : displayName,
                        Target: "shell:MyComputerFolder",
                        Arguments: string.Empty,
                        WorkingDirectory: string.Empty,
                        ActionType: ActionType.OpenFolder,
                        Source: TaskbarAppSource.Pinned,
                        Subtitle: "Закреплено на панели задач",
                        IconTarget: "shell:MyComputerFolder");
                }

                var shellTarget = $"shell:AppsFolder\\{aumid}";
                var label = CleanDisplayName(displayName, GuessNameFromAumid(aumid));
                return new DiscoveredTaskbarApp(
                    DisplayName: label,
                    Target: shellTarget,
                    Arguments: string.Empty,
                    WorkingDirectory: string.Empty,
                    ActionType: ActionType.LaunchApp,
                    Source: TaskbarAppSource.Pinned,
                    Subtitle: "Закреплено на панели задач (Store/MSIX)",
                    IconTarget: shellTarget);
            }

            return null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    private static DiscoveredTaskbarApp? ResolvePinnedShortcut(string lnkPath, string? shellDisplayName)
    {
        var fallbackName = Path.GetFileNameWithoutExtension(lnkPath);
        if (fallbackName.Equals("File Explorer", StringComparison.OrdinalIgnoreCase))
        {
            return new DiscoveredTaskbarApp(
                DisplayName: string.IsNullOrWhiteSpace(shellDisplayName) ? "Проводник" : shellDisplayName,
                Target: "shell:MyComputerFolder",
                Arguments: string.Empty,
                WorkingDirectory: string.Empty,
                ActionType: ActionType.OpenFolder,
                Source: TaskbarAppSource.Pinned,
                Subtitle: "Закреплено на панели задач",
                IconTarget: "shell:MyComputerFolder");
        }

        var resolved = ShellLinkResolver.TryResolve(lnkPath);
        var label = CleanDisplayName(shellDisplayName, fallbackName);

        if (resolved is { } link && !string.IsNullOrWhiteSpace(link.TargetPath))
        {
            if (Path.GetFileName(link.TargetPath).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(link.Arguments))
            {
                return new DiscoveredTaskbarApp(
                    DisplayName: label,
                    Target: "shell:MyComputerFolder",
                    Arguments: string.Empty,
                    WorkingDirectory: string.Empty,
                    ActionType: ActionType.OpenFolder,
                    Source: TaskbarAppSource.Pinned,
                    Subtitle: "Закреплено на панели задач",
                    IconTarget: "shell:MyComputerFolder");
            }

            if (File.Exists(link.TargetPath) &&
                !link.TargetPath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
            {
                return new DiscoveredTaskbarApp(
                    DisplayName: label,
                    Target: link.TargetPath,
                    Arguments: link.Arguments,
                    WorkingDirectory: !string.IsNullOrWhiteSpace(link.WorkingDirectory)
                        ? link.WorkingDirectory
                        : Path.GetDirectoryName(link.TargetPath) ?? string.Empty,
                    ActionType: ActionType.LaunchApp,
                    Source: TaskbarAppSource.Pinned,
                    Subtitle: string.IsNullOrWhiteSpace(link.Arguments)
                        ? Path.GetFileName(link.TargetPath)
                        : $"{Path.GetFileName(link.TargetPath)} {link.Arguments}",
                    IconTarget: link.TargetPath);
            }
        }

        // Virtual/MSIX .lnk shortcut where IShellLink target is empty or inside WindowsApps
        return new DiscoveredTaskbarApp(
            DisplayName: label,
            Target: lnkPath,
            Arguments: string.Empty,
            WorkingDirectory: string.Empty,
            ActionType: ActionType.LaunchApp,
            Source: TaskbarAppSource.Pinned,
            Subtitle: "Закреплено на панели задач",
            IconTarget: lnkPath);
    }

    private static string? TryGetShellName(nint pidl, uint sigdn)
    {
        if (NativeMethods.SHGetNameFromIDList(pidl, sigdn, out var namePtr) != 0 || namePtr == nint.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(namePtr);
        }
        finally
        {
            NativeMethods.CoTaskMemFree(namePtr);
        }
    }

    private static string? ExtractAumid(string? parsingName)
    {
        if (string.IsNullOrWhiteSpace(parsingName))
        {
            return null;
        }

        var trimmed = parsingName.Trim();
        if (trimmed.Contains('!'))
        {
            var slash = trimmed.LastIndexOf('\\');
            return slash >= 0 && slash + 1 < trimmed.Length ? trimmed[(slash + 1)..] : trimmed;
        }

        return null;
    }

    private static string GuessNameFromAumid(string aumid)
    {
        var bang = aumid.IndexOf('!');
        var pkg = bang > 0 ? aumid[..bang] : aumid;
        var underscore = pkg.IndexOf('_');
        var raw = underscore > 0 ? pkg[..underscore] : pkg;
        var dot = raw.LastIndexOf('.');
        return dot >= 0 && dot + 1 < raw.Length ? raw[(dot + 1)..] : raw;
    }

    private static uint FindHostedChildPid(nint parentHwnd, uint hostPid)
    {
        uint foundPid = 0;
        NativeMethods.EnumWindowsProc childProc = (childHwnd, lParam) =>
        {
            _ = NativeMethods.GetWindowThreadProcessId(childHwnd, out var childPid);
            if (childPid != 0 && childPid != hostPid)
            {
                foundPid = childPid;
                return false;
            }

            return true;
        };

        _ = NativeMethods.EnumChildWindows(parentHwnd, childProc, nint.Zero);
        GC.KeepAlive(childProc);
        return foundPid;
    }

    private static string? TryGetProcessImagePath(uint pid)
    {
        var hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == nint.Zero)
        {
            return null;
        }

        try
        {
            uint capacity = 1024;
            var buf = stackalloc char[(int)capacity];
            return NativeMethods.QueryFullProcessImageNameW(hProc, 0, buf, ref capacity) && capacity > 0
                ? new string(buf, 0, (int)capacity)
                : null;
        }
        finally
        {
            _ = NativeMethods.CloseHandle(hProc);
        }
    }

    private static string? TryGetProcessAumid(uint pid)
    {
        var hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == nint.Zero)
        {
            return null;
        }

        try
        {
            uint length = 260;
            var buf = stackalloc char[(int)length];
            var rc = NativeMethods.GetApplicationUserModelId(hProc, ref length, buf);
            if (rc == 0 && length > 1)
            {
                return new string(buf, 0, (int)length - 1);
            }

            return null;
        }
        finally
        {
            _ = NativeMethods.CloseHandle(hProc);
        }
    }

    private static string ReadWindowText(nint hwnd)
    {
        var len = NativeMethods.GetWindowTextLengthW(hwnd);
        if (len <= 0)
        {
            return string.Empty;
        }

        var capacity = Math.Min(len + 1, 512);
        var buf = stackalloc char[capacity];
        var copied = NativeMethods.GetWindowTextW(hwnd, buf, capacity);
        return copied > 0 ? new string(buf, 0, copied).Trim() : string.Empty;
    }

    private static string ReadClassName(nint hwnd)
    {
        var buf = stackalloc char[256];
        var copied = NativeMethods.GetClassNameW(hwnd, buf, 256);
        return copied > 0 ? new string(buf, 0, copied) : string.Empty;
    }

    private static string ResolveFriendlyAppName(string exePath, string processFileName, string windowTitle)
    {
        try
        {
            if (File.Exists(exePath))
            {
                var info = FileVersionInfo.GetVersionInfo(exePath);
                var candidate = !string.IsNullOrWhiteSpace(info.FileDescription)
                    ? info.FileDescription
                    : info.ProductName;

                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    var trimmed = candidate.Trim();
                    if (trimmed.Length <= 40 && !trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        return trimmed;
                    }
                }
            }
        }
        catch
        {
            // Fall back to process filename.
        }

        return CleanDisplayName(processFileName, windowTitle);
    }

    private static string CleanDisplayName(string? primary, string fallback)
    {
        var text = string.IsNullOrWhiteSpace(primary) ? fallback : primary;
        text = text.Trim();
        if (text.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^4].Trim();
        }

        return string.IsNullOrWhiteSpace(text) ? "Приложение" : text;
    }

    private static string StripWindowCountSuffix(string text)
    {
        var idx = text.LastIndexOf(" (+", StringComparison.Ordinal);
        return idx > 0 && text.EndsWith(')') ? text[..idx] : text;
    }
}
