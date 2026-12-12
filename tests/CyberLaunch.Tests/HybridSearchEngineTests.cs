using CyberLaunch.Core.Config;
using CyberLaunch.Core.Localization;
using CyberLaunch.Core.Search;

namespace CyberLaunch.Tests;

public sealed class HybridSearchEngineTests
{
    [Fact]
    public void FuzzyMatcher_OrdersExactPrefixWordAcronymSubstringSubsequenceAndNoMatch()
    {
        var exact = FuzzyMatcher.Score("Visual Studio Code", "Visual Studio Code");
        var prefix = FuzzyMatcher.Score("Visual", "Visual Studio Code");
        var wordPrefix = FuzzyMatcher.Score("Studio", "Visual Studio Code");
        var acronym = FuzzyMatcher.Score("vsc", "Visual Studio Code");
        var substring = FuzzyMatcher.Score("tudi", "Visual Studio Code");
        var subsequence = FuzzyMatcher.Score("vsce", "Visual Studio Code");
        var noMatch = FuzzyMatcher.Score("xyz", "Visual Studio Code");

        Assert.True(exact > prefix);
        Assert.True(prefix > wordPrefix);
        Assert.True(wordPrefix > acronym);
        Assert.True(acronym > substring);
        Assert.True(substring > subsequence);
        Assert.True(subsequence > 0);
        Assert.Equal(0.0, noMatch);
    }

    [Fact]
    public void FuzzyMatcher_SupportsRussianUnicodeAcronymsAndYoFolding()
    {
        Assert.True(FuzzyMatcher.Score("дисп", "Диспетчер задач") > 800);
        Assert.True(FuzzyMatcher.Score("дз", "Диспетчер задач") >= 600);
        Assert.True(FuzzyMatcher.Score("задач", "Диспетчер задач") > 650);
        Assert.Equal(FuzzyMatcher.ExactScore, FuzzyMatcher.Score("ежик", "Ёжик"));
        Assert.Equal(0.0, FuzzyMatcher.Score("   ", "Терминал"));
        Assert.Equal(0.0, FuzzyMatcher.Score("term", ""));
    }

    [Fact]
    public async Task SearchAsync_DefaultMode_SearchesAppsWheelSubmenusAndSystemWithoutTouchingFileProviders()
    {
        var spyFileProvider = new FakeFileProvider(SearchBackendKind.EverythingIpc, available: true,
        [
            new SearchResultItem("file-1", "report.pdf", @"C:\Docs", SearchResultKind.File, ActionType.LaunchApp, @"C:\Docs\report.pdf")
        ]);

        var appsProvider = new FakeInstalledAppsProvider(
        [
            new SearchResultItem("app-vscode", "Visual Studio Code", "App", SearchResultKind.InstalledApp, ActionType.LaunchApp, @"C:\Apps\Code.exe"),
            new SearchResultItem("app-term", "Windows Terminal", "App", SearchResultKind.InstalledApp, ActionType.LaunchApp, "wt.exe"),
            new SearchResultItem("app-paint", "Paint", "App", SearchResultKind.InstalledApp, ActionType.LaunchApp, "mspaint.exe")
        ]);

        var loc = new FakeLocalization(new Dictionary<string, string>
        {
            ["enums.SystemCommandKind.OpenWindowsSettings"] = "Параметры Windows",
            ["enums.SystemCommandKind.Lock"] = "Блокировка ПК"
        });

        var config = DefaultConfigFactory.CreateDefault("chrome.exe", "Chrome");
        config.RootMenu.Slices.Add(new SliceItem
        {
            Id = "sub-dev",
            Label = "Dev",
            ActionType = ActionType.Submenu,
            Children =
            [
                new SliceItem { Id = "sub-code", Label = "VS Code Wheel", ActionType = ActionType.LaunchApp, Target = @"C:\Apps\Code.exe" }
            ]
        });

        var engine = new HybridSearchEngine(appsProvider, [spyFileProvider], loc);

        // Acronym hits deduplicated VS Code (wheel slice wins, so CanPinToWheel is false)
        var vscResponse = await engine.SearchAsync("vsc", config, SearchFilterScope.Apps);
        Assert.False(vscResponse.IsFileMode);
        Assert.Equal(SearchBackendKind.AppsAndMenu, vscResponse.BackendUsed);
        Assert.Equal(0, spyFileProvider.SearchCallCount);
        var codeItem = Assert.Single(vscResponse.Results);
        Assert.Equal("VS Code Wheel", codeItem.Title);
        Assert.Equal(SearchResultKind.WheelSlice, codeItem.Kind);
        Assert.False(codeItem.CanPinToWheel);

        // System command NOT on the default wheel is still searchable with localized title
        var winSettings = await engine.SearchAsync("парам", config, SearchFilterScope.Apps);
        var sysItem = Assert.Single(winSettings.Results, r => r.Kind == SearchResultKind.SystemCommand && r.Target == nameof(SystemCommandKind.OpenWindowsSettings));
        Assert.Equal("Параметры Windows", sysItem.Title);
        Assert.True(sysItem.CanPinToWheel);

        // System command ALREADY on the wheel (Russian label vs English target) keeps WheelSlice identity
        var lockResp = await engine.SearchAsync("Lock", config, SearchFilterScope.Apps);
        var lockItem = Assert.Single(lockResp.Results, r => r.Target == nameof(SystemCommandKind.Lock));
        Assert.Equal(SearchResultKind.WheelSlice, lockItem.Kind);
        Assert.False(lockItem.CanPinToWheel);

        // Even with 2+ chars, SearchFilterScope.Apps never invokes file providers
        Assert.Equal(0, spyFileProvider.SearchCallCount);
    }

    [Fact]
    public async Task SearchAsync_EmptyQuery_ReturnsEmptyWithPromptHint()
    {
        var engine = new HybridSearchEngine();
        var config = DefaultConfigFactory.CreateDefault();

        var response = await engine.SearchAsync("   ", config);

        Assert.False(response.IsFileMode);
        Assert.Equal(SearchBackendKind.AppsAndMenu, response.BackendUsed);
        Assert.Empty(response.Results);
        Assert.Equal(HybridSearchEngine.HintEmptyUnified, response.HintKey);

        var appsOnlyEmpty = await engine.SearchAsync("   ", config, SearchFilterScope.Apps);
        Assert.Equal(HybridSearchEngine.HintEmptyApps, appsOnlyEmpty.HintKey);
    }

    [Fact]
    public async Task SearchAsync_PrefixSeparation_SlashAndLeadingSpace()
    {
        var everything = new FakeFileProvider(SearchBackendKind.EverythingIpc, available: true,
        [
            new SearchResultItem("f1", "budget.xlsx", @"D:\Work", SearchResultKind.File, ActionType.LaunchApp, @"D:\Work\budget.xlsx")
        ]);
        var apps = new FakeInstalledAppsProvider(
        [
            new SearchResultItem("a1", "Budget App", "App", SearchResultKind.InstalledApp, ActionType.LaunchApp, @"C:\Apps\budget.exe")
        ]);
        var engine = new HybridSearchEngine(apps, [everything]);

        // Default "/" prefix: empty after "/" returns emptyFilesPrompt
        var slashConfig = DefaultConfigFactory.CreateDefault();
        slashConfig.Search.FileSearchPrefix = "/";
        var emptyFiles = await engine.SearchAsync(" / ", slashConfig);
        Assert.True(emptyFiles.IsFileMode);
        Assert.Equal(string.Empty, emptyFiles.EffectiveQuery);
        Assert.Empty(emptyFiles.Results);
        Assert.Equal(HybridSearchEngine.HintEmptyFilesPrompt, emptyFiles.HintKey);
        Assert.Equal(0, everything.SearchCallCount);

        // "/budget" runs file search and skips apps
        var slashSearch = await engine.SearchAsync("/budget", slashConfig);
        Assert.True(slashSearch.IsFileMode);
        Assert.Equal("budget", slashSearch.EffectiveQuery);
        Assert.Equal(SearchBackendKind.EverythingIpc, slashSearch.BackendUsed);
        Assert.Single(slashSearch.Results);
        Assert.Equal("budget.xlsx", slashSearch.Results[0].Title);
        Assert.Equal(1, everything.SearchCallCount);

        // Leading-space prefix mode: "budget" searches apps, " budget" searches files
        var spaceConfig = DefaultConfigFactory.CreateDefault();
        spaceConfig.Search.FileSearchPrefix = " ";

        var noLeadingSpace = await engine.SearchAsync("budget", spaceConfig, SearchFilterScope.Apps);
        Assert.False(noLeadingSpace.IsFileMode);
        Assert.Single(noLeadingSpace.Results);
        Assert.Equal("Budget App", noLeadingSpace.Results[0].Title);
        Assert.Equal(1, everything.SearchCallCount);

        var leadingSpaceOnly = await engine.SearchAsync("   ", spaceConfig);
        Assert.True(leadingSpaceOnly.IsFileMode);
        Assert.Equal(HybridSearchEngine.HintEmptyFilesPrompt, leadingSpaceOnly.HintKey);

        var leadingSpaceQuery = await engine.SearchAsync(" budget", spaceConfig);
        Assert.True(leadingSpaceQuery.IsFileMode);
        Assert.Equal("budget", leadingSpaceQuery.EffectiveQuery);
        Assert.Equal(2, everything.SearchCallCount);
    }

    [Fact]
    public async Task SearchAsync_FileMode_PrefersEverythingThenFallsBackToWindowsSearchOrUnavailableHint()
    {
        var everythingResult = new SearchResultItem("e1", "notes.md", @"C:\Notes", SearchResultKind.File, ActionType.LaunchApp, @"C:\Notes\notes.md");
        var windowsResult = new SearchResultItem("w1", "notes.txt", @"C:\Docs", SearchResultKind.File, ActionType.LaunchApp, @"C:\Docs\notes.txt");

        var everything = new FakeFileProvider(SearchBackendKind.EverythingIpc, available: true, [everythingResult]);
        var windows = new FakeFileProvider(SearchBackendKind.WindowsSearchIndex, available: true, [windowsResult]);
        var engine = new HybridSearchEngine(null, [windows, everything]);
        var config = DefaultConfigFactory.CreateDefault();

        Assert.True(engine.IsEverythingAvailable);

        // Priority 1: Everything IPC wins over Windows Search regardless of list order
        var primary = await engine.SearchAsync("/notes", config);
        Assert.Equal(SearchBackendKind.EverythingIpc, primary.BackendUsed);
        Assert.Equal("notes.md", Assert.Single(primary.Results).Title);
        Assert.Equal(1, everything.SearchCallCount);
        Assert.Equal(0, windows.SearchCallCount);

        // Priority 2: Everything disabled -> Windows Search fallback
        config.Search.UseEverythingIpc = false;
        var disabledFallback = await engine.SearchAsync("/notes", config);
        Assert.Equal(SearchBackendKind.WindowsSearchIndex, disabledFallback.BackendUsed);
        Assert.Equal("notes.txt", Assert.Single(disabledFallback.Results).Title);

        // Priority 2b: Everything unavailable -> Windows Search fallback
        config.Search.UseEverythingIpc = true;
        everything.Available = false;
        Assert.False(engine.IsEverythingAvailable);
        var unavailableFallback = await engine.SearchAsync("/notes", config);
        Assert.Equal(SearchBackendKind.WindowsSearchIndex, unavailableFallback.BackendUsed);

        // Priority 2c: Everything throws at runtime -> Windows Search fallback
        everything.Available = true;
        everything.ThrowOnSearch = true;
        var exceptionFallback = await engine.SearchAsync("/notes", config);
        Assert.Equal(SearchBackendKind.WindowsSearchIndex, exceptionFallback.BackendUsed);

        // Priority 3: Both unavailable -> None + hint
        everything.Available = false;
        windows.Available = false;
        var none = await engine.SearchAsync("/notes", config);
        Assert.Equal(SearchBackendKind.None, none.BackendUsed);
        Assert.Empty(none.Results);
        Assert.Equal(HybridSearchEngine.HintFilesUnavailable, none.HintKey);
    }

    [Fact]
    public async Task SearchAsync_CapsResultsAtMaxResultsAndRespectsInvalidateAppCache()
    {
        var apps = Enumerable.Range(1, 20)
            .Select(i => new SearchResultItem($"a-{i}", $"App {i}", "App", SearchResultKind.InstalledApp, ActionType.LaunchApp, $@"C:\Apps\app{i}.exe"))
            .ToArray();
        var files = Enumerable.Range(1, 20)
            .Select(i => new SearchResultItem($"f-{i}", $"file{i}.txt", @"C:\Data", SearchResultKind.File, ActionType.LaunchApp, $@"C:\Data\file{i}.txt"))
            .ToArray();

        var appProvider = new FakeInstalledAppsProvider(apps);
        var fileProvider = new FakeFileProvider(SearchBackendKind.EverythingIpc, true, files);
        var engine = new HybridSearchEngine(appProvider, [fileProvider]);

        var config = DefaultConfigFactory.CreateDefault();
        config.Search.MaxResults = 5;

        var appRes1 = await engine.SearchAsync("App", config);
        var appRes2 = await engine.SearchAsync("App", config);
        Assert.Equal(5, appRes1.Results.Count);
        Assert.Equal(5, appRes2.Results.Count);
        Assert.Equal(1, appProvider.CallCount);
        Assert.False(appProvider.LastForceRefresh);

        engine.InvalidateAppCache();
        await engine.SearchAsync("App", config);
        Assert.Equal(2, appProvider.CallCount);
        Assert.True(appProvider.LastForceRefresh);

        var fileRes = await engine.SearchAsync("/file", config);
        Assert.Equal(5, fileRes.Results.Count);
    }

    [Fact]
    public async Task SearchAsync_UnifiedAllScope_SkipsFilesUnderTwoCharsAndMergesAppsThenFilesAbove()
    {
        var fileProvider = new QueryAwareFileProvider(SearchBackendKind.EverythingIpc, available: true,
        [
            new SearchResultItem("f1", "budget-2026.xlsx", @"D:\Work", SearchResultKind.File, ActionType.LaunchApp, @"D:\Work\budget-2026.xlsx"),
            new SearchResultItem("f2", "budget-notes.md", @"D:\Work", SearchResultKind.File, ActionType.LaunchApp, @"D:\Work\budget-notes.md"),
            new SearchResultItem("f3", "budget-archive", @"D:\Work", SearchResultKind.Folder, ActionType.OpenFolder, @"D:\Work\budget-archive")
        ]);
        var apps = new FakeInstalledAppsProvider(
        [
            new SearchResultItem("a1", "Budget App", "App", SearchResultKind.InstalledApp, ActionType.LaunchApp, @"C:\Apps\budget.exe"),
            new SearchResultItem("a2", "Budget Planner", "App", SearchResultKind.InstalledApp, ActionType.LaunchApp, @"C:\Apps\planner.exe"),
            new SearchResultItem("a3", "Budget Tracker", "App", SearchResultKind.InstalledApp, ActionType.LaunchApp, @"C:\Apps\tracker.exe")
        ]);
        var engine = new HybridSearchEngine(apps, [fileProvider]);
        var config = DefaultConfigFactory.CreateDefault();
        config.Search.MaxResults = 4;

        // 1-char query in All scope stays strictly local (0 ms, no file IPC)
        var shortQuery = await engine.SearchAsync("b", config, SearchFilterScope.All);
        Assert.Empty(fileProvider.Queries);
        Assert.All(shortQuery.Results, r =>
            Assert.True(r.Kind is SearchResultKind.InstalledApp or SearchResultKind.WheelSlice or SearchResultKind.SystemCommand));

        // 2+ char query merges apps on top + reserved file slots below up to MaxResults
        var unified = await engine.SearchAsync("bu", config, SearchFilterScope.All);
        Assert.Single(fileProvider.Queries);
        Assert.Equal(4, unified.Results.Count);
        Assert.Contains(unified.Results, r => r.Kind == SearchResultKind.InstalledApp);
        Assert.Contains(unified.Results, r => r.Kind is SearchResultKind.File or SearchResultKind.Folder);

        // Apps appear before files
        var firstFileIdx = unified.Results.ToList().FindIndex(r => r.Kind is SearchResultKind.File or SearchResultKind.Folder);
        var lastAppIdx = unified.Results.ToList().FindLastIndex(r => r.Kind is SearchResultKind.InstalledApp or SearchResultKind.WheelSlice or SearchResultKind.SystemCommand);
        Assert.True(lastAppIdx < firstFileIdx);

        // Slash prefix still forces Files scope even when Scope = All
        var forcedFiles = await engine.SearchAsync("/bu", config, SearchFilterScope.All);
        Assert.True(forcedFiles.IsFileMode);
        Assert.Equal(SearchFilterScope.Files, forcedFiles.ScopeUsed);
        Assert.All(forcedFiles.Results, r => Assert.True(r.Kind is SearchResultKind.File or SearchResultKind.Folder));
    }

    [Fact]
    public async Task SearchAsync_LayoutAutoCorrection_FindsAppsAndFilesAcrossMistypedLayouts()
    {
        var fileProvider = new QueryAwareFileProvider(SearchBackendKind.EverythingIpc, available: true,
        [
            new SearchResultItem("f1", "report-q4.pdf", @"C:\Docs", SearchResultKind.File, ActionType.LaunchApp, @"C:\Docs\report-q4.pdf"),
            new SearchResultItem("f2", "zip-archive.7z", @"C:\Docs", SearchResultKind.File, ActionType.LaunchApp, @"C:\Docs\zip-archive.7z")
        ]);
        var apps = new FakeInstalledAppsProvider(
        [
            new SearchResultItem("a-npp", "Notepad++", "App", SearchResultKind.InstalledApp, ActionType.LaunchApp, @"C:\Apps\notepad++.exe"),
            new SearchResultItem("a-exp", "Проводник", "App", SearchResultKind.InstalledApp, ActionType.LaunchApp, "explorer.exe")
        ]);
        var engine = new HybridSearchEngine(apps, [fileProvider]);
        var config = DefaultConfigFactory.CreateDefault();

        // Russian keystrokes on English word: "тщеу" -> "note" -> Notepad++
        var mistypedRu = await engine.SearchAsync("тщеу", config, SearchFilterScope.Apps);
        Assert.Contains(mistypedRu.Results, r => r.Title == "Notepad++");

        // Latin keystrokes on Russian word: "ghjdjlybr" -> "проводник"
        var mistypedEn = await engine.SearchAsync("ghjdjlybr", config, SearchFilterScope.Apps);
        Assert.Contains(mistypedEn.Results, r => r.Title == "Проводник");

        // Mistyped file query: "/кузщке" -> tries "кузщке" (0 hits), retries "report" -> finds report-q4.pdf!
        var mistypedFile = await engine.SearchAsync("/кузщке", config, SearchFilterScope.Files);
        Assert.Equal("report-q4.pdf", Assert.Single(mistypedFile.Results).Title);
        Assert.Equal(["кузщке", "report"], fileProvider.Queries);

        // Arbitrary multi-layout custom converter (e.g. German QWERTZ "яшз" -> "zip") works identically
        var qwertzEngine = new HybridSearchEngine(apps, [fileProvider], layoutConverter: new StubQwertzConverter());
        var customLayoutFile = await qwertzEngine.SearchAsync("яшз", config, SearchFilterScope.Files);
        Assert.Equal("zip-archive.7z", Assert.Single(customLayoutFile.Results).Title);
    }

    [Fact]
    public async Task SearchAsync_EverythingTimeout_FallsBackToWindowsSearchWithoutRetryingVariants()
    {
        var everything = new TimeoutFileProvider(SearchBackendKind.EverythingIpc);
        var windows = new FakeFileProvider(
            SearchBackendKind.WindowsSearchIndex,
            available: true,
            [new SearchResultItem("w1", "report-q4.pdf", @"C:\Docs", SearchResultKind.File, ActionType.LaunchApp, @"C:\Docs\report-q4.pdf")]);

        var engine = new HybridSearchEngine(null, [everything, windows]);
        var config = DefaultConfigFactory.CreateDefault();

        // Query has multiple layout variants ("кузщке" + "report"), yet timed-out Everything must be called only once.
        var res = await engine.SearchAsync("/кузщке", config, SearchFilterScope.Files);

        Assert.Equal(1, everything.SearchCallCount);
        Assert.Equal(SearchBackendKind.WindowsSearchIndex, res.BackendUsed);
        Assert.Equal("report-q4.pdf", Assert.Single(res.Results).Title);
    }

    private sealed class TimeoutFileProvider(SearchBackendKind backend) : IFileSearchProvider
    {
        public int SearchCallCount { get; private set; }
        public SearchBackendKind Backend => backend;
        public bool IsAvailable() => true;

        public Task<IReadOnlyList<SearchResultItem>> SearchAsync(
            string query,
            int maxResults,
            CancellationToken cancellationToken)
        {
            SearchCallCount++;
            return Task.FromException<IReadOnlyList<SearchResultItem>>(new TimeoutException("Simulated IPC timeout"));
        }
    }

    private sealed class StubQwertzConverter : IKeyboardLayoutConverter
    {
        public IReadOnlyList<string> ExpandAcrossInstalledLayouts(string query) =>
            string.Equals(query, "яшз", StringComparison.OrdinalIgnoreCase)
                ? [query, "zip"]
                : [query];
    }

    private sealed class QueryAwareFileProvider(
        SearchBackendKind backend,
        bool available,
        IReadOnlyList<SearchResultItem> corpus) : IFileSearchProvider
    {
        public List<string> Queries { get; } = [];
        public SearchBackendKind Backend => backend;
        public bool IsAvailable() => available;

        public Task<IReadOnlyList<SearchResultItem>> SearchAsync(string query, int maxResults, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            var matched = corpus
                .Where(item => item.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
                .Take(maxResults)
                .ToArray();
            return Task.FromResult<IReadOnlyList<SearchResultItem>>(matched);
        }
    }

    private sealed class FakeInstalledAppsProvider(IReadOnlyList<SearchResultItem> items) : IInstalledAppsProvider
    {
        public int CallCount { get; private set; }
        public bool LastForceRefresh { get; private set; }

        public IReadOnlyList<SearchResultItem> GetInstalledApps(bool forceRefresh = false)
        {
            CallCount++;
            LastForceRefresh = forceRefresh;
            return items;
        }
    }

    private sealed class FakeFileProvider(
        SearchBackendKind backend,
        bool available,
        IReadOnlyList<SearchResultItem> results) : IFileSearchProvider
    {
        public SearchBackendKind Backend => backend;
        public bool Available { get; set; } = available;
        public bool ThrowOnSearch { get; set; }
        public int SearchCallCount { get; private set; }

        public bool IsAvailable() => Available;

        public Task<IReadOnlyList<SearchResultItem>> SearchAsync(
            string query,
            int maxResults,
            CancellationToken cancellationToken)
        {
            SearchCallCount++;
            if (ThrowOnSearch)
            {
                throw new InvalidOperationException("Simulated IPC disconnect");
            }

            return Task.FromResult<IReadOnlyList<SearchResultItem>>(results.Take(maxResults).ToArray());
        }
    }

    private sealed class FakeLocalization(IReadOnlyDictionary<string, string> entries) : ILocalizationService
    {
        public string ConfiguredLanguage => "ru";
        public string ActiveLanguageCode => "ru";
        public IReadOnlyList<LocaleInfo> AvailableLocales => [];
        public string UserLocalesDirectory => string.Empty;
        public event EventHandler? LanguageChanged { add { } remove { } }

        public void SetLanguage(string? languageSetting) { }
        public void ReloadLocales() { }
        public string Get(string key) => entries.TryGetValue(key, out var val) ? val : key;
        public string Format(string key, params object[] args) => string.Format(Get(key), args);
    }
}
