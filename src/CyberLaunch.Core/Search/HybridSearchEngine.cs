using CyberLaunch.Core.Config;
using CyberLaunch.Core.Localization;

namespace CyberLaunch.Core.Search;

/// <summary>
/// Hybrid launcher search.
/// <list type="bullet">
/// <item><see cref="SearchFilterScope.All"/> (default): searches wheel items, installed apps, and system commands
/// at 0 ms, plus files/folders via Everything IPC / Windows Search Index once query reaches 2+ characters.</item>
/// <item><see cref="SearchFilterScope.Apps"/>: apps, wheel items, and system commands only (never touches file providers).</item>
/// <item><see cref="SearchFilterScope.Files"/> (or prefix <see cref="SearchConfig.FileSearchPrefix"/>): files/folders only.</item>
/// </list>
/// Supports layout auto-correction across installed keyboard layouts for both apps and file queries.
/// </summary>
public sealed class HybridSearchEngine : IHybridSearchEngine
{
    public const int MinUnifiedFileQueryLength = 2;
    public const string HintEmptyApps = "search.emptyApps";
    public const string HintEmptyUnified = "search.emptyUnified";
    public const string HintEmptyFilesPrompt = "search.emptyFilesPrompt";
    public const string HintFilesUnavailable = "search.filesUnavailableHint";
    public const string HintNoResults = "search.emptyNoResults";

    private readonly IInstalledAppsProvider? _installedApps;
    private readonly IReadOnlyList<IFileSearchProvider> _fileProviders;
    private readonly ILocalizationService? _localization;
    private readonly IKeyboardLayoutConverter _layoutConverter;
    private readonly object _cacheLock = new();
    private IReadOnlyList<SearchResultItem>? _appCache;
    private bool _forceRefreshOnNextLoad;

    public HybridSearchEngine(
        IInstalledAppsProvider? installedApps = null,
        IReadOnlyList<IFileSearchProvider>? fileProviders = null,
        ILocalizationService? localization = null,
        IKeyboardLayoutConverter? layoutConverter = null)
    {
        _installedApps = installedApps;
        _fileProviders = fileProviders?.Where(p => p is not null).ToArray() ?? [];
        _localization = localization;
        _layoutConverter = layoutConverter ?? new QwertyCyrillicLayoutConverter();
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

    public Task<SearchResponse> SearchAsync(string? rawQuery, AppConfig config, CancellationToken cancellationToken = default) =>
        SearchAsync(rawQuery, config, SearchFilterScope.All, cancellationToken);

    public SearchResponse SearchAppsImmediate(string? rawQuery, AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var raw = rawQuery ?? string.Empty;
        var search = config.Search ?? new SearchConfig();
        var maxResults = Math.Clamp(search.MaxResults, ConfigValidator.MinSearchResults, ConfigValidator.MaxSearchResults);
        var (hasFilePrefix, effective) = ParseQuery(raw, search.FileSearchPrefix);

        if (hasFilePrefix || effective.Length == 0)
        {
            return new SearchResponse(raw, effective, hasFilePrefix, SearchBackendKind.AppsAndMenu, [], HintEmptyApps, SearchFilterScope.Apps);
        }

        var variants = ExpandQueryVariants(effective);
        var results = SearchAppsAndMenu(variants, config, maxResults);
        return new SearchResponse(
            raw,
            effective,
            IsFileMode: false,
            SearchBackendKind.AppsAndMenu,
            results,
            results.Count == 0 ? HintNoResults : null,
            SearchFilterScope.Apps);
    }

    public async Task<SearchResponse> SearchAsync(
        string? rawQuery,
        AppConfig config,
        SearchFilterScope scope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        cancellationToken.ThrowIfCancellationRequested();

        var raw = rawQuery ?? string.Empty;
        var search = config.Search ?? new SearchConfig();
        var maxResults = Math.Clamp(search.MaxResults, ConfigValidator.MinSearchResults, ConfigValidator.MaxSearchResults);
        var (hasFilePrefix, effective) = ParseQuery(raw, search.FileSearchPrefix);
        var effectiveScope = hasFilePrefix ? SearchFilterScope.Files : scope;

        if (effective.Length == 0)
        {
            if (effectiveScope == SearchFilterScope.Files)
            {
                var predicted = PredictFileBackend(search);
                return new SearchResponse(raw, effective, true, predicted, [], HintEmptyFilesPrompt, SearchFilterScope.Files);
            }

            return new SearchResponse(
                raw,
                effective,
                false,
                SearchBackendKind.AppsAndMenu,
                [],
                effectiveScope == SearchFilterScope.All ? HintEmptyUnified : HintEmptyApps,
                effectiveScope);
        }

        var variants = ExpandQueryVariants(effective);

        if (effectiveScope == SearchFilterScope.Apps)
        {
            var appOnlyResults = SearchAppsAndMenu(variants, config, maxResults);
            return new SearchResponse(
                raw,
                effective,
                false,
                SearchBackendKind.AppsAndMenu,
                appOnlyResults,
                appOnlyResults.Count == 0 ? HintNoResults : null,
                SearchFilterScope.Apps);
        }

        if (effectiveScope == SearchFilterScope.Files)
        {
            return await SearchFilesOnlyAsync(raw, effective, variants, search, maxResults, cancellationToken).ConfigureAwait(false);
        }

        // Unified All scope: fast local apps/wheel/system on top + deduplicated files below (once >= 2 chars).
        var appResults = SearchAppsAndMenu(variants, config, maxResults);
        if (effective.Length < MinUnifiedFileQueryLength)
        {
            return new SearchResponse(
                raw,
                effective,
                false,
                SearchBackendKind.AppsAndMenu,
                appResults,
                appResults.Count == 0 ? HintNoResults : null,
                SearchFilterScope.All);
        }

        var (fileBackend, fileResults) = await SearchFilesWithLayoutFallbackAsync(variants, search, maxResults, cancellationToken).ConfigureAwait(false);
        var merged = MergeAppsAndFiles(appResults, fileResults, maxResults);
        var backendUsed = fileResults.Count > 0 ? fileBackend : SearchBackendKind.AppsAndMenu;

        return new SearchResponse(
            raw,
            effective,
            IsFileMode: false,
            backendUsed,
            merged,
            merged.Count == 0 ? HintNoResults : null,
            SearchFilterScope.All);
    }

    // ------------------------------------------------------------------------------------------
    // Apps + Menu + System matching (with layout variants)
    // ------------------------------------------------------------------------------------------

    private IReadOnlyList<string> ExpandQueryVariants(string effectiveQuery)
    {
        var expanded = _layoutConverter.ExpandAcrossInstalledLayouts(effectiveQuery);
        if (expanded is null || expanded.Count == 0)
        {
            return [effectiveQuery];
        }

        var list = new List<string>(expanded.Count + 1);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (seen.Add(effectiveQuery))
        {
            list.Add(effectiveQuery);
        }

        foreach (var variant in expanded)
        {
            if (!string.IsNullOrWhiteSpace(variant) && seen.Add(variant))
            {
                list.Add(variant);
            }
        }

        return list;
    }

    private IReadOnlyList<SearchResultItem> SearchAppsAndMenu(IReadOnlyList<string> variants, AppConfig config, int maxResults)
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
            var score = ScoreItemVariants(variants, slice);
            if (score > 0.0)
            {
                Consider(slice, kindRank: 0, score + 2.0);
            }
        }

        foreach (var app in GetInstalledApps())
        {
            Consider(app, kindRank: 1, ScoreItemVariants(variants, app));
        }

        foreach (var command in BuildSystemCommands())
        {
            var targetBest = ScoreStringVariants(variants, command.Target) * 0.9;
            Consider(command, kindRank: 2, Math.Max(ScoreItemVariants(variants, command), targetBest));
        }

        return best.Values
            .OrderByDescending(v => v.Item.Score)
            .ThenBy(v => v.KindRank)
            .ThenBy(v => v.Item.Title, StringComparer.CurrentCultureIgnoreCase)
            .Take(maxResults)
            .Select(v => v.Item)
            .ToArray();
    }

    private static double ScoreItemVariants(IReadOnlyList<string> variants, SearchResultItem item)
    {
        var best = 0.0;
        var fileName = SafeFileNameWithoutExtension(item.Target);
        for (var i = 0; i < variants.Count; i++)
        {
            var q = variants[i];
            var rawBonus = i == 0 ? 1.0 : 0.0;
            var titleScore = FuzzyMatcher.Score(q, item.Title);
            if (titleScore > 0.0)
            {
                best = Math.Max(best, titleScore + rawBonus);
            }

            if (!string.IsNullOrEmpty(fileName))
            {
                var targetScore = FuzzyMatcher.Score(q, fileName) * 0.8;
                if (targetScore > 0.0)
                {
                    best = Math.Max(best, targetScore + rawBonus);
                }
            }
        }

        return best;
    }

    private static double ScoreStringVariants(IReadOnlyList<string> variants, string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return 0.0;
        }

        var best = 0.0;
        for (var i = 0; i < variants.Count; i++)
        {
            var score = FuzzyMatcher.Score(variants[i], candidate);
            if (score > 0.0)
            {
                best = Math.Max(best, score + (i == 0 ? 1.0 : 0.0));
            }
        }

        return best;
    }

    private static IReadOnlyList<SearchResultItem> MergeAppsAndFiles(
        IReadOnlyList<SearchResultItem> appResults,
        IReadOnlyList<SearchResultItem> fileResults,
        int maxResults)
    {
        var existingKeys = new HashSet<string>(StringComparer.Ordinal);
        var existingPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var app in appResults)
        {
            existingKeys.Add(NormalizeTargetKey(app));
            if (!string.IsNullOrWhiteSpace(app.Target))
            {
                existingPaths.Add(app.Target.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\'));
            }
        }

        var dedupedFiles = new List<SearchResultItem>(fileResults.Count);
        foreach (var file in fileResults)
        {
            var key = NormalizeTargetKey(file);
            var normPath = (file.Target ?? string.Empty).Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');
            if (existingKeys.Contains(key) || (normPath.Length > 0 && existingPaths.Contains(normPath)))
            {
                continue;
            }

            existingKeys.Add(key);
            if (normPath.Length > 0)
            {
                existingPaths.Add(normPath);
            }

            dedupedFiles.Add(file);
        }

        if (dedupedFiles.Count == 0)
        {
            return appResults.Take(maxResults).ToArray();
        }

        if (appResults.Count == 0)
        {
            return dedupedFiles.Take(maxResults).ToArray();
        }

        int appSlots;
        if (appResults.Count + dedupedFiles.Count <= maxResults)
        {
            appSlots = appResults.Count;
        }
        else
        {
            var reservedFileSlots = Math.Min(dedupedFiles.Count, Math.Max(2, maxResults / 2));
            appSlots = Math.Min(appResults.Count, maxResults - reservedFileSlots);
        }

        var merged = new List<SearchResultItem>(maxResults);
        for (var i = 0; i < appSlots; i++)
        {
            merged.Add(appResults[i]);
        }

        for (var i = 0; i < dedupedFiles.Count && merged.Count < maxResults; i++)
        {
            merged.Add(dedupedFiles[i]);
        }

        return merged;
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

    private SearchBackendKind PredictFileBackend(SearchConfig search)
    {
        if (search.UseEverythingIpc && FindProvider(SearchBackendKind.EverythingIpc) is { } everything && SafeIsAvailable(everything))
        {
            return SearchBackendKind.EverythingIpc;
        }

        if (search.UseWindowsSearchFallback && FindProvider(SearchBackendKind.WindowsSearchIndex) is { } windows && SafeIsAvailable(windows))
        {
            return SearchBackendKind.WindowsSearchIndex;
        }

        return SearchBackendKind.None;
    }

    private IReadOnlyList<IFileSearchProvider> GetOrderedFileProviders(SearchConfig search)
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

        return candidates;
    }

    private async Task<SearchResponse> SearchFilesOnlyAsync(
        string raw,
        string effective,
        IReadOnlyList<string> variants,
        SearchConfig search,
        int maxResults,
        CancellationToken cancellationToken)
    {
        var (backend, results) = await SearchFilesWithLayoutFallbackAsync(variants, search, maxResults, cancellationToken).ConfigureAwait(false);
        var hintKey = backend == SearchBackendKind.None
            ? HintFilesUnavailable
            : results.Count == 0 ? HintNoResults : null;

        return new SearchResponse(
            raw,
            effective,
            IsFileMode: true,
            backend,
            results,
            hintKey,
            SearchFilterScope.Files);
    }

    private async Task<(SearchBackendKind Backend, IReadOnlyList<SearchResultItem> Results)> SearchFilesWithLayoutFallbackAsync(
        IReadOnlyList<string> variants,
        SearchConfig search,
        int maxResults,
        CancellationToken cancellationToken)
    {
        var candidates = GetOrderedFileProviders(search);
        foreach (var provider in candidates)
        {
            var providerSucceeded = false;
            IReadOnlyList<SearchResultItem> collected = [];

            foreach (var variant in variants)
            {
                if (string.IsNullOrWhiteSpace(variant))
                {
                    continue;
                }

                IReadOnlyList<SearchResultItem>? found;
                try
                {
                    found = await provider.SearchAsync(variant, maxResults, cancellationToken).ConfigureAwait(false);
                    providerSucceeded = true;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Provider failed at runtime (e.g. Everything closed mid-query) -> fall through to the next backend.
                    providerSucceeded = false;
                    break;
                }

                var filtered = (found ?? []).Where(r => r is not null).Take(maxResults).ToArray();
                if (filtered.Length > 0)
                {
                    collected = filtered;
                    break;
                }
            }

            if (providerSucceeded)
            {
                return (provider.Backend, collected);
            }
        }

        return (SearchBackendKind.None, []);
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
