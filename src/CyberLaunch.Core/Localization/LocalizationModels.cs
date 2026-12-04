namespace CyberLaunch.Core.Localization;

public sealed record LocaleInfo(
    string Code,
    string NativeName,
    string EnglishName,
    bool IsBuiltIn,
    string? SourcePath = null)
{
    public string DisplayName =>
        string.Equals(NativeName, EnglishName, StringComparison.OrdinalIgnoreCase)
            ? NativeName
            : $"{NativeName} ({EnglishName})";

    public override string ToString() => DisplayName;
}

public interface ILocalizationService
{
    /// <summary>
    /// Configured language preference: "auto" or an explicit locale code like "en", "ru".
    /// </summary>
    string ConfiguredLanguage { get; }

    /// <summary>
    /// Resolved active locale code (always a loaded code such as "en" or "ru").
    /// </summary>
    string ActiveLanguageCode { get; }

    /// <summary>
    /// All discovered built-in and external locales.
    /// </summary>
    IReadOnlyList<LocaleInfo> AvailableLocales { get; }

    /// <summary>
    /// Directory where users can drop additional community *.json locale packs.
    /// </summary>
    string UserLocalesDirectory { get; }

    event EventHandler? LanguageChanged;

    void SetLanguage(string? languageSetting);
    void ReloadLocales();
    string Get(string key);
    string Format(string key, params object[] args);
}
