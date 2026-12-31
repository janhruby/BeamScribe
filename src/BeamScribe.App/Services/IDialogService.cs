using BeamScribe.Core.Geometry;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.Services;

public sealed record TextDialogResult(string Text, string FontFamily, double FontSizeMm, bool IsBold, bool IsItalic);

public sealed record GridArrayDialogResult(int Rows, int Columns, double XGapMm, double YGapMm);

public sealed record OffsetDialogResult(double OffsetMm, OffsetCornerStyle CornerStyle = OffsetCornerStyle.Round);

public sealed record AboutDialogInfo(
    string Version,
    string RepositoryUrl,
    bool IsVelopackInstalled);

public enum UnsavedChangesChoice
{
    Save,
    DontSave,
    Cancel
}

public enum CustomGCodeImportChoice
{
    AcceptCustomGCode,
    ResetToDefaults,
    Cancel
}

public sealed record ImportedProfileCustomGCode(
    string ProfileName,
    string JobStartGCode,
    string JobEndGCode);

public sealed record PreBurnSummary(
    string MachineProfileName,
    string PortName,
    OriginMode OriginMode,
    AnchorPoint JobAnchor,
    Rect2D JobBoundsMm,
    double PeakPowerPercent,
    int PeakPowerS,
    int MaxSValue,
    int MoveCount,
    TimeSpan EstimatedDuration,
    bool WillHomeBeforeStart,
    IReadOnlyList<string> Warnings,
    string? CustomJobStartGCode = null,
    string? CustomJobEndGCode = null);

public interface IDialogService : IUserPromptService, IFileDialogService, IFeatureDialogService
{
}
