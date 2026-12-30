using System.Globalization;
using BeamScribe.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeamScribe.App.ViewModels;

public partial class PreBurnConfirmationViewModel : ObservableObject
{
    public PreBurnSummary Summary { get; }

    public string MachineProfileText => Summary.MachineProfileName;
    public string PortText => Summary.PortName;
    public string OriginModeText => Summary.OriginMode.ToString();
    public string JobAnchorText => Summary.JobAnchor.ToString();
    public string BoundsText => string.Format(
        CultureInfo.InvariantCulture,
        "{0:0.0} × {1:0.0} mm (X: {2:0.0} to {3:0.0}, Y: {4:0.0} to {5:0.0})",
        Summary.JobBoundsMm.Width,
        Summary.JobBoundsMm.Height,
        Summary.JobBoundsMm.X,
        Summary.JobBoundsMm.X + Summary.JobBoundsMm.Width,
        Summary.JobBoundsMm.Y,
        Summary.JobBoundsMm.Y + Summary.JobBoundsMm.Height);

    public string PeakPowerText => string.Format(
        CultureInfo.InvariantCulture,
        "{0:0.#}% (S{1} / S{2})",
        Summary.PeakPowerPercent,
        Summary.PeakPowerS,
        Summary.MaxSValue);

    public string JobStatsText => string.Format(
        CultureInfo.InvariantCulture,
        "{0:N0} moves, est. {1}",
        Summary.MoveCount,
        FormatDuration(Summary.EstimatedDuration));

    public string HomingText => Summary.WillHomeBeforeStart
        ? "Yes — machine will run $H before burning"
        : "No";

    public bool HasWarnings => Summary.Warnings.Count > 0;
    public bool HasNoWarnings => Summary.Warnings.Count == 0;
    public string WarningsHeading => HasWarnings
        ? $"Toolpath Warnings ({Summary.Warnings.Count})"
        : "Toolpath Warnings";

    public IReadOnlyList<string> Warnings => Summary.Warnings;

    public bool HasCustomJobStartGCode => !string.IsNullOrWhiteSpace(Summary.CustomJobStartGCode);
    public bool HasCustomJobEndGCode => !string.IsNullOrWhiteSpace(Summary.CustomJobEndGCode);
    public bool HasCustomGCode => HasCustomJobStartGCode || HasCustomJobEndGCode;
    public string CustomJobStartGCodeText => Summary.CustomJobStartGCode ?? string.Empty;
    public string CustomJobEndGCodeText => Summary.CustomJobEndGCode ?? string.Empty;

    public PreBurnConfirmationViewModel(PreBurnSummary summary)
    {
        Summary = summary ?? throw new ArgumentNullException(nameof(summary));
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalHours >= 1)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}h {1}m {2}s", (int)duration.TotalHours, duration.Minutes, duration.Seconds);
        }

        if (duration.TotalMinutes >= 1)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}m {1}s", duration.Minutes, duration.Seconds);
        }

        return string.Format(CultureInfo.InvariantCulture, "{0}s", Math.Max(1, (int)Math.Round(duration.TotalSeconds)));
    }
}
