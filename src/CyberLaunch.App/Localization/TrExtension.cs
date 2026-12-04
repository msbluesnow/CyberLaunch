using System.Windows.Data;
using System.Windows.Markup;

namespace CyberLaunch.App.Localization;

/// <summary>
/// Live XAML localization markup extension: Text="{loc:Tr studio.nav.wheel}".
/// Automatically updates all bound UI elements when <see cref="LocalizationManager.LanguageChanged"/> fires.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key)
    {
        Key = key;
    }

    [ConstructorArgument("key")]
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]")
        {
            Source = LocalizationManager.Instance,
            Mode = BindingMode.OneWay,
            FallbackValue = Key,
            TargetNullValue = Key
        };

        return binding.ProvideValue(serviceProvider);
    }
}
