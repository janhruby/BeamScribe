using CommunityToolkit.Mvvm.ComponentModel;

namespace BeamScribe.App.ViewModels;

public abstract partial class ValidatedViewModelBase : ObservableValidator
{
    [ObservableProperty] public partial string ValidationSummary { get; set; }

    public bool HasValidationErrors => HasErrors;

    public string? FirstInvalidPropertyName =>
        ValidationFieldOrder.FirstOrDefault(HasPropertyError);

    protected abstract IReadOnlyList<string> ValidationFieldOrder { get; }

    protected virtual bool SuppressRevalidation => false;

    protected ValidatedViewModelBase()
    {
        ValidationSummary = string.Empty;
        ErrorsChanged += (_, _) => RefreshValidationState();
    }

    public bool ValidateAll()
    {
        ValidateAllProperties();
        RefreshValidationState();
        return !HasErrors;
    }

    protected bool HasPropertyError(string propertyName) =>
        GetErrors(propertyName).Any();

    protected string GetFirstError(string propertyName) =>
        GetErrors(propertyName).FirstOrDefault()?.ErrorMessage ?? string.Empty;

    protected void RevalidateIfInvalid(object? value, string propertyName)
    {
        if (SuppressRevalidation)
        {
            return;
        }

        if (HasPropertyError(propertyName))
        {
            ValidateProperty(value, propertyName);
        }
    }

    protected virtual void UpdateFieldErrorProperties()
    {
    }

    protected virtual string BuildValidationSummary() =>
        string.Join(
            " ",
            ValidationFieldOrder
                .Select(GetFirstError)
                .Where(message => !string.IsNullOrEmpty(message)));

    protected virtual void NotifyValidationPropertiesChanged()
    {
        OnPropertyChanged(nameof(HasValidationErrors));
        OnPropertyChanged(nameof(FirstInvalidPropertyName));
    }

    protected void RefreshValidationState()
    {
        UpdateFieldErrorProperties();
        ValidationSummary = BuildValidationSummary();
        NotifyValidationPropertiesChanged();
    }
}
