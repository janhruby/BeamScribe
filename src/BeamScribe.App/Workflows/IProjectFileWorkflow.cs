namespace BeamScribe.App.Workflows;

public interface IProjectFileWorkflow
{
    bool IsBusy { get; }

    event Action? StateChanged;
    event Action<string>? LogMessage;

    Task<bool> ConfirmUnsavedChangesAsync(string actionDescription);
    Task<bool> ConfirmCloseAsync();
    Task NewProjectAsync();
    Task OpenProjectAsync();
    Task SaveProjectAsync();
    Task SaveProjectAsAsync();
    Task ImportFileAsync(Guid? selectedLayerId);
}
