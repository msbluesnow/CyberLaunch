using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Platform;
using Microsoft.Win32;

namespace CyberLaunch.Platform.Shell;

public sealed class BrowserDetector : IBrowserDetector
{
    private readonly ILogger? _logger;

    public BrowserDetector(ILogger? logger = null)
    {
        _logger = logger;
    }

    public DetectedBrowserInfo DetectDefaultBrowser()
    {
        try
        {
            var progId = ReadUserChoiceProgId(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice")
                ?? ReadUserChoiceProgId(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\http\UserChoice");

            if (!string.IsNullOrWhiteSpace(progId))
            {
                var command = ReadOpenCommand(progId);
                var exePath = ExtractExecutablePath(command);
                if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                {
                    var name = MapFriendlyName(progId, exePath);
                    return new DetectedBrowserInfo(name, exePath, null);
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Failed to detect default browser from registry: {ex.Message}");
        }

        foreach (var (name, candidate) in GetCommonBrowserCandidates())
        {
            var expanded = Environment.ExpandEnvironmentVariables(candidate);
            if (File.Exists(expanded))
            {
                return new DetectedBrowserInfo(name, expanded, null);
            }
        }

        return new DetectedBrowserInfo("Edge", "msedge.exe", null);
    }

    private static string? ReadUserChoiceProgId(string subKeyPath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: false);
        return key?.GetValue("ProgId") as string;
    }

    private static string? ReadOpenCommand(string progId)
    {
        using var hkcrKey = Registry.ClassesRoot.OpenSubKey($@"{progId}\shell\open\command", writable: false);
        if (hkcrKey?.GetValue(null) is string hkcrVal && !string.IsNullOrWhiteSpace(hkcrVal))
        {
            return hkcrVal;
        }

        using var hkcuKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{progId}\shell\open\command", writable: false);
        if (hkcuKey?.GetValue(null) is string hkcuVal && !string.IsNullOrWhiteSpace(hkcuVal))
        {
            return hkcuVal;
        }

        using var hklmKey = Registry.LocalMachine.OpenSubKey($@"Software\Classes\{progId}\shell\open\command", writable: false);
        return hklmKey?.GetValue(null) as string;
    }

    internal static string? ExtractExecutablePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        var trimmed = command.Trim();
        string rawPath;

        if (trimmed.StartsWith('"'))
        {
            var closingQuote = trimmed.IndexOf('"', 1);
            if (closingQuote <= 1)
            {
                return null;
            }

            rawPath = trimmed[1..closingQuote];
        }
        else
        {
            var exeIndex = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIndex >= 0)
            {
                rawPath = trimmed[..(exeIndex + 4)];
            }
            else
            {
                var spaceIndex = trimmed.IndexOf(' ');
                rawPath = spaceIndex > 0 ? trimmed[..spaceIndex] : trimmed;
            }
        }

        return Environment.ExpandEnvironmentVariables(rawPath.Trim());
    }

    private static string MapFriendlyName(string progId, string exePath)
    {
        var fileName = Path.GetFileNameWithoutExtension(exePath);
        var combined = $"{progId} {fileName}".ToUpperInvariant();

        if (combined.Contains("MSEDGE", StringComparison.Ordinal)) return "Edge";
        if (combined.Contains("CHROME", StringComparison.Ordinal)) return "Chrome";
        if (combined.Contains("FIREFOX", StringComparison.Ordinal)) return "Firefox";
        if (combined.Contains("BRAVE", StringComparison.Ordinal)) return "Brave";
        if (combined.Contains("OPERA", StringComparison.Ordinal)) return "Opera";
        if (combined.Contains("VIVALDI", StringComparison.Ordinal)) return "Vivaldi";
        if (combined.Contains("YANDEX", StringComparison.Ordinal)) return "Yandex";
        if (combined.Contains("WATERFOX", StringComparison.Ordinal)) return "Waterfox";
        if (combined.Contains("ARC", StringComparison.Ordinal)) return "Arc";
        if (combined.Contains("ZEN", StringComparison.Ordinal)) return "Zen";

        return string.IsNullOrWhiteSpace(fileName) ? "Browser" : fileName;
    }

    private static IEnumerable<(string Name, string Path)> GetCommonBrowserCandidates()
    {
        yield return ("Edge", @"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe");
        yield return ("Edge", @"%ProgramFiles%\Microsoft\Edge\Application\msedge.exe");
        yield return ("Chrome", @"%ProgramFiles%\Google\Chrome\Application\chrome.exe");
        yield return ("Chrome", @"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe");
        yield return ("Chrome", @"%LocalAppData%\Google\Chrome\Application\chrome.exe");
        yield return ("Firefox", @"%ProgramFiles%\Mozilla Firefox\firefox.exe");
        yield return ("Brave", @"%ProgramFiles%\BraveSoftware\Brave-Browser\Application\brave.exe");
        yield return ("Opera", @"%LocalAppData%\Programs\Opera\opera.exe");
        yield return ("Vivaldi", @"%LocalAppData%\Vivaldi\Application\vivaldi.exe");
    }
}
