using IxMilia.Dxf;

namespace BeamScribe.Core.Import;

internal static class DxfUnitResolver
{
    public static string DescribeDxfUnits(DxfUnits units, DxfLengthUnit unitlessDefault) => units switch
    {
        DxfUnits.Inches => "Inches",
        DxfUnits.Feet => "Feet",
        DxfUnits.Millimeters => "Millimeters",
        DxfUnits.Centimeters => "Centimeters",
        DxfUnits.Meters => "Meters",
        DxfUnits.Microns => "Microns",
        DxfUnits.Mils => "Mils",
        DxfUnits.Unitless => $"Unitless (assumed {unitlessDefault})",
        _ => $"{units} (assumed {unitlessDefault})"
    };

    public static double ResolveUnitScaleMm(DxfUnits units, DxfLengthUnit unitlessDefault) => units switch
    {
        DxfUnits.Inches => 25.4,
        DxfUnits.Feet => 304.8,
        DxfUnits.Millimeters => 1.0,
        DxfUnits.Centimeters => 10.0,
        DxfUnits.Meters => 1000.0,
        DxfUnits.Microns => 0.001,
        DxfUnits.Mils => 0.0254,
        _ => unitlessDefault switch
        {
            DxfLengthUnit.Inches => 25.4,
            DxfLengthUnit.Centimeters => 10.0,
            DxfLengthUnit.Meters => 1000.0,
            _ => 1.0
        }
    };
}
