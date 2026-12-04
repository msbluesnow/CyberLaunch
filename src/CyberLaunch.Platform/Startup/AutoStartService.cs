using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Platform;
using Microsoft.Win32;

namespace CyberLaunch.Platform.Startup;

public sealed class AutoStartService : IAutoStartService
{
    private const string RunSubKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "CyberLaunch";

    private readonly ILogger? _logger;

    public AutoStartService(ILogger? logger = null)
    {
        _logger = logger;
    }

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunSubKeyPath, writable: false);
            var value = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Failed to read auto-start registry value: {ex.Message}");
            return false;
        }
    }

    public void SetEnabled(bool enabled, string executablePath)
    {
        try
        {
            if (enabled)
            {
                if (string.IsNullOrWhiteSpace(executablePath))
                {
                    return;
                }

                var normalizedPath = NormalizeExecutablePath(executablePath);
                using var key = Registry.CurrentUser.CreateSubKey(RunSubKeyPath, writable: true);
                key?.SetValue(ValueName, $"\"{normalizedPath}\" --background", RegistryValueKind.String);
                _logger?.Info($"Auto-start enabled: \"{normalizedPath}\" --background");
            }
            else
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunSubKeyPath, writable: true);
                key?.DeleteValue(ValueName, throwOnMissingValue: false);
                _logger?.Info("Auto-start disabled.");
            }
        }
        catch (Exception ex)
        {
            _logger?.Error($"Failed to update auto-start setting (enabled={enabled}).", ex);
        }
    }

    private static string NormalizeExecutablePath(string executablePath)
    {
        var trimmed = executablePath.Trim().Trim('"');
        if (trimmed.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            var exeCandidate = Path.ChangeExtension(trimmed, ".exe");
            if (File.Exists(exeCandidate))
            {
                return exeCandidate;
            }

            if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
            {
                return Environment.ProcessPath;
            }
        }

        return trimmed;
    }
}
