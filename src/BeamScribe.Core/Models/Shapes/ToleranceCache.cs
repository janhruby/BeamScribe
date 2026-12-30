using System.Diagnostics.CodeAnalysis;

namespace BeamScribe.Core.Models;

internal struct ToleranceCache<T> where T : class
{
    private double _primaryTol;
    private T? _primaryEntry;
    private Dictionary<double, T>? _overflow;

    public readonly bool TryGetValue(double tolerance, [NotNullWhen(true)] out T? entry)
    {
        var primary = _primaryEntry;
        if (primary != null && _primaryTol == tolerance)
        {
            entry = primary;
            return true;
        }

        var overflow = _overflow;
        if (overflow != null && overflow.TryGetValue(tolerance, out entry))
        {
            return true;
        }

        entry = null;
        return false;
    }

    public void Set(double tolerance, T entry)
    {
        if (_primaryEntry == null || _primaryTol == tolerance)
        {
            _primaryTol = tolerance;
            _primaryEntry = entry;
            return;
        }

        _overflow ??= new Dictionary<double, T>(2);
        _overflow[tolerance] = entry;
    }

    public void Clear()
    {
        _primaryTol = double.NaN;
        _primaryEntry = null;
        _overflow = null;
    }

    public readonly ToleranceCache<T> Clone() => new()
    {
        _primaryTol = _primaryTol,
        _primaryEntry = _primaryEntry,
        _overflow = _overflow is { Count: > 0 } overflow
            ? new Dictionary<double, T>(overflow)
            : null
    };
}

internal static class ToleranceCacheExtensions
{
    extension<T>(ref ToleranceCache<T> cache) where T : class, new()
    {
        public T GetOrCreate(double tolerance)
        {
            if (cache.TryGetValue(tolerance, out var existing))
            {
                return existing;
            }

            var created = new T();
            cache.Set(tolerance, created);
            return created;
        }
    }
}
