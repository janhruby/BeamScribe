using System;
using System.Globalization;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeamScribe.App.ViewModels;

public partial class TransformBarViewModel : ObservableObject
{
    private readonly Func<LaserDocument> _getDocument;
    private readonly SelectionState _selection;
    private readonly UndoRedoManager _undoRedo;
    private readonly Action _onMutated;
    private bool _suppressSync;

    [ObservableProperty] public partial AnchorPoint TransformAnchor { get; set; }
    [ObservableProperty] public partial bool HasSelection { get; set; }
    [ObservableProperty] public partial bool CanEditCornerRadius { get; set; }
    [ObservableProperty] public partial bool LockAspectRatio { get; set; }
    [ObservableProperty] public partial string NumX { get; set; }
    [ObservableProperty] public partial string NumY { get; set; }
    [ObservableProperty] public partial string NumW { get; set; }
    [ObservableProperty] public partial string NumH { get; set; }
    [ObservableProperty] public partial string NumRot { get; set; }
    [ObservableProperty] public partial string NumCornerRadius { get; set; }
    [ObservableProperty] public partial string SelectionStatusText { get; set; }

    public Array AnchorPoints => Enum.GetValues<AnchorPoint>();

    public TransformBarViewModel(
        Func<LaserDocument> getDocument,
        SelectionState selection,
        UndoRedoManager undoRedo,
        Action onMutated)
    {
        _getDocument = getDocument;
        _selection = selection;
        _undoRedo = undoRedo;
        _onMutated = onMutated;

        TransformAnchor = AnchorPoint.BottomLeft;
        LockAspectRatio = true;
        NumX = "0.00";
        NumY = "0.00";
        NumW = "0.00";
        NumH = "0.00";
        NumRot = "0.0";
        NumCornerRadius = "0.00";
        SelectionStatusText = "No selection";
    }

    partial void OnTransformAnchorChanged(AnchorPoint value) => SyncFromSelection();

    public void SyncFromSelection()
    {
        var doc = _getDocument();
        var selected = _selection.GetSelectedShapes(doc);
        HasSelection = selected.Count > 0;

        if (selected.Count == 0)
        {
            CanEditCornerRadius = false;
            SelectionStatusText = "No selection";
            return;
        }

        var bounds = _selection.GetSelectionBounds(doc);
        var anchorPt = bounds.GetAnchorPoint(TransformAnchor);
        _suppressSync = true;
        NumX = anchorPt.X.ToString("0.00", CultureInfo.InvariantCulture);
        NumY = anchorPt.Y.ToString("0.00", CultureInfo.InvariantCulture);
        NumW = bounds.Width.ToString("0.00", CultureInfo.InvariantCulture);
        NumH = bounds.Height.ToString("0.00", CultureInfo.InvariantCulture);

        if (selected.Count == 1)
        {
            NumRot = selected[0].Transform.GetRotationDegrees().ToString("0.0", CultureInfo.InvariantCulture);
            if (selected[0] is RectangleShape rect)
            {
                CanEditCornerRadius = true;
                NumCornerRadius = rect.CornerRadius.ToString("0.00", CultureInfo.InvariantCulture);
            }
            else
            {
                CanEditCornerRadius = false;
                NumCornerRadius = "0.00";
            }
            SelectionStatusText = string.Format(CultureInfo.InvariantCulture, "{0} ({1:0.0} × {2:0.0} mm)", selected[0].Name, bounds.Width, bounds.Height);
        }
        else
        {
            CanEditCornerRadius = false;
            NumRot = "0.0";
            SelectionStatusText = string.Format(CultureInfo.InvariantCulture, "{0} items ({1:0.0} × {2:0.0} mm)", selected.Count, bounds.Width, bounds.Height);
        }
        _suppressSync = false;
    }

    public void ApplyPositionOrSize(bool widthEdited, bool heightEdited)
    {
        if (_suppressSync) return;
        var doc = _getDocument();
        if (_selection.SelectedIds.Count == 0) return;

        if (!TryParseNumber(NumX, out double targetX) ||
            !TryParseNumber(NumY, out double targetY) ||
            !TryParseNumber(NumW, out double targetW) ||
            !TryParseNumber(NumH, out double targetH))
        {
            SyncFromSelection();
            return;
        }

        targetW = Math.Max(0.1, targetW);
        targetH = Math.Max(0.1, targetH);

        var curBounds = _selection.GetSelectionBounds(doc);
        if (LockAspectRatio && curBounds.Width > 0.01 && curBounds.Height > 0.01)
        {
            double ratio = curBounds.Width / curBounds.Height;
            if (widthEdited) targetH = Math.Max(0.1, targetW / ratio);
            else if (heightEdited) targetW = Math.Max(0.1, targetH * ratio);
        }

        if (DocumentEditor.ApplyNumericTransform(doc, _selection.SelectedIds, TransformAnchor, targetX, targetY, targetW, targetH, _undoRedo))
        {
            _onMutated();
        }
    }

    public void ApplyRotation()
    {
        if (_suppressSync) return;
        if (!TryParseNumber(NumRot, out double targetDeg))
        {
            SyncFromSelection();
            return;
        }

        if (DocumentEditor.ApplyNumericRotation(_getDocument(), _selection.SelectedIds, targetDeg, _undoRedo))
        {
            _onMutated();
        }
    }

    public void ApplyCornerRadius()
    {
        if (_suppressSync) return;
        if (!TryParseNumber(NumCornerRadius, out double radius))
        {
            SyncFromSelection();
            return;
        }

        if (DocumentEditor.ApplyCornerRadius(_getDocument(), _selection.SelectedIds, radius, _undoRedo))
        {
            _onMutated();
        }
    }

    private static bool TryParseNumber(string raw, out double value)
    {
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return true;
        return double.TryParse(raw?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
