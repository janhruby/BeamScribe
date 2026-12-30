using System.Collections.ObjectModel;
using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Models;

public sealed class TextShape : ShapeItem
{
    private Dictionary<double, ReadOnlyCollection<Polyline2D>>? _localPolylinesByTolerance;

    internal int LocalOutlineBuildCount { get; private set; }

    public string Text
    {
        get;
        set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            InvalidateLocalOutlines();
        }
    } = "Text";

    public string FontFamily
    {
        get;
        set
        {
            if (string.Equals(field, value, StringComparison.Ordinal)) return;
            field = value;
            InvalidateLocalOutlines();
        }
    } = "Arial";

    public double FontSizeMm
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateLocalOutlines();
        }
    } = 20;

    public bool IsBold
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateLocalOutlines();
        }
    }

    public bool IsItalic
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateLocalOutlines();
        }
    }

    public TextShape() => Name = "Text";

    private void InvalidateLocalOutlines()
    {
        _localPolylinesByTolerance = null;
        InvalidateCache();
    }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
        => [.. GetLocalPolylinesInternal(toleranceMm)];

    protected override IReadOnlyList<Polyline2D> GetLocalPolylinesInternal(double toleranceMm = 0.05)
    {
        if (string.IsNullOrEmpty(Text)) return EmptyPolylines;

        var localCache = _localPolylinesByTolerance;
        if (localCache != null && localCache.TryGetValue(toleranceMm, out var cached))
        {
            return cached;
        }

        LocalOutlineBuildCount++;

        var result = TextOutlineBuilder.BuildOutlines(
            Text,
            FontFamily,
            FontSizeMm,
            IsBold,
            IsItalic,
            toleranceMm,
            EmptyPolylines);
        StoreLocalPolylines(toleranceMm, result);
        return result;
    }

    private void StoreLocalPolylines(double toleranceMm, ReadOnlyCollection<Polyline2D> polylines)
    {
        _localPolylinesByTolerance ??= new Dictionary<double, ReadOnlyCollection<Polyline2D>>(2);
        _localPolylinesByTolerance[toleranceMm] = polylines;
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false)
    {
        var clone = new TextShape
        {
            Text = Text,
            FontFamily = FontFamily,
            FontSizeMm = FontSizeMm,
            IsBold = IsBold,
            IsItalic = IsItalic
        };
        CopyBasePropertiesTo(clone, preserveIds);
        clone.CopyCacheFrom(this);
        if (_localPolylinesByTolerance is { Count: > 0 } localCache)
        {
            clone._localPolylinesByTolerance = new Dictionary<double, ReadOnlyCollection<Polyline2D>>(localCache);
        }
        return clone;
    }
}
