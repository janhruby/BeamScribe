using System;
using System.Collections.Generic;
using System.Linq;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Import;

public enum DxfLengthUnit
{
    Millimeters,
    Inches,
    Centimeters,
    Meters
}

public enum ImportIssueSeverity
{
    Error,
    Warning,
    Info
}

public sealed record ImportIssue(
    ImportIssueSeverity Severity,
    string Code,
    string Title,
    string Details,
    string Remediation,
    int Count = 1);

public sealed class ImportSummary
{
    public string FileFormat { get; set; } = string.Empty;
    public string DetectedUnits { get; set; } = string.Empty;
    public int ShapeCount { get; set; }
    public int SubPathCount { get; set; }
    public int ClosedPathCount { get; set; }
    public int OpenPathCount { get; set; }
    public int TotalVertices { get; set; }
    public int AutoJoinedCount { get; set; }
    public double BoundsWidthMm { get; set; }
    public double BoundsHeightMm { get; set; }
}

public sealed class ImportOptions
{
    public bool AutoMapLayers { get; set; } = true;
    public Guid? TargetLayerId { get; set; }
    public bool AutoJoinOpenPaths { get; set; } = true;
    public double JoinToleranceMm { get; set; } = 0.01;
    public double CurveToleranceMm { get; set; } = 0.05;
    public DxfLengthUnit DefaultUnitlessDxfUnit { get; set; } = DxfLengthUnit.Millimeters;
    public Point2D PlaceAtOriginMm { get; set; } = new(10, 10);
    public double? WorkAreaWidthMm { get; set; }
    public double? WorkAreaHeightMm { get; set; }
}

public sealed class ImportResult
{
    public GroupShape RootGroup { get; set; } = new();
    public List<LaserLayer> CreatedLayers { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public List<ImportIssue> Issues { get; set; } = new();
    public ImportSummary Summary { get; set; } = new();

    public bool HasGeometry => RootGroup.Children.Count > 0;
    public bool HasErrors => Issues.Any(i => i.Severity == ImportIssueSeverity.Error);
    public bool HasWarnings => Issues.Any(i => i.Severity == ImportIssueSeverity.Warning);
    public bool HasIssues => Issues.Count > 0;

    public void AddIssue(ImportIssue issue)
    {
        Issues.Add(issue);
        if (issue.Severity != ImportIssueSeverity.Info)
        {
            Warnings.Add($"[{issue.Severity}] {issue.Title}: {issue.Details}");
        }
    }
}
