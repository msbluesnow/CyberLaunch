using CyberLaunch.Core.Platform;
using Microsoft.Win32;

namespace CyberLaunch.Platform.Shell;

internal static class ShellTargetResolver
{
    public static (string ResolvedPath, string? DefaultArguments) ResolveAppTarget(
        string rawTarget,
        IBrowserDetector browserDetector)
    {
        var expanded = Environment.ExpandEnvironmentVariables(rawTarget.Trim()).Trim('"');

        if (expanded.Equals("AUTO_DEFAULT_BROWSER", StringComparison.OrdinalIgnoreCase))
        {
            var browser = browserDetector.DetectDefaultBrowser();
            return (ResolveExecutableOnSystem(browser.ExecutablePath) ?? browser.ExecutablePath, browser.Arguments);
        }

        if (expanded.Equals("wt.exe", StringComparison.OrdinalIgnoreCase) ||
            expanded.Equals("wt", StringComparison.OrdinalIgnoreCase))
        {
            var wtPath = FindWindowsTerminal();
            if (wtPath is not null)
            {
                return (wtPath, null);
            }

            var psPath = FindOnPath("powershell.exe")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
            return (File.Exists(psPath) ? psPath : "powershell.exe", null);
        }

        if (expanded.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return (expanded, null);
        }

        var resolved = ResolveExecutableOnSystem(expanded);
        return (resolved ?? expanded, null);
    }

    public static string? FindWindowsTerminal()
    {
        var windowsAppsWt = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Microsoft\WindowsApps\wt.exe");
        if (File.Exists(windowsAppsWt))
        {
            return windowsAppsWt;
        }

        return FindOnPath("wt.exe");
    }

    public static string? ResolveExecutableOnSystem(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return null;
        }

        if (Path.IsPathRooted(target))
        {
            return File.Exists(target) ? target : null;
        }

        if (target.Contains(Path.DirectorySeparatorChar) || target.Contains(Path.AltDirectorySeparatorChar))
        {
            var full = Path.GetFullPath(target);
            return File.Exists(full) ? full : null;
        }

        return FindOnPath(target) ?? FindInAppPathsRegistry(target);
    }

    public static string? FindOnPath(string fileName)
    {
        var candidates = new List<string>();
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            candidates.AddRange(pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps"));
        candidates.Add(Environment.GetFolderPath(Environment.SpecialFolder.System));
        candidates.Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));

        foreach (var dir in candidates)
        {
            try
            {
                var fullPath = Path.Combine(dir, fileName);
                if (File.Exists(fullPath))
                {
                    return fullPath;
                }
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }

        return null;
    }

    private static string? FindInAppPathsRegistry(string fileName)
    {
        var exeName = Path.HasExtension(fileName) ? fileName : $"{fileName}.exe";
        var subKey = $@"Software\Microsoft\Windows\CurrentVersion\App Paths\{exeName}";

        try
        {
            using var hkcu = Registry.CurrentUser.OpenSubKey(subKey, writable: false);
            var val = hkcu?.GetValue(null) as string;
            if (!string.IsNullOrWhiteSpace(val))
            {
                var expanded = Environment.ExpandEnvironmentVariables(val.Trim('"'));
                if (File.Exists(expanded))
                {
                    return expanded;
                }
            }

            using var hklm = Registry.LocalMachine.OpenSubKey(subKey, writable: false);
            val = hklm?.GetValue(null) as string;
            if (!string.IsNullOrWhiteSpace(val))
            {
                var expanded = Environment.ExpandEnvironmentVariables(val.Trim('"'));
                if (File.Exists(expanded))
                {
                    return expanded;
                }
            }
        }
        catch
        {
            // Ignore registry access failures.
        }

        return null;
    }
}
