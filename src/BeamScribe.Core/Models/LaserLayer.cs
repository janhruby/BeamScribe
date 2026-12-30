using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace BeamScribe.Core.Models;

public sealed class LaserLayer : INotifyPropertyChanged, INotifyPropertyChanging
{
    public event PropertyChangingEventHandler? PropertyChanging;
    public event PropertyChangedEventHandler? PropertyChanged;

    public Guid Id { get; set => SetField(ref field, value); } = Guid.NewGuid();
    public string Name { get; set => SetField(ref field, value); } = "Cut";
    public string ColorHex { get; set => SetField(ref field, value); } = "#2563EB";
    public int Order { get; set => SetField(ref field, value); }
    public bool IsVisible { get; set => SetField(ref field, value); } = true;
    public bool IsOutputEnabled { get; set => SetField(ref field, value); } = true;

    public LaserOperationMode Mode { get; set => SetField(ref field, value); } = LaserOperationMode.Line;
    public double SpeedMmPerMin { get; set => SetField(ref field, value); } = 600;
    public double PowerPercent { get; set => SetField(ref field, value); } = 80;
    public int Passes { get; set => SetField(ref field, value); } = 1;

    public double HatchIntervalMm { get; set => SetField(ref field, value); } = 0.12;
    public double HatchAngleDeg { get; set => SetField(ref field, value); }
    public double OverscanMm { get; set => SetField(ref field, value); } = 2.5;
    public double KerfOffsetMm { get; set => SetField(ref field, value); }
    public double DashLengthMm { get; set => SetField(ref field, value); } = 3.0;
    public double DashGapMm { get; set => SetField(ref field, value); } = 2.0;
    public AirAssistMode AirAssistMode { get; set => SetField(ref field, value); } = AirAssistMode.Off;

    private void SetField<T>(ref T backingField, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(backingField, value)) return;
        PropertyChanging?.Invoke(this, new PropertyChangingEventArgs(propertyName));
        backingField = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public LaserLayer Clone() => new()
    {
        Id = Id,
        Name = Name,
        ColorHex = ColorHex,
        Order = Order,
        IsVisible = IsVisible,
        IsOutputEnabled = IsOutputEnabled,
        Mode = Mode,
        SpeedMmPerMin = SpeedMmPerMin,
        PowerPercent = PowerPercent,
        Passes = Passes,
        HatchIntervalMm = HatchIntervalMm,
        HatchAngleDeg = HatchAngleDeg,
        OverscanMm = OverscanMm,
        KerfOffsetMm = KerfOffsetMm,
        DashLengthMm = DashLengthMm,
        DashGapMm = DashGapMm,
        AirAssistMode = AirAssistMode
    };
}
