namespace BeamScribe.Core.Geometry;

/// <summary>
/// 2x3 affine transformation matrix in Y-up millimeter world space:
/// x' = M11 * x + M12 * y + Tx
/// y' = M21 * x + M22 * y + Ty
/// </summary>
public readonly record struct Matrix2D(double M11, double M12, double M21, double M22, double Tx, double Ty)
{
    public static Matrix2D Identity => new(1, 0, 0, 1, 0, 0);

    public static Matrix2D CreateTranslation(double dx, double dy) => new(1, 0, 0, 1, dx, dy);

    public static Matrix2D CreateScale(double sx, double sy) => new(sx, 0, 0, sy, 0, 0);

    public static Matrix2D CreateScale(double sx, double sy, double cx, double cy) =>
        new(sx, 0, 0, sy, cx - sx * cx, cy - sy * cy);

    public static Matrix2D CreateRotationDegrees(double angleDeg)
    {
        double rad = angleDeg * Math.PI / 180.0;
        double c = Math.Cos(rad);
        double s = Math.Sin(rad);
        return new Matrix2D(c, -s, s, c, 0, 0);
    }

    public static Matrix2D CreateRotationDegrees(double angleDeg, double cx, double cy)
    {
        double rad = angleDeg * Math.PI / 180.0;
        double c = Math.Cos(rad);
        double s = Math.Sin(rad);
        double tx = cx - c * cx + s * cy;
        double ty = cy - s * cx - c * cy;
        return new Matrix2D(c, -s, s, c, tx, ty);
    }

    public static Matrix2D CreateSkewXDegrees(double angleDeg)
    {
        double t = Math.Tan(angleDeg * Math.PI / 180.0);
        return new Matrix2D(1, t, 0, 1, 0, 0);
    }

    public static Matrix2D CreateSkewYDegrees(double angleDeg)
    {
        double t = Math.Tan(angleDeg * Math.PI / 180.0);
        return new Matrix2D(1, 0, t, 1, 0, 0);
    }

    /// <summary>
    /// Matrix multiplication where 'left' is applied AFTER 'right': (left * right)(p) = left(right(p)).
    /// </summary>
    public static Matrix2D Multiply(Matrix2D left, Matrix2D right) => new(
        left.M11 * right.M11 + left.M12 * right.M21,
        left.M11 * right.M12 + left.M12 * right.M22,
        left.M21 * right.M11 + left.M22 * right.M21,
        left.M21 * right.M12 + left.M22 * right.M22,
        left.M11 * right.Tx + left.M12 * right.Ty + left.Tx,
        left.M21 * right.Tx + left.M22 * right.Ty + left.Ty);

    public Point2D TransformPoint(Point2D p) =>
        new(M11 * p.X + M12 * p.Y + Tx, M21 * p.X + M22 * p.Y + Ty);

    public Rect2D TransformBounds(Rect2D rect)
    {
        if (rect.IsEmpty) return Rect2D.Empty;
        if (this == Identity) return rect;

        var p0 = TransformPoint(new Point2D(rect.MinX, rect.MinY));
        var p1 = TransformPoint(new Point2D(rect.MaxX, rect.MinY));
        var p2 = TransformPoint(new Point2D(rect.MaxX, rect.MaxY));
        var p3 = TransformPoint(new Point2D(rect.MinX, rect.MaxY));

        double minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
        double minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
        double maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
        double maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
        return Rect2D.FromMinMax(minX, minY, maxX, maxY);
    }

    public bool TryInvert(out Matrix2D inverse)
    {
        double det = M11 * M22 - M12 * M21;
        if (Math.Abs(det) < 1e-12)
        {
            inverse = Identity;
            return false;
        }

        double invDet = 1.0 / det;
        double n11 = M22 * invDet;
        double n12 = -M12 * invDet;
        double n21 = -M21 * invDet;
        double n22 = M11 * invDet;
        double ntx = -(n11 * Tx + n12 * Ty);
        double nty = -(n21 * Tx + n22 * Ty);
        inverse = new Matrix2D(n11, n12, n21, n22, ntx, nty);
        return true;
    }

    public double GetRotationDegrees() => Math.Atan2(M21, M11) * 180.0 / Math.PI;

    public (double ScaleX, double ScaleY) GetScaleFactors()
    {
        double sx = Math.Sqrt(M11 * M11 + M21 * M21);
        double sy = Math.Sqrt(M12 * M12 + M22 * M22);
        double det = M11 * M22 - M12 * M21;
        if (det < 0) sy = -sy;
        return (sx, sy);
    }

    public bool IsAxisAlignedNoRotation(double eps = 1e-6) =>
        Math.Abs(M12) < eps && Math.Abs(M21) < eps;
}
