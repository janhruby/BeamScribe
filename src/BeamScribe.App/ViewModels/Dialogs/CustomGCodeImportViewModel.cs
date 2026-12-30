using BeamScribe.App.Services;
using BeamScribe.Core.Models;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public sealed partial class CustomGCodeImportViewModel
{
    public sealed record ProfileItem(
        string ProfileName,
        string JobStartGCode,
        string JobEndGCode,
        bool HasCustomStart,
        bool HasCustomEnd);

    public IReadOnlyList<ProfileItem> Profiles { get; }
    public CustomGCodeImportChoice Choice { get; private set; } = CustomGCodeImportChoice.Cancel;

    public event Action<bool>? CloseRequested;

    public CustomGCodeImportViewModel(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode)
    {
        ArgumentNullException.ThrowIfNull(profilesWithCustomGCode);
        Profiles = profilesWithCustomGCode
            .Select(p => new ProfileItem(
                p.ProfileName,
                p.JobStartGCode,
                p.JobEndGCode,
                MachineProfileLimits.IsNonDefaultJobStartGCode(p.JobStartGCode),
                MachineProfileLimits.IsNonDefaultJobEndGCode(p.JobEndGCode)))
            .ToList();
    }

    [RelayCommand]
    private void Accept()
    {
        Choice = CustomGCodeImportChoice.AcceptCustomGCode;
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void ResetToDefaults()
    {
        Choice = CustomGCodeImportChoice.ResetToDefaults;
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        Choice = CustomGCodeImportChoice.Cancel;
        CloseRequested?.Invoke(false);
    }
}
