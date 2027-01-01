using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeamScribe.App.ViewModels;

public abstract partial class ValidatedViewModelBase : ObservableValidator
{
    private static readonly ConcurrentDictionary<Type, Dictionary<string, Func<ValidatedViewModelBase, object?>>> PropertyGettersCache = new();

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

    public void ValidateField(string propertyName)
    {
        if (string.IsNullOrEmpty(propertyName))
        {
            return;
        }

        var getters = PropertyGettersCache.GetOrAdd(
            GetType(),
            static (type, fieldOrder) => BuildPropertyGetters(type, fieldOrder),
            ValidationFieldOrder);

        if (getters.TryGetValue(propertyName, out var getter))
        {
            ValidateProperty(getter(this), propertyName);
        }
    }

    public bool ValidateAll()
    {
        ValidateAllProperties();
        RefreshValidationState();
        return !HasErrors;
    }

    private static Dictionary<string, Func<ValidatedViewModelBase, object?>> BuildPropertyGetters(
        Type type,
        IReadOnlyList<string> fieldOrder)
    {
        var getters = new Dictionary<string, Func<ValidatedViewModelBase, object?>>(fieldOrder.Count, StringComparer.Ordinal);
        foreach (string propertyName in fieldOrder)
        {
            if (string.IsNullOrEmpty(propertyName) || getters.ContainsKey(propertyName))
            {
                continue;
            }

            PropertyInfo? property = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            if (property is null || property.GetIndexParameters().Length != 0 || property.GetMethod is null)
            {
                continue;
            }

            ParameterExpression instanceParam = Expression.Parameter(typeof(ValidatedViewModelBase), "instance");
            UnaryExpression castInstance = Expression.Convert(instanceParam, type);
            MemberExpression propertyAccess = Expression.Property(castInstance, property);
            UnaryExpression boxResult = Expression.Convert(propertyAccess, typeof(object));
            var lambda = Expression.Lambda<Func<ValidatedViewModelBase, object?>>(boxResult, instanceParam);
            getters[propertyName] = lambda.Compile();
        }

        return getters;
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
