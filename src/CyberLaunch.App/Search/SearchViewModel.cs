using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Threading;
using CyberLaunch.App.Localization;
using CyberLaunch.App.Overlay.Controls;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Search;

namespace CyberLaunch.App.Search;

public enum SearchActivationMode
{
    Launch,
    RunAsAdmin,
    OpenContainingFolder
}

public enum SearchPinOutcome
{
    /// <summary>Nobody handled the request (default) or the pin failed — no toast is shown.</summary>
    Failed,
    Pinned,
    WheelFull
}

public sealed class SearchActivationEventArgs : EventArgs
{
    public SearchActivationEventArgs(SearchResultItem result, SearchActivationMode mode)
    {
        Result = result;
        Mode = mode;
    }

    public SearchResultItem Result { get; }
    public SearchActivationMode Mode { get; }
}

public sealed class SearchPinRequestedEventArgs : EventArgs
{
    public SearchPinRequestedEventArgs(SearchResultItem result)
    {
        Result = result;
        Slice = result.ToSliceItem();
    }

    public SearchResultItem Result { get; }

    /// <summary>Ready-to-insert wheel slice built from the result.</summary>
    public SliceItem Slice { get; }

    /// <summary>The handler sets this so the palette can show a confirmation toast.</summary>
    public SearchPinOutcome Outcome { get; set; } = SearchPinOutcome.Failed;
}

/// <summary>Immutable, thread-safe row model (icons are frozen) built off the UI thread.</summary>
public sealed class SearchResultRow
{
    public SearchResultRow(
        SearchResultItem item,
        ImageSource? rasterIcon,
        Geometry vectorIcon,
        string kindText,
        Brush kindBrush,
        Brush kindBackground,
        string pinTooltip)
    {
        Item = item;
        Icon = rasterIcon;
        VectorIcon = vectorIcon;
        KindText = kindText;
        KindBrush = kindBrush;
        KindBackground = kindBackground;
        PinTooltip = pinTooltip;
    }

    public SearchResultItem Item { get; }
    public string Title => Item.Title;
    public string Subtitle => Item.Subtitle;
    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Item.Subtitle);
    public ImageSource? Icon { get; }
    public bool HasRasterIcon => Icon is not null;
    public bool HasVectorIcon => Icon is null;
    public Geometry VectorIcon { get; }
    public string KindText { get; }
    public Brush KindBrush { get; }
    public Brush KindBackground { get; }
    public bool CanPin => Item.CanPinToWheel;
    public string PinTooltip { get; }
}

public sealed class SearchViewModel : INotifyPropertyChanged, IDisposable
{
    private const int FileDebounceMs = 80;

    private static readonly Brush ModeCyan = Frozen(0x00, 0xE5, 0xFF, 255);
    private static readonly Brush ModeEmerald = Frozen(0x34, 0xD3, 0x99, 255);
    private static readonly Brush ModeSky = Frozen(0x38, 0xBD, 0xF8, 255);
    private static readonly Brush ModeAmber = Frozen(0xFB, 0xBF, 0x24, 255);
    private static readonly Brush KindViolet = Frozen(0xA7, 0x8B, 0xFA, 255);
    private static readonly Brush ModeBgEmerald = Frozen(0x34, 0xD3, 0x99, 40);
    private static readonly Brush ModeBgSky = Frozen(0x38, 0xBD, 0xF8, 40);
    private static readonly Brush ModeBgAmber = Frozen(0xFB, 0xBF, 0x24, 40);
    private static readonly Brush ModeBgCyan = Frozen(0x00, 0xE5, 0xFF, 36);

    private readonly IHybridSearchEngine _engine;
    private readonly IconCacheService _iconCache;
    private readonly ISearchHistoryStore? _historyStore;
    private readonly ILogger? _logger;
    private readonly Dispatcher _dispatcher;

    private AppConfig _config = new();
    private CancellationTokenSource? _cts;
    private DispatcherTimer? _toastTimer;
    private ObservableCollection<SearchResultRow> _results = [];
    private string _query = string.Empty;
    private int _selectedIndex = -1;
    private SearchFilterScope _activeScope = SearchFilterScope.All;
    private bool _isFileMode;
    private bool _isShowingRecentHistory;
    private SearchBackendKind _backend = SearchBackendKind.AppsAndMenu;
    private string _hintText = string.Empty;
    private string _toastText = string.Empty;
    private bool _disposed;

    public SearchViewModel(
        IHybridSearchEngine engine,
        IconCacheService iconCache,
        ISearchHistoryStore? historyStore = null,
        ILogger? logger = null,
        Dispatcher? dispatcher = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _iconCache = iconCache ?? throw new ArgumentNullException(nameof(iconCache));
        _historyStore = historyStore;
        _logger = logger;
        _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;

        LocalizationManager.Instance.LanguageChanged += OnLanguageChanged;
        RefreshState();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<SearchActivationEventArgs>? ActivationRequested;
    public event EventHandler<SearchPinRequestedEventArgs>? PinRequested;

    public ObservableCollection<SearchResultRow> Results => _results;

    public string Query
    {
        get => _query;
        set
        {
            value ??= string.Empty;
            if (string.Equals(_query, value, StringComparison.Ordinal))
            {
                return;
            }

            _query = value;
            OnPropertyChanged();
            StartSearch(value);
        }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_selectedIndex == value)
            {
                return;
            }

            _selectedIndex = value;
            OnPropertyChanged();
        }
    }

    public SearchResultRow? SelectedRow =>
        _selectedIndex >= 0 && _selectedIndex < _results.Count ? _results[_selectedIndex] : null;

    public bool HasResults => _results.Count > 0;
    public bool ShowEmptyHint => _results.Count == 0;
    public bool IsFileMode => _isFileMode;
    public SearchFilterScope ActiveScope => _activeScope;
    public bool IsScopeAll => _activeScope == SearchFilterScope.All;
    public bool IsScopeApps => _activeScope == SearchFilterScope.Apps;
    public bool IsScopeFiles => _activeScope == SearchFilterScope.Files;
    public bool ShowBackendBadge => _activeScope != SearchFilterScope.Apps;
    public bool IsShowingRecentHistory => _isShowingRecentHistory && _results.Count > 0;
    public string RecentHeaderText => Loc.Get("search.recentHeader");
    public string ClearHistoryText => Loc.Get("search.clearHistory");
    public string FilterAllText => Loc.Get("search.filterAll");
    public string FilterAppsText => Loc.Get("search.filterApps");
    public string FilterFilesText => Loc.Get("search.filterFiles");
    public bool ShowPrefixHint => false;
    public string HintText => _hintText;
    public bool HasToast => _toastText.Length > 0;
    public string ToastText => _toastText;

    public string PrefixDisplay
    {
        get
        {
            var prefix = _config.Search.FileSearchPrefix;
            return string.IsNullOrWhiteSpace(prefix) ? "\u2423" : prefix;
        }
    }

    public string PlaceholderText => Loc.Format("search.placeholder", PrefixDisplay);
    public string PrefixHintText => Loc.Format("search.prefixHint", PrefixDisplay);
    public string FooterText => Loc.Get("search.footerShortcuts");

    public string ModeText => _backend switch
    {
        SearchBackendKind.EverythingIpc => Loc.Get("search.backendEverything"),
        SearchBackendKind.WindowsSearchIndex => Loc.Get("search.backendWindows"),
        SearchBackendKind.None => Loc.Get("search.backendUnavailable"),
        _ => Loc.Get("search.modeApps")
    };

    public Brush ModeBrush => _backend switch
    {
        SearchBackendKind.EverythingIpc => ModeEmerald,
        SearchBackendKind.WindowsSearchIndex => ModeSky,
        SearchBackendKind.None => ModeAmber,
        _ => ModeCyan
    };

    public Brush ModeBackground => _backend switch
    {
        SearchBackendKind.EverythingIpc => ModeBgEmerald,
        SearchBackendKind.WindowsSearchIndex => ModeBgSky,
        SearchBackendKind.None => ModeBgAmber,
        _ => ModeBgCyan
    };

    private static LocalizationManager Loc => LocalizationManager.Instance;

    public void ApplyConfig(AppConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        RefreshState();
    }

    public void SetScope(SearchFilterScope scope)
    {
        if (_disposed)
        {
            return;
        }

        _activeScope = scope;

        // If user clicked All/Apps while a file prefix was typed, strip the prefix cleanly so the selected tab wins.
        if (scope != SearchFilterScope.Files && IsFileQuery(_query))
        {
            var (_, stripped) = HybridSearchEngine.ParseQuery(_query, _config.Search.FileSearchPrefix);
            _query = stripped;
            OnPropertyChanged(nameof(Query));
        }

        StartSearch(_query);
    }

    public void CycleScope()
    {
        var next = _activeScope switch
        {
            SearchFilterScope.All => SearchFilterScope.Apps,
            SearchFilterScope.Apps => SearchFilterScope.Files,
            _ => SearchFilterScope.All
        };
        SetScope(next);
    }

    public void ClearHistory()
    {
        _historyStore?.Clear();
        _isShowingRecentHistory = false;
        if (string.IsNullOrWhiteSpace(_query))
        {
            ReplaceResults([]);
        }

        RefreshState();
    }

    public void RecordHistoryLaunch(SearchResultItem item)
    {
        if (_disposed || item is null || !_config.Search.SaveHistory)
        {
            return;
        }

        _historyStore?.Record(item);
    }

    /// <summary>Clears query/results and cancels any in-flight search or toast. Optionally loads recent history.</summary>
    public void Reset(bool loadRecent = false)
    {
        CancelPending();
        StopToast();
        _query = string.Empty;
        OnPropertyChanged(nameof(Query));
        _activeScope = SearchFilterScope.All;
        _isFileMode = false;
        _isShowingRecentHistory = false;
        _backend = PredictFileBackend(_config);
        ReplaceResults([]);

        if (loadRecent)
        {
            StartSearch(string.Empty);
            return;
        }

        RefreshState();
    }

    /// <summary>Cancels any pending debounce / search without disposing the CTS while tasks may still inspect its token.</summary>
    public void CancelPending()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void MoveSelection(int delta)
    {
        var count = _results.Count;
        if (count == 0)
        {
            return;
        }

        int next;
        if (_selectedIndex < 0)
        {
            next = delta >= 0 ? 0 : count - 1;
        }
        else
        {
            next = (((_selectedIndex + delta) % count) + count) % count;
        }

        SelectedIndex = next;
        OnPropertyChanged(nameof(SelectedRow));
    }

    public bool ActivateSelected(SearchActivationMode mode)
    {
        var row = SelectedRow;
        return row is not null && Activate(row, mode);
    }

    public bool Activate(SearchResultRow row, SearchActivationMode mode)
    {
        ArgumentNullException.ThrowIfNull(row);
        var item = row.Item;

        if (mode == SearchActivationMode.OpenContainingFolder &&
            !(item.CanOpenLocation || item.Kind is SearchResultKind.File or SearchResultKind.Folder))
        {
            return false;
        }

        if (mode == SearchActivationMode.RunAsAdmin &&
            !(item.CanRunAsAdmin || item.ActionType == ActionType.LaunchApp))
        {
            mode = SearchActivationMode.Launch;
        }

        ActivationRequested?.Invoke(this, new SearchActivationEventArgs(item, mode));
        return true;
    }

    public void RequestPin(SearchResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.CanPin)
        {
            return;
        }

        var args = new SearchPinRequestedEventArgs(row.Item);
        PinRequested?.Invoke(this, args);

        switch (args.Outcome)
        {
            case SearchPinOutcome.Pinned:
                ShowToast(Loc.Format("search.pinnedToWheel", row.Title));
                break;
            case SearchPinOutcome.WheelFull:
                ShowToast(Loc.Get("search.wheelFull"));
                break;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        LocalizationManager.Instance.LanguageChanged -= OnLanguageChanged;
        CancelPending();
        StopToast();
        if (_toastTimer is not null)
        {
            _toastTimer.Tick -= OnToastTick;
            _toastTimer = null;
        }
    }

    // ----- search pipeline -----

    private bool IsFileQuery(string raw)
    {
        var prefix = _config.Search.FileSearchPrefix;
        return !string.IsNullOrEmpty(prefix) && raw.StartsWith(prefix, StringComparison.Ordinal);
    }

    private SearchBackendKind PredictFileBackend(AppConfig config)
    {
        if (config.Search.UseEverythingIpc && _engine.IsEverythingAvailable)
        {
            return SearchBackendKind.EverythingIpc;
        }

        return config.Search.UseWindowsSearchFallback
            ? SearchBackendKind.WindowsSearchIndex
            : SearchBackendKind.None;
    }

    private void StartSearch(string raw)
    {
        CancelPending();
        if (_disposed)
        {
            return;
        }

        var config = _config;
        var (hasFilePrefix, effective) = HybridSearchEngine.ParseQuery(raw, config.Search.FileSearchPrefix);
        if (hasFilePrefix)
        {
            _activeScope = SearchFilterScope.Files;
        }

        var scope = _activeScope;
        _isFileMode = scope == SearchFilterScope.Files;
        _backend = scope == SearchFilterScope.Apps
            ? SearchBackendKind.AppsAndMenu
            : PredictFileBackend(config);

        if (string.IsNullOrWhiteSpace(effective))
        {
            if (hasFilePrefix)
            {
                _isShowingRecentHistory = false;
                ReplaceResults([]);
                RefreshState();
                return;
            }

            if (config.Search.SaveHistory && _historyStore is not null)
            {
                var ctsHistory = new CancellationTokenSource();
                var prevHistory = Interlocked.Exchange(ref _cts, ctsHistory);
                if (prevHistory is not null)
                {
                    try { prevHistory.Cancel(); } catch (ObjectDisposedException) { }
                }

                _ = LoadRecentHistoryAsync(scope, ctsHistory);
                return;
            }

            _isShowingRecentHistory = false;
            ReplaceResults([]);
            RefreshState();
            return;
        }

        _isShowingRecentHistory = false;
        var cts = new CancellationTokenSource();
        var prevCts = Interlocked.Exchange(ref _cts, cts);
        if (prevCts is not null)
        {
            try { prevCts.Cancel(); } catch (ObjectDisposedException) { }
        }

        RefreshState();
        _ = RunSearchAsync(raw, effective, scope, config, cts);
    }

    private async Task LoadRecentHistoryAsync(SearchFilterScope scope, CancellationTokenSource cts)
    {
        var token = cts.Token;
        try
        {
            var (recentItems, icons) = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                var loaded = _historyStore!.Load();
                var filtered = loaded.Where(item => scope switch
                {
                    SearchFilterScope.Apps => item.Kind is not (SearchResultKind.File or SearchResultKind.Folder),
                    SearchFilterScope.Files => item.Kind is SearchResultKind.File or SearchResultKind.Folder,
                    _ => true
                }).ToArray();

                return (filtered, PreloadIcons(filtered, token));
            }, token).ConfigureAwait(false);

            await RunOnDispatcherAsync(() =>
            {
                if (token.IsCancellationRequested || _disposed)
                {
                    return;
                }

                _isShowingRecentHistory = recentItems.Length > 0;
                var rows = BuildRows(recentItems, icons);
                ReplaceResults(rows);
                _hintText = rows.Count == 0 ? DefaultHint() : string.Empty;
                RefreshState();
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Failed to load recent search history: {ex.Message}");
        }
        finally
        {
            _ = Interlocked.CompareExchange(ref _cts, null, cts);
            cts.Dispose();
        }
    }

    private async Task RunSearchAsync(
        string raw,
        string effective,
        SearchFilterScope scope,
        AppConfig config,
        CancellationTokenSource cts)
    {
        var token = cts.Token;
        try
        {
            var runTwoPhaseUnified = scope == SearchFilterScope.All && effective.Length >= HybridSearchEngine.MinUnifiedFileQueryLength;

            if (runTwoPhaseUnified)
            {
                // Phase 1 (0 ms): show local apps / wheel / system items immediately while user types.
                var (phase1Response, phase1Icons) = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    var r = _engine.SearchAppsImmediate(raw, config);
                    token.ThrowIfCancellationRequested();
                    return (r, PreloadIcons(r.Results, token));
                }, token).ConfigureAwait(false);

                await RunOnDispatcherAsync(() =>
                {
                    if (token.IsCancellationRequested || _disposed || phase1Response.Results.Count == 0)
                    {
                        return;
                    }

                    _isShowingRecentHistory = false;
                    var rows = BuildRows(phase1Response.Results, phase1Icons);
                    ReplaceResults(rows);
                    RefreshState();
                }).ConfigureAwait(false);

                await Task.Delay(FileDebounceMs, token).ConfigureAwait(false);
            }
            else if (scope == SearchFilterScope.Files)
            {
                await Task.Delay(FileDebounceMs, token).ConfigureAwait(false);
            }

            // Full search (single-phase for Apps / 1-char All / Files, or Phase 2 merged Apps + Files).
            var (response, icons) = await Task.Run(async () =>
            {
                var r = await _engine.SearchAsync(raw, config, scope, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return (r, PreloadIcons(r.Results, token));
            }, token).ConfigureAwait(false);

            await RunOnDispatcherAsync(() =>
            {
                if (token.IsCancellationRequested || _disposed)
                {
                    return;
                }

                _isShowingRecentHistory = false;
                _isFileMode = response.IsFileMode;
                if (response.ScopeUsed == SearchFilterScope.Files || response.BackendUsed is SearchBackendKind.EverythingIpc or SearchBackendKind.WindowsSearchIndex)
                {
                    _backend = response.BackendUsed;
                }
                else
                {
                    _backend = scope == SearchFilterScope.Apps ? SearchBackendKind.AppsAndMenu : PredictFileBackend(config);
                }

                var rows = BuildRows(response.Results, icons);
                ReplaceResults(rows);
                _hintText = BuildHint(response);
                RefreshState();
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer keystroke, scope switch, or hide.
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Quick search failed for '{raw}': {ex.Message}");
            await RunOnDispatcherAsync(() =>
            {
                if (!token.IsCancellationRequested && !_disposed)
                {
                    _isShowingRecentHistory = false;
                    ReplaceResults([]);
                    RefreshState();
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            _ = Interlocked.CompareExchange(ref _cts, null, cts);
            cts.Dispose();
        }
    }

    private async Task RunOnDispatcherAsync(Action action)
    {
        if (_disposed || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        try
        {
            await _dispatcher.InvokeAsync(action, DispatcherPriority.Normal).Task.ConfigureAwait(false);
        }
        catch (TaskCanceledException)
        {
            // Dispatcher shut down while UI update was queued.
        }
    }

    private ImageSource?[] PreloadIcons(IReadOnlyList<SearchResultItem> items, CancellationToken token)
    {
        var icons = new ImageSource?[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var slice = items[i].ToSliceItem();
            var hasVectorKey = !string.IsNullOrWhiteSpace(slice.VectorIconKey) &&
                               string.IsNullOrWhiteSpace(slice.IconPath) &&
                               BuiltInVectorIcons.TryGetByKey(slice.VectorIconKey, out _);
            if (hasVectorKey)
            {
                continue;
            }

            try
            {
                icons[i] = _iconCache.ResolveIcon(slice);
            }
            catch (Exception ex)
            {
                _logger?.Warn($"Search icon resolve failed for '{items[i].Target}': {ex.Message}");
            }
        }

        return icons;
    }

    private IReadOnlyList<SearchResultRow> BuildRows(IReadOnlyList<SearchResultItem> items, ImageSource?[] preloadedIcons)
    {
        var rows = new List<SearchResultRow>(items.Count);
        var pinTip = Loc.Get("search.pinToWheelTooltip");
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var slice = item.ToSliceItem();
            var hasVectorKey = !string.IsNullOrWhiteSpace(slice.VectorIconKey) &&
                               string.IsNullOrWhiteSpace(slice.IconPath) &&
                               BuiltInVectorIcons.TryGetByKey(slice.VectorIconKey, out _);

            var raster = i < preloadedIcons.Length ? preloadedIcons[i] : null;
            var vector = item.Kind == SearchResultKind.Folder && !hasVectorKey
                ? BuiltInVectorIcons.OpenFolder
                : BuiltInVectorIcons.GetIconForSlice(slice);

            var (kindText, kindBrush) = item.Kind switch
            {
                SearchResultKind.WheelSlice => (Loc.Get("search.kindSlice"), KindViolet),
                SearchResultKind.SystemCommand => (Loc.Get("search.kindSystem"), ModeAmber),
                SearchResultKind.File => (Loc.Get("search.kindFile"), ModeSky),
                SearchResultKind.Folder => (Loc.Get("search.kindFolder"), ModeEmerald),
                _ => (Loc.Get("search.kindApp"), ModeCyan)
            };

            rows.Add(new SearchResultRow(
                item,
                raster,
                vector,
                kindText,
                kindBrush,
                WithAlpha(kindBrush, 38),
                pinTip));
        }

        return rows;
    }

    private string BuildHint(SearchResponse response)
    {
        if (response.Results.Count > 0)
        {
            return string.Empty;
        }

        var effective = response.EffectiveQuery?.Trim() ?? string.Empty;
        if (response.ScopeUsed == SearchFilterScope.Files && response.BackendUsed == SearchBackendKind.None)
        {
            return Loc.Get("search.filesUnavailableHint");
        }

        if (effective.Length == 0)
        {
            return response.ScopeUsed switch
            {
                SearchFilterScope.Files => Loc.Format("search.emptyFilesPrompt", PrefixDisplay),
                SearchFilterScope.Apps => Loc.Get("search.emptyApps"),
                _ => Loc.Get("search.emptyUnified")
            };
        }

        return Loc.Format("search.emptyNoResults", effective);
    }

    private void ReplaceResults(IReadOnlyList<SearchResultRow> rows)
    {
        _results = new ObservableCollection<SearchResultRow>(rows);
        OnPropertyChanged(nameof(Results));
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(ShowEmptyHint));
        OnPropertyChanged(nameof(IsShowingRecentHistory));
        _selectedIndex = rows.Count > 0 ? 0 : -1;
        OnPropertyChanged(nameof(SelectedIndex));
        OnPropertyChanged(nameof(SelectedRow));
        _hintText = rows.Count == 0 ? DefaultHint() : string.Empty;
        OnPropertyChanged(nameof(HintText));
    }

    private string DefaultHint()
    {
        var raw = _query;
        var (hasPrefix, stripped) = HybridSearchEngine.ParseQuery(raw, _config.Search.FileSearchPrefix);
        var effective = hasPrefix ? stripped : raw.Trim();

        if (_activeScope == SearchFilterScope.Files)
        {
            if (_backend == SearchBackendKind.None)
            {
                return Loc.Get("search.filesUnavailableHint");
            }

            return effective.Length == 0
                ? Loc.Format("search.emptyFilesPrompt", PrefixDisplay)
                : Loc.Format("search.emptyNoResults", effective);
        }

        if (effective.Length == 0)
        {
            return _activeScope == SearchFilterScope.Apps
                ? Loc.Get("search.emptyApps")
                : Loc.Get("search.emptyUnified");
        }

        return Loc.Format("search.emptyNoResults", effective);
    }

    private void RefreshState()
    {
        if (_results.Count == 0 && _cts is null)
        {
            _hintText = DefaultHint();
        }

        OnPropertyChanged(nameof(IsFileMode));
        OnPropertyChanged(nameof(ActiveScope));
        OnPropertyChanged(nameof(IsScopeAll));
        OnPropertyChanged(nameof(IsScopeApps));
        OnPropertyChanged(nameof(IsScopeFiles));
        OnPropertyChanged(nameof(ShowBackendBadge));
        OnPropertyChanged(nameof(IsShowingRecentHistory));
        OnPropertyChanged(nameof(RecentHeaderText));
        OnPropertyChanged(nameof(ClearHistoryText));
        OnPropertyChanged(nameof(FilterAllText));
        OnPropertyChanged(nameof(FilterAppsText));
        OnPropertyChanged(nameof(FilterFilesText));
        OnPropertyChanged(nameof(ShowPrefixHint));
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(ModeBrush));
        OnPropertyChanged(nameof(ModeBackground));
        OnPropertyChanged(nameof(PlaceholderText));
        OnPropertyChanged(nameof(PrefixHintText));
        OnPropertyChanged(nameof(FooterText));
        OnPropertyChanged(nameof(HintText));
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(ShowEmptyHint));
    }

    // ----- toast (one-shot timer, only alive while a toast is visible) -----

    private void ShowToast(string text)
    {
        _toastText = text;
        OnPropertyChanged(nameof(ToastText));
        OnPropertyChanged(nameof(HasToast));

        _toastTimer ??= CreateToastTimer();
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromMilliseconds(1800);
        _toastTimer.Start();
    }

    private DispatcherTimer CreateToastTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
        timer.Tick += OnToastTick;
        return timer;
    }

    private void OnToastTick(object? sender, EventArgs e) => StopToast();

    private void StopToast()
    {
        _toastTimer?.Stop();
        if (_toastText.Length == 0)
        {
            return;
        }

        _toastText = string.Empty;
        OnPropertyChanged(nameof(ToastText));
        OnPropertyChanged(nameof(HasToast));
    }

    // ----- plumbing -----

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        void RefreshOnLanguage()
        {
            if (_disposed)
            {
                return;
            }

            if (_results.Count > 0)
            {
                var prevIndex = _selectedIndex;
                var items = _results.Select(r => r.Item).ToArray();
                var icons = _results.Select(r => r.Icon).ToArray();
                _results = new ObservableCollection<SearchResultRow>(BuildRows(items, icons));
                OnPropertyChanged(nameof(Results));
                _selectedIndex = prevIndex >= 0 && prevIndex < _results.Count ? prevIndex : (_results.Count > 0 ? 0 : -1);
                OnPropertyChanged(nameof(SelectedIndex));
                OnPropertyChanged(nameof(SelectedRow));
            }

            RefreshState();
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(RefreshOnLanguage));
            return;
        }

        RefreshOnLanguage();
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private static Brush Frozen(byte r, byte g, byte b, byte a)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Brush WithAlpha(Brush brush, byte alpha)
    {
        if (brush is SolidColorBrush solid)
        {
            return Frozen(solid.Color.R, solid.Color.G, solid.Color.B, alpha);
        }

        return brush;
    }
}
