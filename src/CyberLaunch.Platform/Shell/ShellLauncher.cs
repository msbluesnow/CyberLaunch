using System.ComponentModel;
using System.Diagnostics;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Input;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Shell;

public sealed unsafe class ShellLauncher : IShellLauncher
{
    private readonly IBrowserDetector _browserDetector;
    private readonly ISystemCommandExecutor _systemCommandExecutor;
    private readonly ILogger? _logger;

    public ShellLauncher(
        IBrowserDetector? browserDetector = null,
        ISystemCommandExecutor? systemCommandExecutor = null,
        ILogger? logger = null)
    {
        _logger = logger;
        _browserDetector = browserDetector ?? new BrowserDetector(logger);
        _systemCommandExecutor = systemCommandExecutor ?? new SystemCommandExecutor(logger);
    }

    public ActionExecutionResult Execute(SliceItem item) => Execute(item, runAsAdmin: false);

    public ActionExecutionResult Execute(SliceItem item, bool runAsAdmin)
    {
        if (item is null)
        {
            return new ActionExecutionResult(false, "Slice item is null.", ActionFailureKind.InvalidTarget);
        }

        try
        {
            return item.ActionType switch
            {
                ActionType.LaunchApp => LaunchApp(item, runAsAdmin),
                ActionType.OpenFolder => OpenFolder(item),
                ActionType.OpenUrl => OpenUrl(item),
                ActionType.SystemCommand => ExecuteSystemCommand(item),
                ActionType.SendShortcut => SendShortcut(item),
                ActionType.Submenu => new ActionExecutionResult(
                    false,
                    "Submenu items are navigated in-place.",
                    ActionFailureKind.InvalidTarget,
                    item.Target),
                ActionType.Empty => new ActionExecutionResult(
                    false,
                    "Empty slot has no executable action.",
                    ActionFailureKind.InvalidTarget,
                    item.Target),
                _ => new ActionExecutionResult(
                    false,
                    $"Unsupported action type: {item.ActionType}",
                    ActionFailureKind.InvalidTarget,
                    item.Target)
            };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            _logger?.Info($"Launch cancelled by user (UAC declined) for slice '{item.Label}'.");
            return new ActionExecutionResult(true, null);
        }
        catch (Win32Exception ex)
        {
            var failureKind = ex.NativeErrorCode switch
            {
                2 or 3 or 1155 => ActionFailureKind.TargetNotFound,
                5 => ActionFailureKind.AccessDenied,
                _ => ActionFailureKind.ExecutionError
            };

            var target = string.IsNullOrWhiteSpace(item.Target)
                ? item.ActionType.ToString()
                : Environment.ExpandEnvironmentVariables(item.Target.Trim()).Trim('"');

            _logger?.Error(
                $"Win32 error ({ex.NativeErrorCode}) executing slice '{item.Label}' ({item.ActionType}) for '{target}'.",
                ex);
            return new ActionExecutionResult(false, ex.Message, failureKind, target);
        }
        catch (Exception ex)
        {
            _logger?.Error($"Failed to execute slice '{item.Label}' ({item.ActionType}).", ex);
            return new ActionExecutionResult(false, ex.Message, ActionFailureKind.ExecutionError, item.Target);
        }
    }

    private ActionExecutionResult LaunchApp(SliceItem item, bool runAsAdmin)
    {
        if (string.IsNullOrWhiteSpace(item.Target))
        {
            return new ActionExecutionResult(
                false,
                "Application target is empty.",
                ActionFailureKind.InvalidTarget,
                item.Target);
        }

        var (resolvedTarget, defaultArgs) = ShellTargetResolver.ResolveAppTarget(item.Target, _browserDetector);
        var isShellTarget = resolvedTarget.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
        if (!isShellTarget &&
            !resolvedTarget.Equals("AUTO_DEFAULT_BROWSER", StringComparison.OrdinalIgnoreCase))
        {
            var existsOnDisk = File.Exists(resolvedTarget) ||
                               ShellTargetResolver.ResolveExecutableOnSystem(resolvedTarget) is not null ||
                               Directory.Exists(resolvedTarget);

            if (!existsOnDisk && Path.IsPathRooted(resolvedTarget))
            {
                _logger?.Warn($"Launch target not found: {resolvedTarget}");
                return new ActionExecutionResult(
                    false,
                    $"Target not found: {resolvedTarget}",
                    ActionFailureKind.TargetNotFound,
                    resolvedTarget);
            }
        }

        var args = !string.IsNullOrWhiteSpace(item.Arguments)
            ? Environment.ExpandEnvironmentVariables(item.Arguments)
            : defaultArgs ?? string.Empty;

        ProcessStartInfo psi;
        if (isShellTarget)
        {
            psi = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = string.IsNullOrWhiteSpace(args) ? resolvedTarget : $"{resolvedTarget} {args}",
                UseShellExecute = true
            };
        }
        else
        {
            psi = new ProcessStartInfo
            {
                FileName = resolvedTarget,
                Arguments = args,
                UseShellExecute = true
            };

            if (runAsAdmin)
            {
                psi.Verb = "runas";
            }
        }

        if (!string.IsNullOrWhiteSpace(item.WorkingDirectory))
        {
            var expandedDir = Environment.ExpandEnvironmentVariables(item.WorkingDirectory.Trim());
            if (Directory.Exists(expandedDir))
            {
                psi.WorkingDirectory = expandedDir;
            }
        }
        else if (!resolvedTarget.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) &&
                 !resolvedTarget.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) &&
                 Path.IsPathRooted(resolvedTarget))
        {
            var dir = Path.GetDirectoryName(resolvedTarget);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                psi.WorkingDirectory = dir;
            }
        }

        using var process = Process.Start(psi);
        return new ActionExecutionResult(true, null);
    }

    private static ActionExecutionResult OpenFolder(SliceItem item)
    {
        var raw = string.IsNullOrWhiteSpace(item.Target)
            ? "shell:MyComputerFolder"
            : Environment.ExpandEnvironmentVariables(item.Target.Trim()).Trim('"');

        if (raw.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            using var shellProc = Process.Start(new ProcessStartInfo("explorer.exe", raw) { UseShellExecute = true });
            return new ActionExecutionResult(true, null);
        }

        if (!Directory.Exists(raw))
        {
            return new ActionExecutionResult(
                false,
                $"Folder not found: {raw}",
                ActionFailureKind.TargetNotFound,
                raw);
        }

        using var proc = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{raw}\"") { UseShellExecute = true });
        return new ActionExecutionResult(true, null);
    }

    private static ActionExecutionResult OpenUrl(SliceItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Target))
        {
            return new ActionExecutionResult(
                false,
                "URL target is empty.",
                ActionFailureKind.InvalidTarget,
                item.Target);
        }

        var url = item.Target.Trim();
        if (!url.Contains("://", StringComparison.Ordinal) &&
            !url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            url = $"https://{url}";
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme is "http" or "https" && string.IsNullOrWhiteSpace(uri.Host)))
        {
            return new ActionExecutionResult(
                false,
                $"Invalid URL: {item.Target}",
                ActionFailureKind.InvalidTarget,
                item.Target);
        }

        using var proc = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        return new ActionExecutionResult(true, null);
    }

    private ActionExecutionResult ExecuteSystemCommand(SliceItem item)
    {
        if (!Enum.TryParse<SystemCommandKind>(item.Target?.Trim(), ignoreCase: true, out var command) ||
            !Enum.IsDefined(command))
        {
            return new ActionExecutionResult(
                false,
                $"Unknown system command: '{item.Target}'.",
                ActionFailureKind.InvalidTarget,
                item.Target);
        }

        return _systemCommandExecutor.Execute(command);
    }

    private static ActionExecutionResult SendShortcut(SliceItem item)
    {
        if (!HotkeyParser.TryParse(item.Target, out var descriptor))
        {
            return new ActionExecutionResult(
                false,
                $"Invalid shortcut: '{item.Target}'.",
                ActionFailureKind.InvalidTarget,
                item.Target);
        }

        const ushort vkShift = 0x10;
        const ushort vkControl = 0x11;
        const ushort vkMenu = 0x12;
        const ushort vkLWin = 0x5B;

        var keys = new List<(ushort Vk, bool Extended)>(5);
        if (descriptor.Ctrl) keys.Add((vkControl, false));
        if (descriptor.Alt) keys.Add((vkMenu, false));
        if (descriptor.Shift) keys.Add((vkShift, false));
        if (descriptor.Win) keys.Add((vkLWin, true));
        keys.Add(((ushort)descriptor.VirtualKey, false));

        var total = keys.Count * 2;
        var inputs = stackalloc NativeMethods.INPUT[total];

        for (var i = 0; i < keys.Count; i++)
        {
            inputs[i] = CreateKeyInput(keys[i].Vk, keys[i].Extended, keyUp: false);
        }

        for (var i = 0; i < keys.Count; i++)
        {
            var reverse = keys[keys.Count - 1 - i];
            inputs[keys.Count + i] = CreateKeyInput(reverse.Vk, reverse.Extended, keyUp: true);
        }

        var sent = NativeMethods.SendInput((uint)total, inputs, sizeof(NativeMethods.INPUT));
        return sent == total
            ? new ActionExecutionResult(true, null)
            : new ActionExecutionResult(
                false,
                "SendInput did not inject all key events.",
                ActionFailureKind.ExecutionError,
                item.Target);
    }

    public ActionExecutionResult OpenContainingFolder(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return new ActionExecutionResult(false, "Target path is empty.", ActionFailureKind.InvalidTarget, targetPath);
        }

        var expanded = Environment.ExpandEnvironmentVariables(targetPath.Trim()).Trim('"').Trim();
        if (string.IsNullOrWhiteSpace(expanded))
        {
            return new ActionExecutionResult(false, "Target path is empty.", ActionFailureKind.InvalidTarget, targetPath);
        }

        try
        {
            if (expanded.Equals("AUTO_DEFAULT_BROWSER", StringComparison.OrdinalIgnoreCase))
            {
                var browser = _browserDetector.DetectDefaultBrowser();
                var browserExe = ShellTargetResolver.ResolveExecutableOnSystem(browser.ExecutablePath) ?? browser.ExecutablePath;
                if (!string.IsNullOrWhiteSpace(browserExe) && File.Exists(browserExe))
                {
                    return StartExplorerSelect(browserExe);
                }
            }

            if (expanded.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                return new ActionExecutionResult(
                    false,
                    $"Virtual shell target has no containing folder on disk: {expanded}",
                    ActionFailureKind.InvalidTarget,
                    expanded);
            }

            if (expanded.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(expanded))
            {
                var resolvedLink = ShellLinkResolver.TryResolve(expanded);
                if (resolvedLink is { } link && !string.IsNullOrWhiteSpace(link.TargetPath))
                {
                    var linkTarget = Environment.ExpandEnvironmentVariables(link.TargetPath.Trim()).Trim('"').Trim();
                    if (File.Exists(linkTarget))
                    {
                        return StartExplorerSelect(linkTarget);
                    }
                }

                return StartExplorerSelect(expanded);
            }

            if (Directory.Exists(expanded))
            {
                var dirArg = expanded.Length > 3
                    ? expanded.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    : expanded;
                using var dirProc = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dirArg}\"")
                {
                    UseShellExecute = true
                });
                return new ActionExecutionResult(true, null);
            }

            if (File.Exists(expanded))
            {
                return StartExplorerSelect(expanded);
            }

            var systemResolved = ShellTargetResolver.ResolveExecutableOnSystem(expanded);
            if (systemResolved is null &&
                !Path.IsPathRooted(expanded) &&
                !expanded.Contains(Path.DirectorySeparatorChar) &&
                !expanded.Contains(Path.AltDirectorySeparatorChar) &&
                !Path.HasExtension(expanded))
            {
                systemResolved = ShellTargetResolver.ResolveExecutableOnSystem($"{expanded}.exe");
            }

            if (!string.IsNullOrWhiteSpace(systemResolved) && File.Exists(systemResolved))
            {
                return StartExplorerSelect(systemResolved);
            }

            _logger?.Warn($"Containing folder target not found: {expanded}");
            return new ActionExecutionResult(
                false,
                $"Target not found: {expanded}",
                ActionFailureKind.TargetNotFound,
                expanded);
        }
        catch (Win32Exception ex)
        {
            var failureKind = ex.NativeErrorCode switch
            {
                2 or 3 or 1155 => ActionFailureKind.TargetNotFound,
                5 => ActionFailureKind.AccessDenied,
                _ => ActionFailureKind.ExecutionError
            };

            _logger?.Error($"Win32 error ({ex.NativeErrorCode}) opening containing folder for '{expanded}'.", ex);
            return new ActionExecutionResult(false, ex.Message, failureKind, expanded);
        }
        catch (Exception ex)
        {
            _logger?.Error($"Failed to open containing folder for '{expanded}'.", ex);
            return new ActionExecutionResult(false, ex.Message, ActionFailureKind.ExecutionError, expanded);
        }
    }

    private static ActionExecutionResult StartExplorerSelect(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        using var proc = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{fullPath}\"")
        {
            UseShellExecute = true
        });
        return new ActionExecutionResult(true, null);
    }

    private static NativeMethods.INPUT CreateKeyInput(ushort vk, bool extended, bool keyUp)
    {
        uint flags = 0;
        if (extended) flags |= NativeMethods.KEYEVENTF_EXTENDEDKEY;
        if (keyUp) flags |= NativeMethods.KEYEVENTF_KEYUP;

        return new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            u = new NativeMethods.INPUTUNION
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = vk,
                    wScan = 0,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = 0
                }
            }
        };
    }
}
