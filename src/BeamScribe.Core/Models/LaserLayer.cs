using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace BeamScribe.Core.Models;

public enum LaserOperationMode
{
    Line,
    Dashed,
    Fill
}

public enum AirAssistMode
{
    Off,
    M8Flood,
    M7Mist,
    M7AndM8
}

public sealed class LaserLayer : INotifyPropertyChanged, INotifyPropertyChanging
{
    private Guid _id = Guid.NewGuid();
    private string _name = "Cut";
    private string _colorHex = "#2563EB";
    private int _order;
    private bool _isVisible = true;
    private bool _isOutputEnabled = true;
    private LaserOperationMode _mode = LaserOperationMode.Line;
    private double _speedMmPerMin = 600;
    private double _powerPercent = 80;
    private int _passes = 1;
    private double _hatchIntervalMm = 0.12;
    private double _hatchAngleDeg;
    private double _overscanMm = 2.5;
    private double _kerfOffsetMm;
    private double _dashLengthMm = 3.0;
    private double _dashGapMm = 2.0;
    private AirAssistMode _airAssistMode = AirAssistMode.Off;

    public event PropertyChangingEventHandler? PropertyChanging;
    public event PropertyChangedEventHandler? PropertyChanged;

    public Guid Id { get => _id; set => SetField(ref _id, value); }
    public string Name { get => _name; set => SetField(ref _name, value); }
    public string ColorHex { get => _colorHex; set => SetField(ref _colorHex, value); }
    public int Order { get => _order; set => SetField(ref _order, value); }
    public bool IsVisible { get => _isVisible; set => SetField(ref _isVisible, value); }
    public bool IsOutputEnabled { get => _isOutputEnabled; set => SetField(ref _isOutputEnabled, value); }

    public LaserOperationMode Mode { get => _mode; set => SetField(ref _mode, value); }
    public double SpeedMmPerMin { get => _speedMmPerMin; set => SetField(ref _speedMmPerMin, value); }
    public double PowerPercent { get => _powerPercent; set => SetField(ref _powerPercent, value); }
    public int Passes { get => _passes; set => SetField(ref _passes, value); }

    public double HatchIntervalMm { get => _hatchIntervalMm; set => SetField(ref _hatchIntervalMm, value); }
    public double HatchAngleDeg { get => _hatchAngleDeg; set => SetField(ref _hatchAngleDeg, value); }
    public double OverscanMm { get => _overscanMm; set => SetField(ref _overscanMm, value); }
    public double KerfOffsetMm { get => _kerfOffsetMm; set => SetField(ref _kerfOffsetMm, value); }
    public double DashLengthMm { get => _dashLengthMm; set => SetField(ref _dashLengthMm, value); }
    public double DashGapMm { get => _dashGapMm; set => SetField(ref _dashGapMm, value); }
    public AirAssistMode AirAssistMode { get => _airAssistMode; set => SetField(ref _airAssistMode, value); }

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        PropertyChanging?.Invoke(this, new PropertyChangingEventArgs(propertyName));
        field = value;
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
