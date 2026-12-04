using CyberLaunch.Core.Platform;

namespace CyberLaunch.Core.Config;

public sealed class PortableConfigPackage
{
    public const string ExpectedFormat = "CyberLaunch.PortableProfile";
    public const int CurrentFormatVersion = 1;

    public string Format { get; set; } = ExpectedFormat;
    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public DateTimeOffset ExportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string AppVersion { get; set; } = "1.0.0";
    public AppConfig Config { get; set; } = new();
    public Dictionary<string, string> EmbeddedIcons { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public enum ImportIssueSeverity
{
    Info,
    Warning,
    Error
}

public enum ImportIssueKind
{
    MissingTarget,
    MissingIcon,
    RemappedPath,
    MissingMonitor,
    HotkeyConflict,
    InvalidTarget
}

public sealed record ImportIssue(
    ImportIssueKind Kind,
    ImportIssueSeverity Severity,
    string? MenuPath,
    string? SlotLabel,
    string? Target,
    string MessageKey,
    string? Detail = null);

public sealed record ConfigImportReport(
    AppConfig Config,
    int TotalSlots,
    int ValidSlots,
    int RemappedPathsCount,
    int EmbeddedIconsRestored,
    IReadOnlyList<ImportIssue> Issues)
{
    public bool HasWarningsOrErrors => Issues.Any(i => i.Severity is ImportIssueSeverity.Warning or ImportIssueSeverity.Error);
}

public interface IConfigPortabilityService
{
    void ExportPortable(string destinationPath, AppConfig config, string appVersion = "1.0.0");

    ConfigImportReport ImportPortable(
        string sourcePath,
        IReadOnlyList<MonitorInfo> availableMonitors,
        string iconsDirectory);
}
