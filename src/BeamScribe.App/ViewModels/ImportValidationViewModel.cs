using System.Globalization;
using System.Text;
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

public sealed class ImportValidationViewModel
{
    public string FileName { get; }
    public string FileFormat { get; }
    public string StatusTitle { get; }
    public string SummaryLine { get; }
    public int ErrorCount { get; }
    public int WarningCount { get; }
    public int InfoCount { get; }
    public string ErrorCountLabel => $"{ErrorCount} Error{(ErrorCount == 1 ? "" : "s")}";
    public string WarningCountLabel => $"{WarningCount} Warning{(WarningCount == 1 ? "" : "s")}";
    public string InfoCountLabel => $"{InfoCount} Info";

    public Visibility ErrorBadgeVisibility => ErrorCount > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility WarningBadgeVisibility => WarningCount > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility InfoBadgeVisibility => InfoCount > 0 ? Visibility.Visible : Visibility.Collapsed;

    public bool CanImport { get; }
    public Visibility ImportActionsVisibility => CanImport ? Visibility.Visible : Visibility.Collapsed;
    public Visibility CloseOnlyVisibility => CanImport ? Visibility.Collapsed : Visibility.Visible;
    public bool IsGuideExpanded { get; set; }

    public Brush StatusAccentBrush { get; }
    public IReadOnlyList<ImportIssueDisplayItem> Issues { get; }

    public ImportValidationViewModel(string fileName, ImportResult result)
    {
        FileName = fileName;
        var summary = result.Summary;
        FileFormat = string.IsNullOrWhiteSpace(summary.FileFormat) ? "FILE" : summary.FileFormat;

        Issues = result.Issues
            .OrderBy(i => i.Severity)
            .Select(i => new ImportIssueDisplayItem(i))
            .ToList();

        ErrorCount = result.Issues.Count(i => i.Severity == ImportIssueSeverity.Error);
        WarningCount = result.Issues.Count(i => i.Severity == ImportIssueSeverity.Warning);
        InfoCount = result.Issues.Count(i => i.Severity == ImportIssueSeverity.Info);

        CanImport = result.HasGeometry;
        IsGuideExpanded = !CanImport || ErrorCount > 0;

        if (!CanImport)
        {
            StatusTitle = "Import blocked: no usable vector geometry";
            StatusAccentBrush = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
        }
        else if (ErrorCount > 0)
        {
            StatusTitle = "Imported with errors (some paths may be missing)";
            StatusAccentBrush = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
        }
        else if (WarningCount > 0)
        {
            StatusTitle = "Import warnings detected";
            StatusAccentBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x06));
        }
        else
        {
            StatusTitle = "Import validation notes";
            StatusAccentBrush = new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4));
        }
        StatusAccentBrush.Freeze();

        string units = string.IsNullOrWhiteSpace(summary.DetectedUnits) ? "Unknown" : summary.DetectedUnits;
        SummaryLine = CanImport
            ? string.Format(
                CultureInfo.InvariantCulture,
                "Units: {0}  |  Size: {1:0.#} x {2:0.#} mm  |  Shapes: {3} ({4} closed, {5} open, {6:N0} vertices)",
                units,
                summary.BoundsWidthMm,
                summary.BoundsHeightMm,
                summary.ShapeCount,
                summary.ClosedPathCount,
                summary.OpenPathCount,
                summary.TotalVertices)
            : $"Units: {units}  |  0 usable vector paths extracted";
    }

    public string BuildPlainTextReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"BeamScribe Import Validation Report - {FileName} ({FileFormat})");
        sb.AppendLine(StatusTitle);
        sb.AppendLine(SummaryLine);
        sb.AppendLine();

        foreach (var issue in Issues)
        {
            string countSuffix = issue.Count > 1 ? $" (x{issue.Count})" : string.Empty;
            sb.AppendLine(CultureInfo.InvariantCulture, $"[{issue.SeverityLabel}] {issue.Title}{countSuffix} [{issue.Code}]");
            sb.AppendLine(CultureInfo.InvariantCulture, $"  Detail: {issue.Details}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"  How to fix: {issue.Remediation}");
            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }
}
