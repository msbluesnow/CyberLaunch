using CyberLaunch.Core.Config;

namespace CyberLaunch.Core.Search;

public enum SearchResultKind
{
    WheelSlice,
    InstalledApp,
    SystemCommand,
    File,
    Folder
}

public enum SearchBackendKind
{
    AppsAndMenu,
    EverythingIpc,
    WindowsSearchIndex,
    None
}

public sealed record SearchResultItem(
    string Id,
    string Title,
    string Subtitle,
    SearchResultKind Kind,
    ActionType ActionType,
    string Target,
    string Arguments = "",
    string WorkingDirectory = "",
    string? IconPath = null,
    string? VectorIconKey = null,
    double Score = 0.0,
    bool CanPinToWheel = true,
    bool CanRunAsAdmin = false,
    bool CanOpenLocation = false)
{
    public SliceItem ToSliceItem() => new()
    {
        Label = Title,
        ActionType = ActionType,
        Target = Target,
        Arguments = Arguments,
        WorkingDirectory = WorkingDirectory,
        IconPath = IconPath,
        VectorIconKey = VectorIconKey
    };
}

public sealed record SearchResponse(
    string RawQuery,
    string EffectiveQuery,
    bool IsFileMode,
    SearchBackendKind BackendUsed,
    IReadOnlyList<SearchResultItem> Results,
    string? HintKey = null);

public interface IInstalledAppsProvider
{
    IReadOnlyList<SearchResultItem> GetInstalledApps(bool forceRefresh = false);
}

public interface IFileSearchProvider
{
    SearchBackendKind Backend { get; }
    bool IsAvailable();
    Task<IReadOnlyList<SearchResultItem>> SearchAsync(string query, int maxResults, CancellationToken cancellationToken);
}

public interface IHybridSearchEngine
{
    bool IsEverythingAvailable { get; }
    Task<SearchResponse> SearchAsync(string? rawQuery, AppConfig config, CancellationToken cancellationToken = default);
    void InvalidateAppCache();
}
