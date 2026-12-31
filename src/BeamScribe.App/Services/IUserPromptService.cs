using BeamScribe.Core.Import;

namespace BeamScribe.App.Services;

public interface IUserPromptService
{
    void ShowInfo(string message, string title);
    void ShowError(string message, string title);
    bool ConfirmInfo(string message, string title);
    bool ConfirmWarning(string message, string title);
    UnsavedChangesChoice ConfirmUnsavedChanges(string documentName, string actionDescription);
    CustomGCodeImportChoice ConfirmImportedCustomGCode(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode);
    bool ShowPreBurnConfirmation(PreBurnSummary summary);
    bool ShowImportValidationDialog(string fileName, ImportResult result);
}
