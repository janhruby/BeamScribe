using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Models;

public abstract class SizedShape : ShapeItem
{
    protected SizedShape(double defaultWidth, double defaultHeight)
    {
        LocalWidth = defaultWidth;
        LocalHeight = defaultHeight;
    }

    public double LocalWidth
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateCache();
        }
    }

    public double LocalHeight
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateCache();
        }
    }

    protected virtual void OnLocalSizeChanged() { }

    public override void ScaleAroundAnchor(AnchorPoint anchor, double newWidth, double newHeight)
    {
        if (!Transform.IsAxisAlignedNoRotation())
        {
            base.ScaleAroundAnchor(anchor, newWidth, newHeight);
            return;
        }

        var bounds = GetWorldBounds();
        if (bounds.IsEmpty) return;
        var anchorPt = bounds.GetAnchorPoint(anchor);

        var (curSx, curSy) = Transform.GetScaleFactors();
        double signedSx = curSx < 0 ? -1 : 1;
        double signedSy = curSy < 0 ? -1 : 1;
        double w = Math.Max(0.01, newWidth);
        double h = Math.Max(0.01, newHeight);

        double newLeft = anchorPt.X - GetAnchorRatioX(anchor) * w;
        double newBottom = anchorPt.Y - GetAnchorRatioY(anchor) * h;

        LocalWidth = w;
        LocalHeight = h;
        OnLocalSizeChanged();
        double tx = signedSx < 0 ? newLeft + w : newLeft;
        double ty = signedSy < 0 ? newBottom + h : newBottom;
        Transform = new Matrix2D(signedSx, 0, 0, signedSy, tx, ty);
    }

    public void ResizeAxisAligned(double width, double height, Matrix2D originalTransform, Matrix2D scaleMatrix, double minSize = 0.1)
    {
        LocalWidth = Math.Max(minSize, width);
        LocalHeight = Math.Max(minSize, height);
        OnLocalSizeChanged();
        var pt = scaleMatrix.TransformPoint(new Point2D(originalTransform.Tx, originalTransform.Ty));
        Transform = new Matrix2D(originalTransform.M11, 0, 0, originalTransform.M22, pt.X, pt.Y);
    }

    protected void CopySizedPropertiesTo(SizedShape target, bool preserveIds)
    {
        ArgumentNullException.ThrowIfNull(target);
        CopyBasePropertiesTo(target, preserveIds);
        target.LocalWidth = LocalWidth;
        target.LocalHeight = LocalHeight;
    }
}
