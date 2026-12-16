using System;
using System.Collections.Generic;

namespace BeamScribe.Core.Models;

public sealed class AppSettings
{
    public string? LastComPort { get; set; }
    public Guid? SelectedMachineProfileId { get; set; }
    public double GridSpacingMm { get; set; } = 10.0;
    public bool SnapToGrid { get; set; } = true;
    public bool ShowGrid { get; set; } = true;
    public bool ShowToolpathOverlay { get; set; }
    public bool AutoMapImportLayers { get; set; } = true;
    public bool AutoJoinDxfOpenPaths { get; set; } = true;
    public double JogStepMm { get; set; } = 10.0;
    public double JogSpeedMmPerMin { get; set; } = 2000.0;
    public bool CheckForUpdatesOnStartup { get; set; } = true;
    public List<string> RecentFiles { get; set; } = new();
}
