using CyberLaunch.Core.Config;
using CyberLaunch.Core.Localization;

namespace CyberLaunch.Core.Search;

/// <summary>
/// Hybrid launcher search.
/// <list type="bullet">
/// <item>Default mode: installed apps + flattened wheel items (incl. submenu children) + the 6 system commands,
/// fuzzy-scored, deduplicated by normalized target, capped at <see cref="SearchConfig.MaxResults"/>. File providers are
/// never touched in this mode.</item>
/// <item>File mode (query starts with <see cref="SearchConfig.FileSearchPrefix"/>): Everything IPC first, then the
/// Windows Search index, otherwise an "unavailable" hint.</item>
/// </list>
/// </summary>
public sealed class HybridSearchEngine : IHybridSearchEngine
{
    public const string HintEmptyApps = "search.emptyApps";
    public const string HintEmptyFilesPrompt = "search.emptyFilesPrompt";
    public const string HintFilesUnavailable = "search.filesUnavailableHint";
    public const string HintNoResults = "search.emptyNoResults";

    private readonly IInstalledAppsProvider? _installedApps;
    private readonly IReadOnlyList<IFileSearchProvider> _fileProviders;
    private readonly ILocalizationService? _localization;
    private readonly object _cacheLock = new();
    private IReadOnlyList<SearchResultItem>? _appCache;
    private bool _forceRefreshOnNextLoad;

    public HybridSearchEngine(
        IInstalledAppsProvider? installedApps = null,
        IReadOnlyList<IFileSearchProvider>? fileProviders = null,
        ILocalizationService? localization = null)
    {
        _installedApps = installedApps;
        _fileProviders = fileProviders?.Where(p => p is not null).ToArray() ?? [];
        _localization = localization;
    }

    public bool IsEverythingAvailable =>
        FindProvider(SearchBackendKind.EverythingIpc) is { } provider && SafeIsAvailable(provider);

    public void InvalidateAppCache()
    {
        lock (_cacheLock)
        {
            _appCache = null;
            _forceRefreshOnNextLoad = true;
        }
    }

    /// <summary>
    /// Splits a raw query into (isFileMode, effectiveQuery) using the configured prefix ("/" by default, or " ").
    /// </summary>
    public static (bool IsFileMode, string EffectiveQuery) ParseQuery(string? rawQuery, string? fileSearchPrefix)
    {
        var raw = rawQuery ?? string.Empty;
        var prefix = string.IsNullOrEmpty(fileSearchPrefix) ? ConfigValidator.DefaultFileSearchPrefix : fileSearchPrefix;

        if (prefix == " ")
        {
            return raw.StartsWith(' ')
                ? (true, raw.TrimStart())
                : (false, raw.Trim());
        }

        var trimmedStart = raw.TrimStart();
        return trimmedStart.StartsWith(prefix, StringComparison.Ordinal)
            ? (true, trimmedStart[prefix.Length..].TrimStart())
            : (false, raw.Trim());
    }

    public async Task<SearchResponse> SearchAsync(string? rawQuery, AppConfig config, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        cancellationToken.ThrowIfCancellationRequested();

        var raw = rawQuery ?? string.Empty;
        var search = config.Search ?? new SearchConfig();
        var maxResults = Math.Clamp(search.MaxResults, ConfigValidator.MinSearchResults, ConfigValidator.MaxSearchResults);
        var (isFileMode, effective) = ParseQuery(raw, search.FileSearchPrefix);

        if (isFileMode)
        {
            return await SearchFilesAsync(raw, effective, search, maxResults, cancellationToken).ConfigureAwait(false);
        }

        if (effective.Length == 0)
        {
            return new SearchResponse(raw, effective, false, SearchBackendKind.AppsAndMenu, [], HintEmptyApps);
        }

        var results = SearchAppsAndMenu(effective, config, maxResults);
        return new SearchResponse(
            raw,
            effective,
            false,
            SearchBackendKind.AppsAndMenu,
            results,
            results.Count == 0 ? HintNoResults : null);
    }

    // ------------------------------------------------------------------------------------------
    // Default (apps + menu + system) mode
    // ------------------------------------------------------------------------------------------

    private IReadOnlyList<SearchResultItem> SearchAppsAndMenu(string query, AppConfig config, int maxResults)
    {
        var best = new Dictionary<string, (SearchResultItem Item, int KindRank)>(StringComparer.Ordinal);

        void Consider(SearchResultItem item, int kindRank, double score)
        {
            if (score <= 0.0)
            {
                return;
            }

            var key = NormalizeTargetKey(item);
            if (!best.TryGetValue(key, out var existing))
            {
                best[key] = (item with { Score = score }, kindRank);
                return;
            }

            // Wheel slices always keep their WheelSlice identity (CanPinToWheel = false) when sharing a target.
            var keepExistingMetadata = existing.KindRank < kindRank
                || (existing.KindRank == kindRank && existing.Item.Score >= score - 1e-9);
            var winner = keepExistingMetadata ? existing.Item : item;
            var winnerRank = Math.Min(existing.KindRank, kindRank);
            best[key] = (winner with { Score = Math.Max(existing.Item.Score, score) }, winnerRank);
        }

        foreach (var slice in FlattenWheel(config.RootMenu))
        {
            var score = ScoreItem(query, slice);
            if (score > 0.0)
            {
                Consider(slice, kindRank: 0, score + 2.0);
            }
        }

        foreach (var app in GetInstalledApps())
        {
            Consider(app, kindRank: 1, ScoreItem(query, app));
        }

        foreach (var command in BuildSystemCommands())
        {
            Consider(command, kindRank: 2, Math.Max(ScoreItem(query, command), FuzzyMatcher.Score(query, command.Target) * 0.9));
        }

        return best.Values
            .OrderByDescending(v => v.Item.Score)
            .ThenBy(v => v.KindRank)
            .ThenBy(v => v.Item.Title, StringComparer.CurrentCultureIgnoreCase)
            .Take(maxResults)
            .Select(v => v.Item)
            .ToArray();
    }

    private static double ScoreItem(string query, SearchResultItem item)
    {
        var titleScore = FuzzyMatcher.Score(query, item.Title);
        var fileName = SafeFileNameWithoutExtension(item.Target);
        var targetScore = string.IsNullOrEmpty(fileName) ? 0.0 : FuzzyMatcher.Score(query, fileName) * 0.8;
        return Math.Max(titleScore, targetScore);
    }

    private IEnumerable<SearchResultItem> FlattenWheel(MenuNode? root)
    {
        if (root?.Slices is null)
        {
            yield break;
        }

        var kindLabel = Localize("search.kindSlice", "Wheel");
        var stack = new Stack<(SliceItem Item, string Path)>();
        for (var i = root.Slices.Count - 1; i >= 0; i--)
        {
            if (root.Slices[i] is { } slice)
            {
                stack.Push((slice, kindLabel));
            }
        }

        while (stack.Count > 0)
        {
            var (item, path) = stack.Pop();
            if (item.ActionType == ActionType.Empty)
            {
                continue;
            }

            if (item.ActionType == ActionType.Submenu)
            {
                var childPath = $"{path} › {item.Label}";
                var children = item.Children ?? [];
                for (var i = children.Count - 1; i >= 0; i--)
                {
                    if (children[i] is { } child)
                    {
                        stack.Push((child, childPath));
                    }
                }

                continue;
            }

            if (string.IsNullOrWhiteSpace(item.Label) && string.IsNullOrWhiteSpace(item.Target))
            {
                continue;
            }

            yield return new SearchResultItem(
                Id: $"slice:{item.Id}",
                Title: string.IsNullOrWhiteSpace(item.Label) ? item.Target : item.Label,
                Subtitle: path,
                Kind: SearchResultKind.WheelSlice,
                ActionType: item.ActionType,
                Target: item.Target ?? string.Empty,
                Arguments: item.Arguments ?? string.Empty,
                WorkingDirectory: item.WorkingDirectory ?? string.Empty,
                IconPath: item.IconPath,
                VectorIconKey: item.VectorIconKey,
                CanPinToWheel: false,
                CanRunAsAdmin: item.ActionType == ActionType.LaunchApp,
                CanOpenLocation: item.ActionType is ActionType.LaunchApp or ActionType.OpenFolder);
        }
    }

    private IReadOnlyList<SearchResultItem> GetInstalledApps()
    {
        if (_installedApps is null)
        {
            return [];
        }

        lock (_cacheLock)
        {
            if (_appCache is not null)
            {
                return _appCache;
            }

            try
            {
                _appCache = _installedApps.GetInstalledApps(_forceRefreshOnNextLoad)?.Where(a => a is not null).ToArray() ?? [];
                _forceRefreshOnNextLoad = false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return [];
            }

            return _appCache;
        }
    }

    private IEnumerable<SearchResultItem> BuildSystemCommands()
    {
        var subtitle = Localize("search.kindSystem", "System");
        foreach (var kind in Enum.GetValues<SystemCommandKind>())
        {
            var name = kind.ToString();
            yield return new SearchResultItem(
                Id: $"system:{name}",
                Title: Localize($"enums.SystemCommandKind.{name}", DefaultSystemCommandTitle(kind)),
                Subtitle: subtitle,
                Kind: SearchResultKind.SystemCommand,
                ActionType: ActionType.SystemCommand,
                Target: name,
                CanPinToWheel: true);
        }
    }

    private static string DefaultSystemCommandTitle(SystemCommandKind kind) => kind switch
    {
        SystemCommandKind.Lock => "Lock PC",
        SystemCommandKind.Sleep => "Sleep",
        SystemCommandKind.TaskManager => "Task Manager",
        SystemCommandKind.OpenWindowsSettings => "Windows Settings",
        SystemCommandKind.RunDialog => "Run Dialog (Win+R)",
        SystemCommandKind.RestartExplorer => "Restart Explorer",
        _ => kind.ToString()
    };

    /// <summary>Deduplication key: action type + expanded, trimmed, case-insensitive target (title as last resort).</summary>
    public static string NormalizeTargetKey(SearchResultItem item)
    {
        var target = item.Target?.Trim().Trim('"') ?? string.Empty;
        if (target.Length == 0)
        {
            return $"{item.ActionType}|title:{FuzzyMatcher.Normalize(item.Title)}";
        }

        try
        {
            target = Environment.ExpandEnvironmentVariables(target);
        }
        catch
        {
            // Keep the raw target.
        }

        target = target.Replace('/', '\\').TrimEnd('\\').ToLowerInvariant();
        var kind = item.ActionType == ActionType.SystemCommand ? "sys" : item.ActionType.ToString();
        return $"{kind}|{target}";
    }

    // ------------------------------------------------------------------------------------------
    // File mode
    // ------------------------------------------------------------------------------------------

    private async Task<SearchResponse> SearchFilesAsync(
        string raw,
        string effective,
        SearchConfig search,
        int maxResults,
        CancellationToken cancellationToken)
    {
        var candidates = new List<IFileSearchProvider>(2);
        if (search.UseEverythingIpc && FindProvider(SearchBackendKind.EverythingIpc) is { } everything && SafeIsAvailable(everything))
        {
            candidates.Add(everything);
        }

        if (search.UseWindowsSearchFallback && FindProvider(SearchBackendKind.WindowsSearchIndex) is { } windows && SafeIsAvailable(windows))
        {
            candidates.Add(windows);
        }

        if (effective.Length < 1)
        {
            var backend = candidates.Count > 0 ? candidates[0].Backend : SearchBackendKind.None;
            return new SearchResponse(raw, effective, true, backend, [], HintEmptyFilesPrompt);
        }

        foreach (var provider in candidates)
        {
            IReadOnlyList<SearchResultItem>? found;
            try
            {
                found = await provider.SearchAsync(effective, maxResults, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Provider failed at runtime (e.g. Everything closed mid-query) -> fall through to the next backend.
                continue;
            }

            var results = (found ?? []).Where(r => r is not null).Take(maxResults).ToArray();
            return new SearchResponse(raw, effective, true, provider.Backend, results, results.Length == 0 ? HintNoResults : null);
        }

        return new SearchResponse(raw, effective, true, SearchBackendKind.None, [], HintFilesUnavailable);
    }

    private IFileSearchProvider? FindProvider(SearchBackendKind backend) =>
        _fileProviders.FirstOrDefault(p => p.Backend == backend);

    private static bool SafeIsAvailable(IFileSearchProvider provider)
    {
        try
        {
            return provider.IsAvailable();
        }
        catch
        {
            return false;
        }
    }

    private static string SafeFileNameWithoutExtension(string? target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetFileNameWithoutExtension(target.Trim().Trim('"'));
        }
        catch
        {
            return string.Empty;
        }
    }

    private string Localize(string key, string fallback) => DefaultConfigFactory.Localize(_localization, key, fallback);
}
