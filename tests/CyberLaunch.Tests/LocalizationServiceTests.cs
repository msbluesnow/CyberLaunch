using System.Text;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Localization;

namespace CyberLaunch.Tests;

public sealed class LocalizationServiceTests : IDisposable
{
    private readonly string _root;
    private readonly string _builtInDir;
    private readonly string _userDir;

    public LocalizationServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"CyberLaunchLocTests_{Guid.NewGuid():N}");
        _builtInDir = Path.Combine(_root, "builtin");
        _userDir = Path.Combine(_root, "user");
        Directory.CreateDirectory(_builtInDir);
        Directory.CreateDirectory(_userDir);

        WriteLocale(_builtInDir, "en.json", "en", "English", "English", new()
        {
            ["common.ok"] = "OK",
            ["greeting"] = "Hello, {0}!",
            ["onlyEnglish"] = "English only",
            ["defaults.emptySlot"] = "+ Add"
        });
        WriteLocale(_builtInDir, "ru.json", "ru", "Русский", "Russian", new()
        {
            ["common.ok"] = "ОК",
            ["greeting"] = "Привет, {0}!",
            ["defaults.emptySlot"] = "+ Добавить"
        });
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Auto_ResolvesExactOsCulture()
    {
        var loc = new LocalizationService(_builtInDir, _userDir, () => "ru");

        Assert.Equal("auto", loc.ConfiguredLanguage);
        Assert.Equal("ru", loc.ActiveLanguageCode);
        Assert.Equal("ОК", loc.Get("common.ok"));
    }

    [Theory]
    [InlineData("ru-RU", "ru")]
    [InlineData("ru_RU", "ru")]
    [InlineData("en-GB", "en")]
    [InlineData("fr-FR", "en")]
    [InlineData("", "en")]
    public void Auto_ResolvesTwoLetterPrefixOrFallsBackToEnglish(string osCulture, string expected)
    {
        var loc = new LocalizationService(_builtInDir, _userDir, () => osCulture);
        Assert.Equal(expected, loc.ActiveLanguageCode);
    }

    [Fact]
    public void Auto_ThrowingCultureProvider_FallsBackToEnglish()
    {
        var loc = new LocalizationService(_builtInDir, _userDir, () => throw new InvalidOperationException());
        Assert.Equal("en", loc.ActiveLanguageCode);
    }

    [Fact]
    public void Get_FallsBackToEnglishThenKey()
    {
        var loc = new LocalizationService(_builtInDir, _userDir, () => "ru-RU");

        Assert.Equal("English only", loc.Get("onlyEnglish"));
        Assert.Equal("missing.key", loc.Get("missing.key"));
        Assert.Equal(string.Empty, loc.Get(string.Empty));
    }

    [Fact]
    public void Format_FormatsAndNeverThrows()
    {
        var loc = new LocalizationService(_builtInDir, _userDir, () => "en");

        Assert.Equal("Hello, Neo!", loc.Format("greeting", "Neo"));
        // Missing args -> template returned unchanged instead of FormatException.
        Assert.Equal("Hello, {0}!", loc.Format("greeting"));
        Assert.Equal("Hello, {0}!", loc.Format("greeting", null!));

        WriteLocale(_userDir, "en-broken.json", "en", "English", "English", new() { ["broken"] = "Value {1} {" });
        loc.ReloadLocales();
        Assert.Equal("Value {1} {", loc.Format("broken", "only-one"));
    }

    [Fact]
    public void SetLanguage_UpdatesConfiguredAndActiveAndRaisesEvent()
    {
        var loc = new LocalizationService(_builtInDir, _userDir, () => "en-US");
        var raised = 0;
        loc.LanguageChanged += (_, _) => raised++;

        loc.SetLanguage("ru");
        Assert.Equal("ru", loc.ConfiguredLanguage);
        Assert.Equal("ru", loc.ActiveLanguageCode);
        Assert.Equal("Привет, Trinity!", loc.Format("greeting", "Trinity"));

        loc.SetLanguage("xx");
        Assert.Equal("xx", loc.ConfiguredLanguage);
        Assert.Equal("en", loc.ActiveLanguageCode);

        loc.SetLanguage(null);
        Assert.Equal("auto", loc.ConfiguredLanguage);
        Assert.Equal("en", loc.ActiveLanguageCode);

        Assert.Equal(3, raised);
    }

    [Fact]
    public void UserPacks_ExtendAndOverrideBuiltInsByCode()
    {
        WriteLocale(_userDir, "de.json", "de", "Deutsch", "German", new() { ["common.ok"] = "Okay" });
        WriteLocale(_userDir, "ru-override.json", "ru", "Русский", "Russian", new() { ["common.ok"] = "Хорошо", ["extra"] = "Доп" });

        var loc = new LocalizationService(_builtInDir, _userDir, () => "de-DE");

        Assert.Equal("de", loc.ActiveLanguageCode);
        Assert.Equal("Okay", loc.Get("common.ok"));
        Assert.Equal("English only", loc.Get("onlyEnglish"));

        var de = Assert.Single(loc.AvailableLocales, l => l.Code == "de");
        Assert.False(de.IsBuiltIn);
        Assert.Equal("Deutsch (German)", de.DisplayName);
        Assert.Equal("en", loc.AvailableLocales[0].Code);
        Assert.Equal(3, loc.AvailableLocales.Count);

        loc.SetLanguage("ru");
        Assert.Equal("Хорошо", loc.Get("common.ok"));
        Assert.Equal("Доп", loc.Get("extra"));
        Assert.Equal("Привет, {0}!", loc.Get("greeting"));
        Assert.True(loc.AvailableLocales.Single(l => l.Code == "ru").IsBuiltIn);
    }

    [Fact]
    public void ReloadLocales_PicksUpNewPacksAndRaisesEvent()
    {
        var loc = new LocalizationService(_builtInDir, _userDir, () => "uk-UA");
        Assert.Equal("en", loc.ActiveLanguageCode);

        var raised = 0;
        loc.LanguageChanged += (_, _) => raised++;

        WriteLocale(_userDir, "uk.json", "uk", "Українська", "Ukrainian", new() { ["common.ok"] = "Гаразд" });
        loc.ReloadLocales();

        Assert.Equal(1, raised);
        Assert.Equal("uk", loc.ActiveLanguageCode);
        Assert.Equal("Гаразд", loc.Get("common.ok"));
    }

    [Fact]
    public void MalformedOrCodelessPacks_AreSkippedOrUseFileName()
    {
        File.WriteAllText(Path.Combine(_userDir, "garbage.json"), "{ not json !!!");
        File.WriteAllText(Path.Combine(_userDir, "array.json"), "[1,2,3]");
        File.WriteAllText(
            Path.Combine(_userDir, "es.json"),
            "{ // comment allowed\n \"strings\": { \"common.ok\": \"Vale\", \"num\": 5, }, }",
            new UTF8Encoding(false));

        var loc = new LocalizationService(_builtInDir, _userDir, () => "es-MX");

        Assert.Equal("es", loc.ActiveLanguageCode);
        Assert.Equal("Vale", loc.Get("common.ok"));
        Assert.Equal("num", loc.Get("num"));
        Assert.DoesNotContain(loc.AvailableLocales, l => l.Code is "garbage" or "array");
    }

    [Fact]
    public void MissingDirectories_UseInMemoryEnglishFallback()
    {
        var loc = new LocalizationService(
            Path.Combine(_root, "does-not-exist"),
            Path.Combine(_root, "nor-this"),
            () => "ru-RU");

        Assert.Equal("en", loc.ActiveLanguageCode);
        var en = Assert.Single(loc.AvailableLocales);
        Assert.Equal("en", en.Code);
        Assert.Equal("+ Add", loc.Get("defaults.emptySlot"));
        Assert.Equal("Untitled", loc.Get("defaults.untitled"));
        Assert.Equal("Task Manager", loc.Get("defaults.sysTaskManager"));
        Assert.Equal("Application or folder not found on this PC", loc.Get("studio.import.issueMissingTarget"));
    }

    [Fact]
    public void DefaultConfigFactory_UsesLocalizationWhenProvided()
    {
        WriteLocale(_builtInDir, "ru.json", "ru", "Русский", "Russian", new()
        {
            ["defaults.system"] = "Система",
            ["defaults.emptySlot"] = "+ Добавить",
            ["defaults.browser"] = "Браузер"
        });

        var loc = new LocalizationService(_builtInDir, _userDir, () => "ru");
        var config = DefaultConfigFactory.CreateDefault(loc: loc);

        Assert.Equal("Браузер", config.RootMenu.Slices[0].Label);
        Assert.Equal("Система", config.RootMenu.Slices.Single(s => s.ActionType == ActionType.Submenu).Label);
        Assert.Equal("+ Добавить", config.RootMenu.Slices.Last().Label);
        // Key missing from both ru and the test en.json -> in-memory English fallback.
        Assert.Equal("Terminal", config.RootMenu.Slices.Single(s => s.Id == "slot-terminal").Label);

        var english = DefaultConfigFactory.CreateDefault();
        Assert.Equal("Browser", english.RootMenu.Slices[0].Label);
        Assert.Equal("+ Add", DefaultConfigFactory.CreateEmptySlot().Label);
        Assert.Equal("+ Добавить", DefaultConfigFactory.CreateEmptySlot("x", loc).Label);
    }

    [Fact]
    public void ShippedLocales_LoadAndHaveIdenticalKeySets()
    {
        var localesDir = FindRepoLocalesDirectory();
        if (localesDir is null)
        {
            return; // Not running from the repository layout.
        }

        var en = new LocalizationService(localesDir, Path.Combine(_root, "none"), () => "en");
        var ru = new LocalizationService(localesDir, Path.Combine(_root, "none"), () => "ru");

        Assert.Equal("en", en.ActiveLanguageCode);
        Assert.Equal("ru", ru.ActiveLanguageCode);
        Assert.Contains(en.AvailableLocales, l => l.Code == "ru" && l.IsBuiltIn);

        var enKeys = ReadKeys(Path.Combine(localesDir, "en.json"));
        var ruKeys = ReadKeys(Path.Combine(localesDir, "ru.json"));
        Assert.Empty(enKeys.Except(ruKeys));
        Assert.Empty(ruKeys.Except(enKeys));

        foreach (var key in new[]
                 {
                     "defaults.rootTitle", "defaults.browser", "defaults.explorer", "defaults.terminal", "defaults.system",
                     "defaults.emptySlot", "defaults.untitled", "defaults.sysLock", "defaults.sysSleep",
                     "defaults.sysTaskManager", "defaults.sysRunDialog", "defaults.sysRestartExplorer",
                     ConfigPortabilityService.IssueKeyMissingTarget, ConfigPortabilityService.IssueKeyMissingIcon,
                     ConfigPortabilityService.IssueKeyRemappedPath, ConfigPortabilityService.IssueKeyMissingMonitor,
                     ConfigPortabilityService.IssueKeyHotkeyConflict, ConfigPortabilityService.IssueKeyInvalidTarget
                 })
        {
            Assert.Contains(key, enKeys);
            Assert.NotEqual(key, ru.Get(key));
        }

        Assert.Equal("+ Add", en.Get("defaults.emptySlot"));
        Assert.Equal("Untitled", en.Get("defaults.untitled"));
    }

    private static HashSet<string> ReadKeys(string path)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.GetProperty("strings").EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
    }

    private static string? FindRepoLocalesDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "CyberLaunch.App", "locales");
            if (File.Exists(Path.Combine(candidate, "en.json")))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private static void WriteLocale(string dir, string fileName, string code, string nativeName, string englishName, Dictionary<string, string> strings)
    {
        var payload = new
        {
            meta = new { code, nativeName, englishName },
            strings
        };
        File.WriteAllText(
            Path.Combine(dir, fileName),
            System.Text.Json.JsonSerializer.Serialize(payload),
            new UTF8Encoding(false));
    }
}
