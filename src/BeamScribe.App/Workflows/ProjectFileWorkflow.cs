using System.IO;
using BeamScribe.App.Services;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Workflows;

public sealed class ProjectFileWorkflow : IProjectFileWorkflow
{
    private const long MaxProjectBytes = 50L * 1024 * 1024;

    private readonly IWorkspaceSession _session;
    private readonly IFileSystem _fileSystem;
    private readonly IProjectSerializer _serializer;
    private readonly IVectorImporterService _importer;
    private readonly IFileDialogService _fileDialogs;
    private readonly IUserPromptService _prompts;

    public bool IsBusy { get; private set; }

    public event Action? StateChanged;
    public event Action<string>? LogMessage;

    public ProjectFileWorkflow(
        IWorkspaceSession session,
        IFileSystem fileSystem,
        IProjectSerializer serializer,
        IVectorImporterService importer,
        IFileDialogService fileDialogs,
        IUserPromptService prompts)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(serializer);
        ArgumentNullException.ThrowIfNull(importer);
        ArgumentNullException.ThrowIfNull(fileDialogs);
        ArgumentNullException.ThrowIfNull(prompts);

        _session = session;
        _fileSystem = fileSystem;
        _serializer = serializer;
        _importer = importer;
        _fileDialogs = fileDialogs;
        _prompts = prompts;
    }

    public async Task<bool> ConfirmUnsavedChangesAsync(string actionDescription)
    {
        if (!_session.IsDirty) return true;

        string docName = string.IsNullOrEmpty(_session.CurrentProjectPath)
            ? "Untitled"
            : Path.GetFileName(_session.CurrentProjectPath);

        return _prompts.ConfirmUnsavedChanges(docName, actionDescription) switch
        {
            UnsavedChangesChoice.DontSave => true,
            UnsavedChangesChoice.Save => await TrySaveProjectInternalAsync(),
            _ => false
        };
    }

    public async Task<bool> ConfirmCloseAsync()
    {
        if (!_session.IsDirty) return true;
        if (IsBusy) return false;
        SetBusy(true);
        try
        {
            return await ConfirmUnsavedChangesAsync("closing BeamScribe");
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task NewProjectAsync()
    {
        if (IsBusy) return;
        SetBusy(true);
        try
        {
            if (!await ConfirmUnsavedChangesAsync("starting a new project")) return;

            var document = LaserDocument.CreateDefault();
            document.OriginMode = _session.ActiveMachine.DefaultOriginMode;
            _session.UndoRedo.Clear();
            _session.ReplaceDocument(document, projectPath: null, markDirty: false);
            _session.RequestZoomToFit();
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task OpenProjectAsync()
    {
        if (IsBusy) return;
        SetBusy(true);
        try
        {
            if (!await ConfirmUnsavedChangesAsync("opening another project")) return;

            string? path = _fileDialogs.OpenFile("BeamScribe Project (*.bsproj)|*.bsproj");
            if (path is null) return;

            long fileLength = await Task.Run(() => _fileSystem.GetFileLength(path));
            if (fileLength > MaxProjectBytes)
            {
                throw new InvalidDataException($"Project file exceeds maximum supported size of {MaxProjectBytes / (1024 * 1024)} MB.");
            }

            string json = await _fileSystem.ReadAllTextAsync(path);
            LaserDocument loadedDocument = await Task.Run(() => _serializer.Deserialize(json));

            _session.UndoRedo.Clear();
            _session.ReplaceDocument(loadedDocument, path, markDirty: false);
            _session.RequestZoomToFit();
        }
        catch (Exception ex)
        {
            _prompts.ShowError($"Failed to open project:\n{ex.Message}", "Open Project Error");
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task SaveProjectAsync()
    {
        if (IsBusy) return;
        SetBusy(true);
        try
        {
            await TrySaveProjectInternalAsync();
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task SaveProjectAsAsync()
    {
        if (IsBusy) return;
        SetBusy(true);
        try
        {
            await TrySaveProjectAsInternalAsync();
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task ImportFileAsync(Guid? selectedLayerId)
    {
        if (IsBusy) return;
        SetBusy(true);
        try
        {
            string? path = _fileDialogs.OpenFile("Vector Files (*.svg;*.dxf)|*.svg;*.dxf|SVG Files (*.svg)|*.svg|DXF Files (*.dxf)|*.dxf");
            if (path is null) return;

            var options = new ImportOptions
            {
                AutoMapLayers = _session.Settings.AutoMapImportLayers,
                TargetLayerId = selectedLayerId,
                AutoJoinOpenPaths = _session.Settings.AutoJoinDxfOpenPaths,
                CurveToleranceMm = _session.ActiveMachine.CurveToleranceMm,
                PlaceAtOriginMm = new Point2D(10, 10),
                WorkAreaWidthMm = _session.ActiveMachine.WorkAreaWidthMm,
                WorkAreaHeightMm = _session.ActiveMachine.WorkAreaHeightMm
            };

            var stagingDoc = new LaserDocument
            {
                Layers = _session.Document.Layers.Select(l => l.Clone()).ToList()
            };

            string fileName = Path.GetFileName(path);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            ImportResult res = ext switch
            {
                ".dxf" => await Task.Run(() => _importer.ImportDxf(path, stagingDoc, options)),
                ".svg" => await Task.Run(() => _importer.ImportSvg(path, stagingDoc, options)),
                _ => BuildUnsupportedFormatResult(ext)
            };

            if (!res.HasGeometry || res.HasIssues)
            {
                bool proceed = _prompts.ShowImportValidationDialog(fileName, res);
                if (!proceed || !res.HasGeometry)
                {
                    LogMessage?.Invoke(res.HasGeometry
                        ? $"Import canceled for {fileName}."
                        : $"Import blocked for {fileName}: no usable vector geometry.");
                    return;
                }
            }

            _session.UndoRedo.PushCheckpoint("Import Vector", _session.Document);
            foreach (var created in res.CreatedLayers)
            {
                if (_session.Document.GetLayer(created.Id) is null)
                {
                    _session.Document.Layers.Add(created);
                }
            }
            _session.Document.Shapes.Add(res.RootGroup);
            _session.Selection.SelectSingle(res.RootGroup.Id);
            _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);

            if (res.HasIssues)
            {
                int errs = res.Issues.Count(i => i.Severity == ImportIssueSeverity.Error);
                int warns = res.Issues.Count(i => i.Severity == ImportIssueSeverity.Warning);
                LogMessage?.Invoke($"Imported {fileName} with {errs} error(s), {warns} warning(s).");
            }
        }
        catch (Exception ex)
        {
            _prompts.ShowError($"Failed to import file: {ex.Message}", "Import Error");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private Task<bool> TrySaveProjectInternalAsync() =>
        string.IsNullOrEmpty(_session.CurrentProjectPath)
            ? TrySaveProjectAsInternalAsync()
            : TrySaveDocumentSnapshotToPathAsync(_session.CurrentProjectPath);

    private async Task<bool> TrySaveProjectAsInternalAsync()
    {
        string? path = _fileDialogs.SaveFile("BeamScribe Project (*.bsproj)|*.bsproj", ".bsproj", "project.bsproj");
        return path is not null && await TrySaveDocumentSnapshotToPathAsync(path);
    }

    private async Task<bool> TrySaveDocumentSnapshotToPathAsync(string path)
    {
        try
        {
            LaserDocument snapshot = _session.Document.Clone();
            string json = await Task.Run(() => _serializer.Serialize(snapshot));
            await _fileSystem.WriteAllTextAsync(path, json);
            _session.CurrentProjectPath = path;
            _session.ClearDirty();
            _session.NotifyStateChanged();
            return true;
        }
        catch (Exception ex)
        {
            _prompts.ShowError($"Failed to save project:\n{ex.Message}", "Save Project Error");
            return false;
        }
    }

    private void SetBusy(bool value)
    {
        IsBusy = value;
        StateChanged?.Invoke();
    }

    private static ImportResult BuildUnsupportedFormatResult(string ext)
    {
        var result = new ImportResult
        {
            Summary = new ImportSummary
            {
                FileFormat = string.IsNullOrWhiteSpace(ext) ? "UNKNOWN" : ext.TrimStart('.').ToUpperInvariant(),
                DetectedUnits = "Unknown"
            }
        };
        result.AddIssue(new ImportIssue(
            ImportIssueSeverity.Error,
            "UNSUPPORTED_FORMAT",
            $"Unsupported file extension '{ext}'",
            "BeamScribe imports vector SVG (.svg) and DXF (.dxf) files.",
            "Export your design as SVG (96 DPI, Convert text to curves) or ASCII DXF before importing."));
        return result;
    }
}
