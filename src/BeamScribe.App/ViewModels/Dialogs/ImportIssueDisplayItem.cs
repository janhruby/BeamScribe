using System.Windows;
using System.Windows.Media;
using BeamScribe.Core.Import;

namespace BeamScribe.App.ViewModels;

public sealed class ImportIssueDisplayItem
{
    private static readonly SolidColorBrush ErrorAccent = FreezeBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
    private static readonly SolidColorBrush ErrorBadgeBg = FreezeBrush(Color.FromArgb(0x38, 0xC4, 0x2B, 0x1C));
    private static readonly SolidColorBrush WarningAccent = FreezeBrush(Color.FromRgb(0xD9, 0x77, 0x06));
    private static readonly SolidColorBrush WarningBadgeBg = FreezeBrush(Color.FromArgb(0x38, 0xD9, 0x77, 0x06));
    private static readonly SolidColorBrush InfoAccent = FreezeBrush(Color.FromRgb(0x00, 0x78, 0xD4));
    private static readonly SolidColorBrush InfoBadgeBg = FreezeBrush(Color.FromArgb(0x38, 0x00, 0x78, 0xD4));

    public ImportIssueSeverity Severity { get; }
    public string SeverityLabel { get; }
    public string Code { get; }
    public string Title { get; }
    public string Details { get; }
    public string Remediation { get; }
    public int Count { get; }
    public string CountBadge => Count > 1 ? $"x{Count}" : string.Empty;
    public Visibility CountBadgeVisibility => Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    public Brush AccentBrush { get; }
    public Brush BadgeBackgroundBrush { get; }

    public ImportIssueDisplayItem(ImportIssue issue)
    {
        Severity = issue.Severity;
        Code = issue.Code;
        Title = issue.Title;
        Details = issue.Details;
        Remediation = issue.Remediation;
        Count = issue.Count;

        (SeverityLabel, AccentBrush, BadgeBackgroundBrush) = issue.Severity switch
        {
            ImportIssueSeverity.Error => ("ERROR", ErrorAccent, ErrorBadgeBg),
            ImportIssueSeverity.Warning => ("WARNING", WarningAccent, WarningBadgeBg),
            _ => ("INFO", InfoAccent, InfoBadgeBg)
        };
    }

    private static SolidColorBrush FreezeBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }
}
