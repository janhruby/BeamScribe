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

    [ObservableProperty] private AnchorPoint _transformAnchor = AnchorPoint.BottomLeft;
    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private bool _canEditCornerRadius;
    [ObservableProperty] private bool _lockAspectRatio = true;
    [ObservableProperty] private string _numX = "0.00";
    [ObservableProperty] private string _numY = "0.00";
    [ObservableProperty] private string _numW = "0.00";
    [ObservableProperty] private string _numH = "0.00";
    [ObservableProperty] private string _numRot = "0.0";
    [ObservableProperty] private string _numCornerRadius = "0.00";
    [ObservableProperty] private string _selectionStatusText = "No selection";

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
