using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.App.Workflows;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Grbl;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;
using BeamScribe.Core.Webhooks;
using Microsoft.Extensions.DependencyInjection;

namespace BeamScribe.App.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddBeamScribeServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Core storage, editing, import, toolpath, GRBL, and webhook services
        services.AddSingleton<IJsonStore, JsonStore>();
        services.AddSingleton(sp => (JsonStore)sp.GetRequiredService<IJsonStore>());
        services.AddSingleton<IDocumentEditor, DocumentEditorService>();
        services.AddSingleton<IDocumentHitTester, DocumentHitTester>();
        services.AddSingleton<ISvgImporter, SvgImporter>();
        services.AddSingleton<IDxfImporter, DxfImporter>();
        services.AddSingleton<IImportValidator, ImportValidatorService>();
        services.AddSingleton<IToolpathGenerator, ToolpathGenerator>();
        services.AddSingleton<IGCodeEmitter, GCodeEmitterService>();
        services.AddSingleton<IGrblController>(_ => new GrblController());
        services.AddSingleton<IJobWebhookClient, HttpJobWebhookClient>();

        // App platform & infrastructure services
        services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
        services.AddSingleton<IFileSystem, PhysicalFileSystem>();
        services.AddSingleton<IProjectSerializer, JsonProjectSerializer>();
        services.AddSingleton<IVectorImporterService, VectorImporterService>();
        services.AddSingleton<IClipboardService, WpfClipboardService>();
        services.AddSingleton<IExternalProcessLauncher, ShellProcessLauncher>();
        services.AddSingleton<IAppUpdateService, VelopackUpdateService>();

        services.AddSingleton<IDialogService, WpfDialogService>();
        services.AddSingleton<IUserPromptService>(sp => sp.GetRequiredService<IDialogService>());
        services.AddSingleton<IFileDialogService>(sp => sp.GetRequiredService<IDialogService>());
        services.AddSingleton<IFeatureDialogService>(sp => sp.GetRequiredService<IDialogService>());

        // Workspace session
        services.AddSingleton<IWorkspaceSession>(sp =>
        {
            var store = sp.GetRequiredService<IJsonStore>();
            var settings = store.LoadSettings();
            var profiles = store.LoadMachineProfiles();
            var activeMachine = profiles.FirstOrDefault(p => p.Id == settings.SelectedMachineProfileId)
                                ?? profiles.First();
            var document = LaserDocument.CreateDefault();
            document.OriginMode = activeMachine.DefaultOriginMode;
            return new WorkspaceSession(document, activeMachine, settings);
        });

        // Workflows
        services.AddSingleton<IProjectFileWorkflow, ProjectFileWorkflow>();
        services.AddSingleton<IShapeEditWorkflow, ShapeEditWorkflow>();
        services.AddSingleton<IToolpathWorkflow, ToolpathWorkflow>();
        services.AddSingleton<IAppUpdateCoordinator, AppUpdateCoordinator>();
        services.AddSingleton<IJobWebhookCoordinator, JobWebhookCoordinator>();
        services.AddSingleton<IJobExecutionService, JobExecutionService>();

        // ViewModels
        services.AddSingleton(sp =>
        {
            var session = sp.GetRequiredService<IWorkspaceSession>();
            return new TransformBarViewModel(
                () => session.Document,
                session.Selection,
                session.UndoRedo,
                sp.GetRequiredService<IDocumentEditor>(),
                () => session.NotifyDocumentMutated(scheduleOverlayRebuild: true));
        });
        services.AddSingleton(sp =>
        {
            var session = sp.GetRequiredService<IWorkspaceSession>();
            return new LayersViewModel(
                () => session.Document,
                session.Selection,
                session.UndoRedo,
                sp.GetRequiredService<IDocumentEditor>(),
                sp.GetRequiredService<IFeatureDialogService>(),
                () => session.NotifyDocumentMutated(scheduleOverlayRebuild: true),
                session.MarkDirty);
        });
        services.AddSingleton<MachineControlViewModel>();
        services.AddSingleton<MainViewModel>();

        // Main window
        services.AddSingleton<MainWindow>();

        return services;
    }
}
