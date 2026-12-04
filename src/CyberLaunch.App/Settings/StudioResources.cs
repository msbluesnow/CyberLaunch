using System.Windows;

namespace CyberLaunch.App.Settings;

/// <summary>
/// Single shared instance of the Studio style dictionary. Views merge it in their constructors
/// (before InitializeComponent) so the 1 000-line dictionary is parsed once per process instead of once per view.
/// </summary>
internal static class StudioResources
{
    private static ResourceDictionary? _shared;

    public static ResourceDictionary Shared => _shared ??= new ResourceDictionary
    {
        Source = new Uri("/CyberLaunch.App;component/Settings/Styles/CyberStudioStyles.xaml", UriKind.Relative)
    };

    public static void MergeInto(FrameworkElement element)
    {
        if (!element.Resources.MergedDictionaries.Contains(Shared))
        {
            element.Resources.MergedDictionaries.Add(Shared);
        }
    }
}
