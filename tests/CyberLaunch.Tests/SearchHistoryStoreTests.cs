using System.IO;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Search;
using CyberLaunch.Platform.Search;

namespace CyberLaunch.Tests;

public sealed class SearchHistoryStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _historyPath;

    public SearchHistoryStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cyberlaunch-history-test-{Guid.NewGuid():N}");
        _historyPath = Path.Combine(_tempDir, "search-history.json");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup races.
        }
    }

    [Fact]
    public void Store_RecordsUpToFiveDistinctMruItemsPersistsAndClears()
    {
        var store = new SearchHistoryStore(_historyPath);
        Assert.Empty(store.Load());

        for (var i = 1; i <= 6; i++)
        {
            store.Record(new SearchResultItem(
                $"id-{i}",
                $"App {i}",
                "App",
                SearchResultKind.InstalledApp,
                ActionType.LaunchApp,
                $@"C:\Apps\app{i}.exe"));
        }

        // Duplicate launch of App 3 moves it to the top instead of creating a duplicate
        store.Record(new SearchResultItem(
            "id-3-dup",
            "App 3",
            "Wheel",
            SearchResultKind.WheelSlice,
            ActionType.LaunchApp,
            $@"C:\Apps\app3.exe"));

        var loaded = store.Load();
        Assert.Equal(SearchHistoryStore.MaxEntries, loaded.Count);
        Assert.Equal(["App 3", "App 6", "App 5", "App 4", "App 2"], loaded.Select(x => x.Title).ToArray());

        // Fresh store instance reads back from disk atomically
        var reloaded = new SearchHistoryStore(_historyPath).Load();
        Assert.Equal(loaded.Select(x => x.Title), reloaded.Select(x => x.Title));

        store.Clear();
        Assert.Empty(store.Load());
        Assert.Empty(new SearchHistoryStore(_historyPath).Load());
    }

    [Fact]
    public void Store_CorruptJson_RecoversGracefullyAsEmpty()
    {
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(_historyPath, "{ not valid json [");

        var store = new SearchHistoryStore(_historyPath);
        Assert.Empty(store.Load());
    }

    [Fact]
    public void WindowsKeyboardLayoutConverter_ReturnsOriginalQueryAndHandlesLiveLayoutsSafely()
    {
        var converter = new WindowsKeyboardLayoutConverter();

        Assert.Empty(converter.ExpandAcrossInstalledLayouts("   "));

        var expanded = converter.ExpandAcrossInstalledLayouts("еукь");
        Assert.True(expanded.Count >= 1);
        Assert.Equal("еукь", expanded[0]);
        Assert.Contains(expanded, v => string.Equals(v, "term", StringComparison.OrdinalIgnoreCase));
    }
}
