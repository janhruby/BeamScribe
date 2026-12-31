using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BeamScribe.App.Services;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.ViewModels;

public partial class GCodePreviewViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private readonly IFileSystem _fileSystem;
    private readonly Func<string, IEnumerable<string>, Task>? _writeAllLinesAsync;

    public ToolpathJob Job { get; }
    public MachineProfile Machine { get; }
    public Dictionary<Guid, string> LayerColors { get; }
    public IReadOnlyList<string> GCodeLines { get; }

    [ObservableProperty] public partial int ScrubMoveIndex { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayButtonText))]
    public partial bool IsPlaying { get; set; }
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportGCodeCommand))]
    public partial bool IsExporting { get; set; }

    public int MaxMoveIndex => Math.Max(0, Job.Moves.Count);
    public string PlayButtonText => IsPlaying ? "Pause" : "Play";
    public string CutDistanceText => $"{Job.TotalCutDistanceMm:0.0} mm";
    public string TravelDistanceText => $"{Job.TotalTravelDistanceMm:0.0} mm";
    public string EstimatedTimeText => DurationFormatter.Format(Job.EstimatedDuration);
    public string BoundsText => Job.Bounds.IsEmpty
        ? "Empty"
        : $"X: {Job.Bounds.MinX:0.0}..{Job.Bounds.MaxX:0.0} mm   Y: {Job.Bounds.MinY:0.0}..{Job.Bounds.MaxY:0.0} mm ({Job.Bounds.Width:0.0} × {Job.Bounds.Height:0.0} mm)";
    public string LineCountText => $"{GCodeLines.Count} lines ({Job.Moves.Count} segments)";
    public string WarningsText => Job.Warnings.Count > 0 ? string.Join(Environment.NewLine, Job.Warnings) : "None";

    public GCodePreviewViewModel(
        ToolpathJob job,
        MachineProfile machine,
        IEnumerable<LaserLayer> layers,
        IReadOnlyList<string> gcodeLines,
        IDialogService dialogs,
        IFileSystem? fileSystem = null)
        : this(job, machine, layers, gcodeLines, dialogs, fileSystem, writeAllLinesAsync: null)
    {
    }

    internal GCodePreviewViewModel(
        ToolpathJob job,
        MachineProfile machine,
        IEnumerable<LaserLayer> layers,
        IReadOnlyList<string> gcodeLines,
        IDialogService dialogs,
        Func<string, IEnumerable<string>, Task>? writeAllLinesAsync)
        : this(job, machine, layers, gcodeLines, dialogs, fileSystem: null, writeAllLinesAsync)
    {
    }

    private GCodePreviewViewModel(
        ToolpathJob job,
        MachineProfile machine,
        IEnumerable<LaserLayer> layers,
        IReadOnlyList<string> gcodeLines,
        IDialogService dialogs,
        IFileSystem? fileSystem,
        Func<string, IEnumerable<string>, Task>? writeAllLinesAsync)
    {
        _dialogs = dialogs;
        _fileSystem = fileSystem ?? new PhysicalFileSystem();
        _writeAllLinesAsync = writeAllLinesAsync;
        Job = job;
        Machine = machine;
        LayerColors = layers.ToDictionary(l => l.Id, l => l.ColorHex);
        GCodeLines = gcodeLines;
        ScrubMoveIndex = job.Moves.Count;
    }

    [RelayCommand]
    private void TogglePlay()
    {
        if (IsPlaying)
        {
            IsPlaying = false;
            return;
        }

        if (ScrubMoveIndex >= MaxMoveIndex)
        {
            ScrubMoveIndex = 0;
        }

        IsPlaying = true;
    }

    public bool AdvancePlaybackTick()
    {
        if (!IsPlaying) return false;

        int step = Math.Max(1, MaxMoveIndex / 160);
        if (ScrubMoveIndex + step >= MaxMoveIndex)
        {
            ScrubMoveIndex = MaxMoveIndex;
            IsPlaying = false;
            return false;
        }

        ScrubMoveIndex += step;
        return true;
    }

    private bool CanExportGCode() => !IsExporting;

    [RelayCommand(CanExecute = nameof(CanExportGCode))]
    private async Task ExportGCodeAsync()
    {
        if (IsExporting) return;
        IsExporting = true;
        try
        {
            string? path = _dialogs.SaveFile(
                "G-Code Files (*.gcode;*.nc)|*.gcode;*.nc|All Files (*.*)|*.*",
                ".gcode",
                "laser_job.gcode");
            if (string.IsNullOrEmpty(path)) return;
            if (_writeAllLinesAsync is not null)
            {
                await _writeAllLinesAsync(path, GCodeLines);
            }
            else
            {
                await _fileSystem.WriteAllLinesAsync(path, GCodeLines);
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"Failed to export G-code:\n{ex.Message}", "Export G-Code Error");
        }
        finally
        {
            IsExporting = false;
        }
    }
}
