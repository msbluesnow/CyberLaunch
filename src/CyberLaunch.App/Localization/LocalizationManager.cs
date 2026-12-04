using System.ComponentModel;
using System.IO;
using System.Text.Json;
using CyberLaunch.Core.Localization;

namespace CyberLaunch.App.Localization;

/// <summary>
/// Singleton WPF bridge over <see cref="ILocalizationService"/> supporting live XAML bindings via {loc:Tr key}.
/// </summary>
public sealed class LocalizationManager : INotifyPropertyChanged
{
    public static LocalizationManager Instance { get; } = new();

    private ILocalizationService _service;

    private LocalizationManager()
    {
        _service = new BootstrapLocalizationService();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LanguageChanged;

    public ILocalizationService Service => _service;
    public string ConfiguredLanguage => _service.ConfiguredLanguage;
    public string ActiveLanguageCode => _service.ActiveLanguageCode;
    public IReadOnlyList<LocaleInfo> AvailableLocales => _service.AvailableLocales;
    public string UserLocalesDirectory => _service.UserLocalesDirectory;

    public string this[string key] => Get(key);

    public void Initialize(ILocalizationService service)
    {
        ArgumentNullException.ThrowIfNull(service);

        _service.LanguageChanged -= OnServiceLanguageChanged;
        _service = service;
        _service.LanguageChanged += OnServiceLanguageChanged;
        NotifyLanguageChanged();
    }

    public void SetLanguage(string? languageSetting) => _service.SetLanguage(languageSetting);
    public void ReloadLocales() => _service.ReloadLocales();
    public string Get(string key) => string.IsNullOrEmpty(key) ? string.Empty : _service.Get(key);
    public string Format(string key, params object[] args) => _service.Format(key, args);

    private void OnServiceLanguageChanged(object? sender, EventArgs e) => NotifyLanguageChanged();

    private void NotifyLanguageChanged()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ConfiguredLanguage)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ActiveLanguageCode)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvailableLocales)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class BootstrapLocalizationService : ILocalizationService
    {
        private readonly Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);

        public BootstrapLocalizationService()
        {
            TryLoadFile(Path.Combine(AppContext.BaseDirectory, "locales", "en.json"));
        }

        public string ConfiguredLanguage { get; private set; } = "en";
        public string ActiveLanguageCode => "en";
        public IReadOnlyList<LocaleInfo> AvailableLocales { get; } = [new("en", "English", "English", true)];
        public string UserLocalesDirectory { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CyberLaunch",
            "locales");

        public event EventHandler? LanguageChanged;

        public void SetLanguage(string? languageSetting)
        {
            ConfiguredLanguage = string.IsNullOrWhiteSpace(languageSetting) ? "auto" : languageSetting.Trim();
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }

        public void ReloadLocales()
        {
            TryLoadFile(Path.Combine(AppContext.BaseDirectory, "locales", "en.json"));
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }

        public string Get(string key) => _strings.TryGetValue(key, out var val) ? val : key;

        public string Format(string key, params object[] args)
        {
            var template = Get(key);
            try { return string.Format(template, args); }
            catch { return template; }
        }

        private void TryLoadFile(string path)
        {
            if (!File.Exists(path)) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("strings", out var stringsObj) && stringsObj.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in stringsObj.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.String)
                        {
                            _strings[prop.Name] = prop.Value.GetString() ?? prop.Name;
                        }
                    }
                }
            }
            catch
            {
                // Ignore bootstrap load failures.
            }
        }
    }
}
