using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using CyberLaunch.App.Localization;
using CyberLaunch.Core.Config;

namespace CyberLaunch.App.Settings.Views;

/// <summary>
/// Post-import summary: ready slots, remapped paths, restored icons, and items needing attention
/// (missing apps / icons / monitors, hotkey conflicts).
/// </summary>
public partial class ImportReportDialog : Window
{
    private static readonly Brush SuccessBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99)));
    private static readonly Brush WarningBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)));
    private static readonly Brush ErrorBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF4, 0x3F, 0x5E)));
    private static readonly Brush InfoBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x67, 0xF2, 0xFF)));

    private readonly SettingsViewModel? _viewModel;

    public ImportReportDialog(ConfigImportReport report, SettingsViewModel? viewModel = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        _viewModel = viewModel;
        StudioResources.MergeInto(this);
        InitializeComponent();
        Populate(report);
    }

    public sealed record SummaryLine(string Glyph, string Text, Brush AccentBrush);

    public sealed record IssueLine(string Title, string Context, Brush AccentBrush);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _viewModel?.ApplyWindowTransitions(new WindowInteropHelper(this).Handle);
    }

    private void Populate(ConfigImportReport report)
    {
        var loc = LocalizationManager.Instance;
        var allSlotsReady = report.ValidSlots >= report.TotalSlots;

        SummaryList.ItemsSource = new[]
        {
            new SummaryLine(allSlotsReady ? "✓" : "⚠", loc.Format("studio.import.summarySlots", report.ValidSlots, report.TotalSlots), allSlotsReady ? SuccessBrush : WarningBrush),
            new SummaryLine("↻", loc.Format("studio.import.summaryRemapped", report.RemappedPathsCount), InfoBrush),
            new SummaryLine("◆", loc.Format("studio.import.summaryIcons", report.EmbeddedIconsRestored), InfoBrush)
        };

        var attention = report.Issues
            .Where(i => i.Severity is ImportIssueSeverity.Warning or ImportIssueSeverity.Error)
            .OrderByDescending(i => i.Severity)
            .ToList();
        var informational = report.Issues
            .Where(i => i.Severity == ImportIssueSeverity.Info)
            .ToList();

        IssuesHeader.Text = loc.Format("studio.import.issuesHeader", attention.Count);
        NoIssuesPanel.Visibility = attention.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var lines = attention.Concat(informational).Select(issue => new IssueLine(
            loc.Get(issue.MessageKey),
            BuildContext(issue),
            issue.Severity switch
            {
                ImportIssueSeverity.Error => ErrorBrush,
                ImportIssueSeverity.Warning => WarningBrush,
                _ => InfoBrush
            })).ToList();

        IssuesList.ItemsSource = lines;
        IssuesScroll.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string BuildContext(ImportIssue issue)
    {
        var parts = new List<string>(3);

        var location = string.Join(" › ", new[] { issue.MenuPath, issue.SlotLabel }.Where(p => !string.IsNullOrWhiteSpace(p)));
        if (!string.IsNullOrWhiteSpace(location))
        {
            parts.Add(location);
        }

        if (!string.IsNullOrWhiteSpace(issue.Target))
        {
            parts.Add(issue.Target!);
        }

        if (!string.IsNullOrWhiteSpace(issue.Detail) &&
            !string.Equals(issue.Detail, issue.Target, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(issue.Detail!);
        }

        return string.Join("  ·  ", parts);
    }

    private void OnOkClick(object sender, RoutedEventArgs e) => Close();

    private static Brush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
