using System.Text.Json;
using CyberLaunch.Core.Config;

namespace CyberLaunch.Core.Search;

public interface ISearchHistoryStore
{
    IReadOnlyList<SearchResultItem> Load();
    void Record(SearchResultItem item);
    void Clear();
}

/// <summary>
/// Thread-safe, atomic local JSON persistence for the last 5 items launched from Quick Search.
/// Zero background timers or telemetry.
/// </summary>
public sealed class SearchHistoryStore : ISearchHistoryStore
{
    public const int MaxEntries = 5;

    private readonly string _filePath;
    private readonly object _lock = new();
    private List<SearchResultItem>? _cached;

    public SearchHistoryStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CyberLaunch",
                "search-history.json")
            : filePath;
    }

    public IReadOnlyList<SearchResultItem> Load()
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            return _cached!.ToArray();
        }
    }

    public void Record(SearchResultItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        lock (_lock)
        {
            EnsureLoadedLocked();
            var list = _cached!;
            var key = HybridSearchEngine.NormalizeTargetKey(item);
            list.RemoveAll(existing => string.Equals(
                HybridSearchEngine.NormalizeTargetKey(existing),
                key,
                StringComparison.Ordinal));

            list.Insert(0, item);
            if (list.Count > MaxEntries)
            {
                list.RemoveRange(MaxEntries, list.Count - MaxEntries);
            }

            WriteAtomicLocked(list);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _cached = [];
            try
            {
                if (File.Exists(_filePath))
                {
                    File.Delete(_filePath);
                }
            }
            catch
            {
                WriteAtomicLocked(_cached);
            }
        }
    }

    private void EnsureLoadedLocked()
    {
        if (_cached is not null)
        {
            return;
        }

        _cached = [];
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var json = File.ReadAllText(_filePath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            var entries = JsonSerializer.Deserialize<List<SearchHistoryEntry>>(json, ConfigJsonOptions.Default);
            if (entries is null || entries.Count == 0)
            {
                return;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (entry is null)
                {
                    continue;
                }

                var item = entry.ToSearchResultItem();
                if (string.IsNullOrWhiteSpace(item.Title) && string.IsNullOrWhiteSpace(item.Target))
                {
                    continue;
                }

                var key = HybridSearchEngine.NormalizeTargetKey(item);
                if (seen.Add(key))
                {
                    _cached.Add(item);
                    if (_cached.Count >= MaxEntries)
                    {
                        break;
                    }
                }
            }
        }
        catch
        {
            _cached = [];
        }
    }

    private void WriteAtomicLocked(IReadOnlyList<SearchResultItem> items)
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var entries = items.Select(SearchHistoryEntry.From).ToArray();
            var json = JsonSerializer.Serialize(entries, ConfigJsonOptions.Default);
            var tmpPath = _filePath + $".{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmpPath, json);
            File.Move(tmpPath, _filePath, overwrite: true);
        }
        catch
        {
            // History persistence must never break search activation.
        }
    }

    private sealed class SearchHistoryEntry
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public SearchResultKind Kind { get; set; }
        public ActionType ActionType { get; set; }
        public string Target { get; set; } = string.Empty;
        public string Arguments { get; set; } = string.Empty;
        public string WorkingDirectory { get; set; } = string.Empty;
        public string? IconPath { get; set; }
        public string? VectorIconKey { get; set; }
        public bool CanPinToWheel { get; set; } = true;
        public bool CanRunAsAdmin { get; set; }
        public bool CanOpenLocation { get; set; }

        public static SearchHistoryEntry From(SearchResultItem item) => new()
        {
            Id = item.Id,
            Title = item.Title,
            Subtitle = item.Subtitle,
            Kind = item.Kind,
            ActionType = item.ActionType,
            Target = item.Target,
            Arguments = item.Arguments,
            WorkingDirectory = item.WorkingDirectory,
            IconPath = item.IconPath,
            VectorIconKey = item.VectorIconKey,
            CanPinToWheel = item.CanPinToWheel,
            CanRunAsAdmin = item.CanRunAsAdmin,
            CanOpenLocation = item.CanOpenLocation
        };

        public SearchResultItem ToSearchResultItem() => new(
            Id: string.IsNullOrWhiteSpace(Id) ? $"hist:{Target}" : Id,
            Title: Title,
            Subtitle: Subtitle,
            Kind: Kind,
            ActionType: ActionType,
            Target: Target,
            Arguments: Arguments,
            WorkingDirectory: WorkingDirectory,
            IconPath: IconPath,
            VectorIconKey: VectorIconKey,
            Score: 0.0,
            CanPinToWheel: CanPinToWheel,
            CanRunAsAdmin: CanRunAsAdmin,
            CanOpenLocation: CanOpenLocation);
    }
}
