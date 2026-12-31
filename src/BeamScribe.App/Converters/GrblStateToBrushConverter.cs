using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using BeamScribe.Core.Grbl;

namespace BeamScribe.App.Converters;

public sealed class GrblStateToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is GrblState state ? ToBrush(state) : Brushes.Gray;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    public static Brush ToBrush(GrblState state) => state switch
    {
        GrblState.Idle => Brushes.LimeGreen,
        GrblState.Run or GrblState.Jog or GrblState.Home => Brushes.DodgerBlue,
        GrblState.Hold => Brushes.Orange,
        GrblState.Alarm or GrblState.Door => Brushes.Red,
        _ => Brushes.Gray
    };
}
