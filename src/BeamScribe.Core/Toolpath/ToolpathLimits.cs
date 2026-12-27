using System.Globalization;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

public sealed class ToolpathLimitExceededException : InvalidOperationException
{
    public string LimitName { get; }

    public ToolpathLimitExceededException(string limitName, string message)
        : base(message)
    {
        LimitName = limitName;
    }
}

public sealed class ToolpathLimits
{
    public const int MinPasses = 1;
    public const int DefaultMaxPasses = 100;

    public const double MinSpeedMmPerMin = 1.0;
    public const double DefaultMaxSpeedMmPerMin = 100_000.0;

    public const double DefaultMaxCoordinateMm = 100_000.0;
    public const int DefaultMaxScanlinesPerLayer = 50_000;
    public const int DefaultMaxDashesPerPolyline = 50_000;
    public const int DefaultMaxTotalMovesPerJob = 1_000_000;
    public const int DefaultMaxExactNearestNeighborPolylines = 4_000;

    public const double MinHatchIntervalMm = 0.02;
    public const double DefaultMaxHatchIntervalMm = DefaultMaxCoordinateMm;

    public const double MinDashLengthMm = 0.1;
    public const double DefaultMaxDashLengthMm = DefaultMaxCoordinateMm;

    public const double MinDashGapMm = 0.0;
    public const double DefaultMaxDashGapMm = DefaultMaxCoordinateMm;

    public const double MinOverscanMm = 0.0;
    public const double DefaultMaxOverscanMm = 1_000.0;

    public const double DefaultMaxKerfOffsetMm = 1_000.0;

    public const double MinPowerPercent = 0.0;
    public const double MaxPowerPercent = 100.0;
    public const double DefaultPowerPercent = 80.0;

    public const double MinThicknessMm = 0.0;
    public const double MaxThicknessMm = 1_000.0;
    public const double DefaultThicknessMm = 3.0;

    public const double MinHatchAngleDeg = -360.0;
    public const double MaxHatchAngleDeg = 360.0;

    public const double MinFontSizeMm = 1.0;
    public const double DefaultMaxFontSizeMm = 10_000.0;
    public const int DefaultMaxTextLength = 10_000;
    public const int DefaultMaxFlattenedVertices = 1_000_000;

    // Conservative ceiling so value * Clipper2Helper.Scale (1000.0) never overflows Int64 or Clipper2's internal bounds.
    private const double MaxSafeClipperCoordMm = 1_000_000_000.0;

    public static ToolpathLimits Default { get; } = new();

    public int MaxPasses { get; init; } = DefaultMaxPasses;
    public double MaxSpeedMmPerMin { get; init; } = DefaultMaxSpeedMmPerMin;
    public double MaxCoordinateMm { get; init; } = DefaultMaxCoordinateMm;
    public int MaxScanlinesPerLayer { get; init; } = DefaultMaxScanlinesPerLayer;
    public int MaxDashesPerPolyline { get; init; } = DefaultMaxDashesPerPolyline;
    public int MaxTotalMovesPerJob { get; init; } = DefaultMaxTotalMovesPerJob;
    public int MaxExactNearestNeighborPolylines { get; init; } = DefaultMaxExactNearestNeighborPolylines;
    public double MaxHatchIntervalMm { get; init; } = DefaultMaxHatchIntervalMm;
    public double MaxDashLengthMm { get; init; } = DefaultMaxDashLengthMm;
    public double MaxDashGapMm { get; init; } = DefaultMaxDashGapMm;
    public double MaxOverscanMm { get; init; } = DefaultMaxOverscanMm;
    public double MaxKerfOffsetMm { get; init; } = DefaultMaxKerfOffsetMm;
    public double MaxFontSizeMm { get; init; } = DefaultMaxFontSizeMm;
    public int MaxTextLength { get; init; } = DefaultMaxTextLength;
    public int MaxFlattenedVertices { get; init; } = DefaultMaxFlattenedVertices;

    public void ValidateFinite(double value, string parameterName)
    {
        if (!double.IsFinite(value))
        {
            throw new ToolpathLimitExceededException(
                parameterName,
                $"Toolpath parameter '{parameterName}' must be a finite number (got {value}).");
        }
    }

    public void ValidatePasses(int passes, string? layerName = null)
    {
        if (passes > MaxPasses)
        {
            string scope = string.IsNullOrWhiteSpace(layerName) ? "Layer" : $"Layer '{layerName}'";
            throw new ToolpathLimitExceededException(
                nameof(MaxPasses),
                $"{scope} specifies {passes} passes, which exceeds the maximum allowed limit of {MaxPasses}.");
        }
    }

    public void ValidateCoordinate(double value, string axisName)
    {
        if (!double.IsFinite(value))
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxCoordinateMm),
                $"Geometry contains a non-finite {axisName} coordinate ({value}).");
        }

        double maxAllowed = Math.Min(MaxCoordinateMm, MaxSafeClipperCoordMm);
        if (Math.Abs(value) > maxAllowed)
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxCoordinateMm),
                $"Geometry {axisName} coordinate ({value:0.###} mm) exceeds the maximum allowed bound of +/-{maxAllowed:0.###} mm.");
        }
    }

    public void ValidateScaledClipperCoordinate(double value, string axisName)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > MaxSafeClipperCoordMm)
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxCoordinateMm),
                $"Computed {axisName} coordinate ({value}) is outside the safe integer scaling range.");
        }
    }

    public void ValidatePoint(Point2D point)
    {
        ValidateCoordinate(point.X, "X");
        ValidateCoordinate(point.Y, "Y");
    }

    public void ValidatePolyline(Polyline2D poly)
    {
        ArgumentNullException.ThrowIfNull(poly);
        foreach (var pt in poly.Points)
        {
            ValidatePoint(pt);
        }
    }

    public void ValidatePolylines(IEnumerable<Polyline2D> polylines, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(polylines);
        int count = 0;
        foreach (var poly in polylines)
        {
            if ((count++ & 1023) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            ValidatePolyline(poly);
        }
    }

    public void ValidateLayerForToolpath(LaserLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);

        ValidatePasses(layer.Passes, layer.Name);
        ValidateFinite(layer.SpeedMmPerMin, nameof(layer.SpeedMmPerMin));
        ValidateFinite(layer.PowerPercent, nameof(layer.PowerPercent));
        ValidateFinite(layer.HatchIntervalMm, nameof(layer.HatchIntervalMm));
        ValidateFinite(layer.HatchAngleDeg, nameof(layer.HatchAngleDeg));
        ValidateFinite(layer.OverscanMm, nameof(layer.OverscanMm));
        ValidateFinite(layer.KerfOffsetMm, nameof(layer.KerfOffsetMm));
        ValidateFinite(layer.DashLengthMm, nameof(layer.DashLengthMm));
        ValidateFinite(layer.DashGapMm, nameof(layer.DashGapMm));

        if (layer.SpeedMmPerMin > MaxSpeedMmPerMin)
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxSpeedMmPerMin),
                $"Layer '{layer.Name}' speed ({layer.SpeedMmPerMin:0.###} mm/min) exceeds the maximum allowed limit of {MaxSpeedMmPerMin:0.###} mm/min.");
        }

        if (layer.HatchIntervalMm > MaxHatchIntervalMm)
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxHatchIntervalMm),
                $"Layer '{layer.Name}' hatch interval ({layer.HatchIntervalMm:0.###} mm) exceeds the maximum allowed limit of {MaxHatchIntervalMm:0.###} mm.");
        }

        if (layer.OverscanMm > MaxOverscanMm)
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxOverscanMm),
                $"Layer '{layer.Name}' overscan ({layer.OverscanMm:0.###} mm) exceeds the maximum allowed limit of {MaxOverscanMm:0.###} mm.");
        }

        if (Math.Abs(layer.KerfOffsetMm) > MaxKerfOffsetMm)
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxKerfOffsetMm),
                $"Layer '{layer.Name}' kerf offset ({layer.KerfOffsetMm:0.###} mm) exceeds the maximum allowed bound of +/-{MaxKerfOffsetMm:0.###} mm.");
        }

        if (layer.DashLengthMm > MaxDashLengthMm)
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxDashLengthMm),
                $"Layer '{layer.Name}' dash length ({layer.DashLengthMm:0.###} mm) exceeds the maximum allowed limit of {MaxDashLengthMm:0.###} mm.");
        }

        if (layer.DashGapMm > MaxDashGapMm)
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxDashGapMm),
                $"Layer '{layer.Name}' dash gap ({layer.DashGapMm:0.###} mm) exceeds the maximum allowed limit of {MaxDashGapMm:0.###} mm.");
        }
    }

    public void ValidateScanlineCount(double rawCount, string? layerName = null)
    {
        if (!double.IsFinite(rawCount) || rawCount > MaxScanlinesPerLayer)
        {
            string scope = string.IsNullOrWhiteSpace(layerName) ? "Fill layer" : $"Layer '{layerName}'";
            throw new ToolpathLimitExceededException(
                nameof(MaxScanlinesPerLayer),
                $"{scope} requires {(double.IsFinite(rawCount) ? rawCount.ToString("0", CultureInfo.InvariantCulture) : "an unbounded number of")} hatch scanlines, exceeding the maximum allowed limit of {MaxScanlinesPerLayer}.");
        }
    }

    public void ValidateDashCount(double estimatedDashes)
    {
        if (!double.IsFinite(estimatedDashes) || estimatedDashes > MaxDashesPerPolyline)
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxDashesPerPolyline),
                $"Dashed path requires {(double.IsFinite(estimatedDashes) ? estimatedDashes.ToString("0", CultureInfo.InvariantCulture) : "an unbounded number of")} dashes, exceeding the maximum allowed limit of {MaxDashesPerPolyline} per polyline.");
        }
    }

    public void ValidateMoveCount(long moveCount, int? overrideMaxMoves = null)
    {
        int cap = overrideMaxMoves ?? MaxTotalMovesPerJob;
        if (moveCount > cap)
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxTotalMovesPerJob),
                $"Toolpath exceeds the maximum allowed budget of {MaxTotalMovesPerJob} moves per job.");
        }
    }

    public void ValidateTextShape(TextShape textShape)
    {
        ArgumentNullException.ThrowIfNull(textShape);

        if (!double.IsFinite(textShape.FontSizeMm))
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxFontSizeMm),
                $"Text shape '{textShape.Name}' specifies a non-finite font size ({textShape.FontSizeMm}).");
        }

        if (textShape.FontSizeMm < MinFontSizeMm || textShape.FontSizeMm > MaxFontSizeMm)
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxFontSizeMm),
                $"Text shape '{textShape.Name}' specifies font size {textShape.FontSizeMm:0.###} mm, which is outside the allowed range of {MinFontSizeMm:0.###} to {MaxFontSizeMm:0.###} mm.");
        }

        int textLength = textShape.Text?.Length ?? 0;
        if (textLength > MaxTextLength)
        {
            throw new ToolpathLimitExceededException(
                nameof(MaxTextLength),
                $"Text shape '{textShape.Name}' has {textLength} characters, exceeding the maximum allowed limit of {MaxTextLength}.");
        }
    }

    public static int ClampPasses(int passes) => Math.Clamp(passes, MinPasses, DefaultMaxPasses);

    public static double ClampSpeedMmPerMin(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinSpeedMmPerMin, DefaultMaxSpeedMmPerMin) : 600.0;

    public static double ClampHatchIntervalMm(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinHatchIntervalMm, DefaultMaxHatchIntervalMm) : 0.12;

    public static double ClampDashLengthMm(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinDashLengthMm, DefaultMaxDashLengthMm) : 3.0;

    public static double ClampDashGapMm(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinDashGapMm, DefaultMaxDashGapMm) : 2.0;

    public static double ClampOverscanMm(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinOverscanMm, DefaultMaxOverscanMm) : 2.5;

    public static double ClampKerfOffsetMm(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, -DefaultMaxKerfOffsetMm, DefaultMaxKerfOffsetMm) : 0.0;

    public static double ClampPowerPercent(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinPowerPercent, MaxPowerPercent) : DefaultPowerPercent;

    public static double ClampThicknessMm(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinThicknessMm, MaxThicknessMm) : DefaultThicknessMm;

    public static double ClampHatchAngleDeg(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinHatchAngleDeg, MaxHatchAngleDeg) : 0.0;

    public static double ClampFontSizeMm(double value, double fallback = 20.0) =>
        double.IsFinite(value) ? Math.Clamp(value, MinFontSizeMm, DefaultMaxFontSizeMm) : fallback;

    public static string TruncateText(string text, int maxLength = DefaultMaxTextLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length > maxLength ? text[..maxLength] : text;
    }
}
