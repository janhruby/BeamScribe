using System.ComponentModel.DataAnnotations;
using System.Globalization;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeamScribe.App.ViewModels;

public partial class TransformBarViewModel : ValidatedViewModelBase
{
    private static readonly string[] FieldOrder =
    [
        nameof(NumX),
        nameof(NumY),
        nameof(NumW),
        nameof(NumH),
        nameof(NumRot),
        nameof(NumCornerRadius)
    ];

    private readonly Func<LaserDocument> _getDocument;
    private readonly SelectionState _selection;
    private readonly UndoRedoManager _undoRedo;
    private readonly IDocumentEditor _editor;
    private readonly Action _onMutated;
    private bool _suppressSync;

    [ObservableProperty] public partial AnchorPoint TransformAnchor { get; set; }
    [ObservableProperty] public partial bool HasSelection { get; set; }
    [ObservableProperty] public partial bool CanEditCornerRadius { get; set; }
    [ObservableProperty] public partial bool LockAspectRatio { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(TransformBarValidationRules), nameof(TransformBarValidationRules.ValidateX))]
    public partial string NumX { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(TransformBarValidationRules), nameof(TransformBarValidationRules.ValidateY))]
    public partial string NumY { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(TransformBarValidationRules), nameof(TransformBarValidationRules.ValidateW))]
    public partial string NumW { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(TransformBarValidationRules), nameof(TransformBarValidationRules.ValidateH))]
    public partial string NumH { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(TransformBarValidationRules), nameof(TransformBarValidationRules.ValidateRot))]
    public partial string NumRot { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(TransformBarValidationRules), nameof(TransformBarValidationRules.ValidateCornerRadius))]
    public partial string NumCornerRadius { get; set; }

    [ObservableProperty] public partial string SelectionStatusText { get; set; }

    protected override IReadOnlyList<string> ValidationFieldOrder => FieldOrder;
    protected override bool SuppressRevalidation => _suppressSync;

    public event EventHandler<string>? ValidationAnnouncementRequested;

    public Array AnchorPoints => Enum.GetValues<AnchorPoint>();

    public TransformBarViewModel(
        Func<LaserDocument> getDocument,
        SelectionState selection,
        UndoRedoManager undoRedo,
        IDocumentEditor editor,
        Action onMutated)
    {
        ArgumentNullException.ThrowIfNull(editor);

        _getDocument = getDocument;
        _selection = selection;
        _undoRedo = undoRedo;
        _editor = editor;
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
    partial void OnNumXChanged(string value) => RevalidateIfInvalid(value, nameof(NumX));
    partial void OnNumYChanged(string value) => RevalidateIfInvalid(value, nameof(NumY));
    partial void OnNumWChanged(string value) => RevalidateIfInvalid(value, nameof(NumW));
    partial void OnNumHChanged(string value) => RevalidateIfInvalid(value, nameof(NumH));
    partial void OnNumRotChanged(string value) => RevalidateIfInvalid(value, nameof(NumRot));
    partial void OnNumCornerRadiusChanged(string value) => RevalidateIfInvalid(value, nameof(NumCornerRadius));

    public void SyncFromSelection()
    {
        var doc = _getDocument();
        var selected = _selection.GetSelectedShapes(doc);
        if (selected.Count == 0)
        {
            ApplyTransformSnapshot(
                new InteractiveTransformPreview(Rect2D.Empty, 0, null, null, null),
                treatEmptyBoundsAsEmptySelection: false);
            return;
        }

        var bounds = _selection.GetSelectionBounds(doc);
        var snapshot = selected.Count == 1
            ? new InteractiveTransformPreview(
                bounds,
                1,
                selected[0].Name,
                selected[0].Transform.GetRotationDegrees(),
                selected[0] is RectangleShape rect ? rect.CornerRadius : null)
            : new InteractiveTransformPreview(bounds, selected.Count, null, null, null);

        ApplyTransformSnapshot(snapshot, treatEmptyBoundsAsEmptySelection: false);
    }

    public void SyncFromInteractivePreview(InteractiveTransformPreview preview) =>
        ApplyTransformSnapshot(preview, treatEmptyBoundsAsEmptySelection: true);

    private void ApplyTransformSnapshot(InteractiveTransformPreview snapshot, bool treatEmptyBoundsAsEmptySelection)
    {
        HasSelection = snapshot.SelectedCount > 0;
        if (HasErrors) ClearErrors();

        if (snapshot.SelectedCount == 0 || (treatEmptyBoundsAsEmptySelection && snapshot.Bounds.IsEmpty))
        {
            CanEditCornerRadius = false;
            SelectionStatusText = "No selection";
            return;
        }

        var bounds = snapshot.Bounds;
        var anchorPt = bounds.GetAnchorPoint(TransformAnchor);
        _suppressSync = true;
        try
        {
            NumX = anchorPt.X.ToString("0.00", CultureInfo.InvariantCulture);
            NumY = anchorPt.Y.ToString("0.00", CultureInfo.InvariantCulture);
            NumW = bounds.Width.ToString("0.00", CultureInfo.InvariantCulture);
            NumH = bounds.Height.ToString("0.00", CultureInfo.InvariantCulture);

            if (snapshot.SelectedCount == 1)
            {
                NumRot = (snapshot.SingleRotationDegrees ?? 0.0).ToString("0.0", CultureInfo.InvariantCulture);
                CanEditCornerRadius = snapshot.SingleCornerRadius.HasValue;
                NumCornerRadius = snapshot.SingleCornerRadius.HasValue
                    ? snapshot.SingleCornerRadius.Value.ToString("0.00", CultureInfo.InvariantCulture)
                    : "0.00";
                SelectionStatusText = string.Format(CultureInfo.InvariantCulture, "{0} ({1:0.0} × {2:0.0} mm)", snapshot.SingleShapeName ?? string.Empty, bounds.Width, bounds.Height);
            }
            else
            {
                CanEditCornerRadius = false;
                NumRot = "0.0";
                SelectionStatusText = string.Format(CultureInfo.InvariantCulture, "{0} items ({1:0.0} × {2:0.0} mm)", snapshot.SelectedCount, bounds.Width, bounds.Height);
            }
        }
        finally
        {
            _suppressSync = false;
        }
    }

    public void CancelEdit(string? propertyName = null)
    {
        if (string.IsNullOrEmpty(propertyName))
        {
            SyncFromSelection();
            return;
        }

        var doc = _getDocument();
        var selected = _selection.GetSelectedShapes(doc);
        _suppressSync = true;
        try
        {
            if (selected.Count == 0)
            {
                RestoreFieldToDefault(propertyName);
            }
            else
            {
                var bounds = _selection.GetSelectionBounds(doc);
                var anchorPt = bounds.GetAnchorPoint(TransformAnchor);
                switch (propertyName)
                {
                    case nameof(NumX): NumX = anchorPt.X.ToString("0.00", CultureInfo.InvariantCulture); break;
                    case nameof(NumY): NumY = anchorPt.Y.ToString("0.00", CultureInfo.InvariantCulture); break;
                    case nameof(NumW): NumW = bounds.Width.ToString("0.00", CultureInfo.InvariantCulture); break;
                    case nameof(NumH): NumH = bounds.Height.ToString("0.00", CultureInfo.InvariantCulture); break;
                    case nameof(NumRot):
                        NumRot = selected.Count == 1
                            ? selected[0].Transform.GetRotationDegrees().ToString("0.0", CultureInfo.InvariantCulture)
                            : "0.0";
                        break;
                    case nameof(NumCornerRadius):
                        NumCornerRadius = selected.Count == 1 && selected[0] is RectangleShape rect
                            ? rect.CornerRadius.ToString("0.00", CultureInfo.InvariantCulture)
                            : "0.00";
                        break;
                }
            }
        }
        finally
        {
            _suppressSync = false;
        }

        ClearErrors(propertyName);
    }

    public void ApplyPositionOrSize(bool widthEdited, bool heightEdited)
    {
        if (_suppressSync) return;
        var doc = _getDocument();
        if (_selection.SelectedIds.Count == 0) return;

        ValidateProperty(NumX, nameof(NumX));
        ValidateProperty(NumY, nameof(NumY));
        ValidateProperty(NumW, nameof(NumW));
        ValidateProperty(NumH, nameof(NumH));

        if (HasPropertyError(nameof(NumX)) || HasPropertyError(nameof(NumY)) ||
            HasPropertyError(nameof(NumW)) || HasPropertyError(nameof(NumH)) ||
            !ValidationParsing.TryParseFiniteDouble(NumX, out double targetX) ||
            !ValidationParsing.TryParseFiniteDouble(NumY, out double targetY) ||
            !ValidationParsing.TryParseFiniteDouble(NumW, out double targetW) ||
            !ValidationParsing.TryParseFiniteDouble(NumH, out double targetH))
        {
            AnnounceErrors();
            return;
        }

        var curBounds = _selection.GetSelectionBounds(doc);
        if (LockAspectRatio && curBounds.Width > 0.01 && curBounds.Height > 0.01)
        {
            double ratio = curBounds.Width / curBounds.Height;
            if (widthEdited) targetH = Math.Max(0.1, targetW / ratio);
            else if (heightEdited) targetW = Math.Max(0.1, targetH * ratio);
        }

        if (_editor.ApplyNumericTransform(doc, _selection.SelectedIds, TransformAnchor, targetX, targetY, targetW, targetH, _undoRedo))
        {
            _onMutated();
        }
    }

    public void ApplyRotation()
    {
        if (_suppressSync || _selection.SelectedIds.Count == 0) return;
        ValidateProperty(NumRot, nameof(NumRot));
        if (HasPropertyError(nameof(NumRot)) || !ValidationParsing.TryParseFiniteDouble(NumRot, out double targetDeg))
        {
            AnnounceErrors();
            return;
        }

        if (_editor.ApplyNumericRotation(_getDocument(), _selection.SelectedIds, targetDeg, _undoRedo))
        {
            _onMutated();
        }
    }

    public void ApplyCornerRadius()
    {
        if (_suppressSync || !CanEditCornerRadius || _selection.SelectedIds.Count == 0) return;
        ValidateProperty(NumCornerRadius, nameof(NumCornerRadius));
        if (HasPropertyError(nameof(NumCornerRadius)) || !ValidationParsing.TryParseFiniteDouble(NumCornerRadius, out double radius))
        {
            AnnounceErrors();
            return;
        }

        if (_editor.ApplyCornerRadius(_getDocument(), _selection.SelectedIds, radius, _undoRedo))
        {
            _onMutated();
        }
    }

    protected override string BuildValidationSummary()
    {
        var messages = new List<string>();
        foreach (string field in ValidationFieldOrder)
        {
            foreach (var error in GetErrors(field))
            {
                if (!string.IsNullOrWhiteSpace(error.ErrorMessage))
                {
                    messages.Add(error.ErrorMessage);
                }
            }
        }
        return string.Join(" ", messages);
    }

    protected override void NotifyValidationPropertiesChanged() => OnPropertyChanged(nameof(HasValidationErrors));

    private void RestoreFieldToDefault(string propertyName)
    {
        switch (propertyName)
        {
            case nameof(NumX): NumX = "0.00"; break;
            case nameof(NumY): NumY = "0.00"; break;
            case nameof(NumW): NumW = "0.00"; break;
            case nameof(NumH): NumH = "0.00"; break;
            case nameof(NumRot): NumRot = "0.0"; break;
            case nameof(NumCornerRadius): NumCornerRadius = "0.00"; break;
        }
    }

    private void AnnounceErrors()
    {
        if (!string.IsNullOrEmpty(ValidationSummary))
        {
            ValidationAnnouncementRequested?.Invoke(this, ValidationSummary);
        }
    }
}
