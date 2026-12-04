using System.Globalization;
using System.Text.Json;

namespace CyberLaunch.Core.Localization;

/// <summary>
/// JSON-backed localization service. Loads built-in locale packs (shipped next to the executable)
/// and then external community packs from the user locales directory, which override/extend
/// built-ins by locale code. Lookup order: active locale -> "en" -> key itself.
/// </summary>
public sealed class LocalizationService : ILocalizationService
{
    public const string AutoLanguage = "auto";
    public const string FallbackLanguage = "en";

    private const long MaxLocaleFileBytes = 4 * 1024 * 1024;

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private readonly object _sync = new();
    private readonly string _builtInLocalesDirectory;
    private readonly Func<string>? _osUiCultureProvider;

    private Dictionary<string, LocaleData> _locales = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<LocaleInfo> _availableLocales = [];
    private string _configuredLanguage = AutoLanguage;
    private string _activeLanguageCode = FallbackLanguage;

    public LocalizationService(
        string? builtInLocalesDirectory = null,
        string? userLocalesDirectory = null,
        Func<string>? osUiCultureProvider = null)
    {
        _builtInLocalesDirectory = string.IsNullOrWhiteSpace(builtInLocalesDirectory)
            ? Path.Combine(AppContext.BaseDirectory, "locales")
            : builtInLocalesDirectory;
        UserLocalesDirectory = string.IsNullOrWhiteSpace(userLocalesDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CyberLaunch", "locales")
            : userLocalesDirectory;
        _osUiCultureProvider = osUiCultureProvider;

        LoadAllLocales();
        _activeLanguageCode = ResolveLanguage(_configuredLanguage);
    }

    public string ConfiguredLanguage
    {
        get { lock (_sync) { return _configuredLanguage; } }
    }

    public string ActiveLanguageCode
    {
        get { lock (_sync) { return _activeLanguageCode; } }
    }

    public IReadOnlyList<LocaleInfo> AvailableLocales
    {
        get { lock (_sync) { return _availableLocales; } }
    }

    public string UserLocalesDirectory { get; }

    public event EventHandler? LanguageChanged;

    public void SetLanguage(string? languageSetting)
    {
        var configured = string.IsNullOrWhiteSpace(languageSetting) ? AutoLanguage : languageSetting.Trim();
        lock (_sync)
        {
            _configuredLanguage = configured;
            _activeLanguageCode = ResolveLanguage(configured);
        }

        RaiseLanguageChanged();
    }

    public void ReloadLocales()
    {
        lock (_sync)
        {
            LoadAllLocales();
            _activeLanguageCode = ResolveLanguage(_configuredLanguage);
        }

        RaiseLanguageChanged();
    }

    public string Get(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return string.Empty;
        }

        Dictionary<string, LocaleData> locales;
        string active;
        lock (_sync)
        {
            locales = _locales;
            active = _activeLanguageCode;
        }

        if (locales.TryGetValue(active, out var activeLocale) &&
            activeLocale.Strings.TryGetValue(key, out var value))
        {
            return value;
        }

        if (locales.TryGetValue(FallbackLanguage, out var fallbackLocale) &&
            fallbackLocale.Strings.TryGetValue(key, out var fallbackValue))
        {
            return fallbackValue;
        }

        return key;
    }

    public string Format(string key, params object[] args)
    {
        var template = Get(key);
        if (args is null || args.Length == 0)
        {
            return template;
        }

        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    /// <summary>
    /// Resolves a language setting ("auto", "ru", "ru-RU", ...) to a loaded locale code.
    /// </summary>
    private string ResolveLanguage(string configured)
    {
        string requested;
        if (string.Equals(configured, AutoLanguage, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                requested = _osUiCultureProvider?.Invoke() ?? CultureInfo.CurrentUICulture.Name;
            }
            catch
            {
                requested = string.Empty;
            }
        }
        else
        {
            requested = configured;
        }

        return MatchLoadedLocale(requested) ?? FallbackLanguage;
    }

    private string? MatchLoadedLocale(string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return null;
        }

        requested = requested.Trim().Replace('_', '-');

        if (_locales.TryGetValue(requested, out var exact))
        {
            return exact.Info.Code;
        }

        var dash = requested.IndexOf('-');
        var prefix = dash > 0 ? requested[..dash] : requested;
        if (_locales.TryGetValue(prefix, out var byPrefix))
        {
            return byPrefix.Info.Code;
        }

        // e.g. OS "pt" (or "pt-PT") with only a "pt-BR" pack installed.
        foreach (var locale in _locales.Values.OrderBy(l => l.Info.Code, StringComparer.OrdinalIgnoreCase))
        {
            var code = locale.Info.Code;
            var codeDash = code.IndexOf('-');
            var codePrefix = codeDash > 0 ? code[..codeDash] : code;
            if (string.Equals(codePrefix, prefix, StringComparison.OrdinalIgnoreCase))
            {
                return code;
            }
        }

        return null;
    }

    private void LoadAllLocales()
    {
        var locales = new Dictionary<string, LocaleData>(StringComparer.OrdinalIgnoreCase)
        {
            [FallbackLanguage] = new LocaleData(
                new LocaleInfo(FallbackLanguage, "English", "English", IsBuiltIn: true),
                new Dictionary<string, string>(BuiltInEnglishStrings, StringComparer.OrdinalIgnoreCase))
        };

        LoadDirectory(locales, _builtInLocalesDirectory, isBuiltIn: true);
        LoadDirectory(locales, UserLocalesDirectory, isBuiltIn: false);

        _locales = locales;
        _availableLocales = locales.Values
            .Select(l => l.Info)
            .OrderByDescending(i => string.Equals(i.Code, FallbackLanguage, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(i => i.IsBuiltIn)
            .ThenBy(i => i.EnglishName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void LoadDirectory(Dictionary<string, LocaleData> locales, string directory, bool isBuiltIn)
    {
        string[] files;
        try
        {
            if (!Directory.Exists(directory))
            {
                return;
            }

            files = Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return;
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (!TryReadLocaleFile(file, out var code, out var nativeName, out var englishName, out var strings))
            {
                continue;
            }

            if (locales.TryGetValue(code, out var existing))
            {
                foreach (var pair in strings)
                {
                    existing.Strings[pair.Key] = pair.Value;
                }

                existing.Info = new LocaleInfo(
                    existing.Info.Code,
                    nativeName ?? existing.Info.NativeName,
                    englishName ?? existing.Info.EnglishName,
                    existing.Info.IsBuiltIn || isBuiltIn,
                    file);
            }
            else
            {
                locales[code] = new LocaleData(
                    new LocaleInfo(code, nativeName ?? code, englishName ?? nativeName ?? code, isBuiltIn, file),
                    new Dictionary<string, string>(strings, StringComparer.OrdinalIgnoreCase));
            }
        }
    }

    private static bool TryReadLocaleFile(
        string path,
        out string code,
        out string? nativeName,
        out string? englishName,
        out Dictionary<string, string> strings)
    {
        code = string.Empty;
        nativeName = null;
        englishName = null;
        strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0 || info.Length > MaxLocaleFileBytes)
            {
                return false;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path), JsonOptions);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (TryGetPropertyIgnoreCase(root, "meta", out var meta) && meta.ValueKind == JsonValueKind.Object)
            {
                code = GetString(meta, "code") ?? string.Empty;
                nativeName = GetString(meta, "nativeName");
                englishName = GetString(meta, "englishName");
            }

            if (string.IsNullOrWhiteSpace(code))
            {
                code = Path.GetFileNameWithoutExtension(path);
            }

            code = code.Trim().Replace('_', '-');
            if (string.IsNullOrWhiteSpace(code) || code.Length > 32)
            {
                return false;
            }

            if (TryGetPropertyIgnoreCase(root, "strings", out var stringsElement) &&
                stringsElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in stringsElement.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(prop.Name))
                    {
                        strings[prop.Name] = prop.Value.GetString() ?? string.Empty;
                    }
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string name, out JsonElement value)
    {
        foreach (var prop in element.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? GetString(JsonElement element, string name)
    {
        if (TryGetPropertyIgnoreCase(element, name, out var value) && value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString();
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }

        return null;
    }

    private void RaiseLanguageChanged() => LanguageChanged?.Invoke(this, EventArgs.Empty);

    private sealed class LocaleData(LocaleInfo info, Dictionary<string, string> strings)
    {
        public LocaleInfo Info { get; set; } = info;
        public Dictionary<string, string> Strings { get; } = strings;
    }

    /// <summary>
    /// Minimal in-memory English strings used when en.json is not on disk (unit tests, broken installs).
    /// Values mirror src/CyberLaunch.App/locales/en.json.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> BuiltInEnglishStrings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["common.ok"] = "OK",
        ["common.cancel"] = "Cancel",
        ["common.close"] = "Close",
        ["common.save"] = "Save",
        ["common.delete"] = "Delete",
        ["common.add"] = "Add",
        ["common.remove"] = "Remove",
        ["common.reset"] = "Reset",
        ["common.warning"] = "Warning",
        ["common.error"] = "Error",
        ["common.notFound"] = "Not found",
        ["common.custom"] = "Custom",
        ["defaults.rootTitle"] = "Main",
        ["defaults.browser"] = "Browser",
        ["defaults.explorer"] = "Explorer",
        ["defaults.terminal"] = "Terminal",
        ["defaults.system"] = "System",
        ["defaults.emptySlot"] = "+ Add",
        ["defaults.untitled"] = "Untitled",
        ["defaults.sysLock"] = "Lock",
        ["defaults.sysSleep"] = "Sleep",
        ["defaults.sysTaskManager"] = "Task Manager",
        ["defaults.sysRunDialog"] = "Run",
        ["defaults.sysOpenSettings"] = "Windows Settings",
        ["defaults.sysRestartExplorer"] = "Restart Explorer",
        ["studio.import.issueMissingTarget"] = "Application or folder not found on this PC",
        ["studio.import.issueMissingIcon"] = "Custom icon file not found; using default icon",
        ["studio.import.issueRemappedPath"] = "Path automatically remapped for current user",
        ["studio.import.issueMissingMonitor"] = "Pinned monitor not connected; switched to Cursor Monitor",
        ["studio.import.issueHotkeyConflict"] = "Hotkey is already in use by Windows or another app",
        ["studio.import.issueInvalidTarget"] = "Target format is invalid",
        ["errors.exportFailed"] = "Could not export profile: {0}",
        ["errors.importFailed"] = "Could not import profile: {0}"
    };
}
