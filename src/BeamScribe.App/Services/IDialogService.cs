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

public interface IDialogService
{
    void ShowInfo(string message, string title);
    void ShowError(string message, string title);
    bool ConfirmInfo(string message, string title);
    bool ConfirmWarning(string message, string title);
    UnsavedChangesChoice ConfirmUnsavedChanges(string documentName, string actionDescription);
    CustomGCodeImportChoice ConfirmImportedCustomGCode(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode);
    bool ShowPreBurnConfirmation(PreBurnSummary summary);
    string? OpenFile(string filter);
    string? SaveFile(string filter, string defaultExt, string fileName);
    TextDialogResult? ShowTextDialog();
    GridArrayDialogResult? ShowGridArrayDialog();
    OffsetDialogResult? ShowOffsetDialog();
    void ShowPresetsDialog(JsonStore store, LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null);
    MachineProfile? ShowMachineSettingsDialog(JsonStore store, Guid? activeProfileId);
    void ShowGCodePreview(ToolpathJob job, MachineProfile machine, IEnumerable<LaserLayer> layers, IReadOnlyList<string> gcode);
    bool ShowImportValidationDialog(string fileName, ImportResult result);
    void ShowAboutDialog(AboutDialogInfo info, Action? onCheckForUpdates = null);
}
