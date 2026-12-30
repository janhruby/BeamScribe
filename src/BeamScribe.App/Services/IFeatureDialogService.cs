using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.Services;

public interface IFeatureDialogService
{
    TextDialogResult? ShowTextDialog();
    GridArrayDialogResult? ShowGridArrayDialog();
    OffsetDialogResult? ShowOffsetDialog();
    void ShowPresetsDialog(JsonStore store, LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null);
    MachineProfile? ShowMachineSettingsDialog(JsonStore store, Guid? activeProfileId);
    void ShowGCodePreview(ToolpathJob job, MachineProfile machine, IEnumerable<LaserLayer> layers, IReadOnlyList<string> gcode);
    void ShowAboutDialog(AboutDialogInfo info, Action? onCheckForUpdates = null);
}
