using BeamScribe.Core.Models;

namespace BeamScribe.Core.Tests;

public class LaserLayerNotificationTests
{
    [Fact]
    public void SetField_RaisesPropertyChangingBeforeMutationAndPropertyChangedAfter()
    {
        var layer = new LaserLayer { SpeedMmPerMin = 600 };
        var events = new List<(string Kind, string? PropertyName, double ObservedSpeed)>();

        layer.PropertyChanging += (_, e) =>
            events.Add(("Changing", e.PropertyName, layer.SpeedMmPerMin));
        layer.PropertyChanged += (_, e) =>
            events.Add(("Changed", e.PropertyName, layer.SpeedMmPerMin));

        layer.SpeedMmPerMin = 900;

        Assert.Equal(2, events.Count);
        Assert.Equal(("Changing", nameof(LaserLayer.SpeedMmPerMin), 600), events[0]);
        Assert.Equal(("Changed", nameof(LaserLayer.SpeedMmPerMin), 900), events[1]);
    }

    [Fact]
    public void SetField_ReassigningSameValue_RaisesNeitherChangingNorChanged()
    {
        var layer = new LaserLayer
        {
            Name = "Cut",
            ColorHex = "#2563EB",
            Mode = LaserOperationMode.Line,
            SpeedMmPerMin = 600,
            IsVisible = true,
            IsOutputEnabled = true,
            AirAssistMode = AirAssistMode.Off
        };

        int changingCount = 0;
        int changedCount = 0;
        layer.PropertyChanging += (_, _) => changingCount++;
        layer.PropertyChanged += (_, _) => changedCount++;

        layer.Name = "Cut";
        layer.ColorHex = "#2563EB";
        layer.Mode = LaserOperationMode.Line;
        layer.SpeedMmPerMin = 600;
        layer.IsVisible = true;
        layer.IsOutputEnabled = true;
        layer.AirAssistMode = AirAssistMode.Off;

        Assert.Equal(0, changingCount);
        Assert.Equal(0, changedCount);
    }
}
