using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Toolpath;

internal static class MortonSpatialSorter
{
    public static ulong[] BuildSpatialOrderKeys(Point2D[] points, CancellationToken cancellationToken)
    {
        int count = points.Length;
        double minX = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity;
        double maxY = double.NegativeInfinity;

        for (int i = 0; i < count; i++)
        {
            if ((i & 1023) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var p = points[i];
            if (double.IsFinite(p.X))
            {
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
            }
            if (double.IsFinite(p.Y))
            {
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
            }
        }

        double spanX = maxX - minX;
        double spanY = maxY - minY;
        bool validSpanX = double.IsFinite(spanX) && spanX > 1e-9;
        bool validSpanY = double.IsFinite(spanY) && spanY > 1e-9;

        var keys = new ulong[count];
        for (int i = 0; i < count; i++)
        {
            if ((i & 1023) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var p = points[i];
            uint gx = validSpanX && double.IsFinite(p.X)
                ? (uint)Math.Clamp((p.X - minX) / spanX * 65535.0, 0.0, 65535.0)
                : 0u;
            uint gy = validSpanY && double.IsFinite(p.Y)
                ? (uint)Math.Clamp((p.Y - minY) / spanY * 65535.0, 0.0, 65535.0)
                : 0u;

            uint morton = SpreadBits16(gx) | (SpreadBits16(gy) << 1);
            keys[i] = ((ulong)morton << 32) | (uint)i;
        }

        cancellationToken.ThrowIfCancellationRequested();
        Array.Sort(keys);
        cancellationToken.ThrowIfCancellationRequested();
        return keys;
    }

    private static uint SpreadBits16(uint v)
    {
        v &= 0xFFFFu;
        v = (v | (v << 8)) & 0x00FF00FFu;
        v = (v | (v << 4)) & 0x0F0F0F0Fu;
        v = (v | (v << 2)) & 0x33333333u;
        v = (v | (v << 1)) & 0x55555555u;
        return v;
    }
}
