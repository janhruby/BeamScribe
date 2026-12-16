using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Grbl;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using Xunit;

namespace BeamScribe.Core.Tests;

public class GrblProtocolAndStreamerTests
{
    [Fact]
    public void StatusParser_ParsesMPosAndPersistsWcoAcrossReports()
    {
        var parser = new GrblStatusParser();

        Assert.True(parser.TryParse("<Idle|MPos:50.000,60.000,0.000|FS:0,0|WCO:10.000,20.000,0.000>", out var s1));
        Assert.Equal(GrblState.Idle, s1.State);
        Assert.Equal(50.0, s1.MachinePos.X, 3);
        Assert.Equal(40.0, s1.WorkPos.X, 3);
        Assert.Equal(40.0, s1.WorkPos.Y, 3);

        // Next report omits WCO; parser must reuse persisted WCO
        Assert.True(parser.TryParse("<Run|MPos:55.000,70.000,0.000|FS:1200,500>", out var s2));
        Assert.Equal(GrblState.Run, s2.State);
        Assert.Equal(45.0, s2.WorkPos.X, 3);
        Assert.Equal(50.0, s2.WorkPos.Y, 3);
        Assert.Equal(1200, s2.FeedRate);
        Assert.Equal(500, s2.SpindleS);
    }

    [Fact]
    public void ErrorCatalog_DescribesKnownCodes()
    {
        string err = GrblErrorCatalog.Describe("error:22");
        string alarm = GrblErrorCatalog.Describe("ALARM:1");

        Assert.Contains("Feed rate", err);
        Assert.Contains("Hard limit", alarm);
    }

    [Fact]
    public async Task StreamJob_Respects127ByteRxBufferAndCompletesAgainstVirtualSimulator()
    {
        using var grbl = new GrblController(simSpeedMultiplier: 20.0);
        await grbl.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200);

        var lines = new List<string> { "G21", "G90", "M4 S0" };
        for (int i = 0; i < 40; i++)
        {
            lines.Add($"G1 X{i * 2.5:0.00} Y{(i % 2) * 10:0.00} F3000 S500");
        }
        lines.Add("M5");
        lines.Add("G0 X0 Y0");

        await grbl.StreamJobAsync(lines);

        Assert.True(grbl.PeakRxBufferBytes <= GrblController.MaxRxBufferBytes);
        Assert.Equal(0, grbl.CurrentRxBufferBytes);

        // Wait briefly for virtual simulator motion queue to drain to Idle
        await Task.Delay(150);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task EmergencyStop_CancelsActiveJobAndResetsState()
    {
        using var grbl = new GrblController(simSpeedMultiplier: 0.5);
        await grbl.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200);

        var longJob = new List<string> { "G21", "G90", "M4 S200" };
        for (int i = 0; i < 60; i++)
        {
            longJob.Add($"G1 X{(i % 2 == 0 ? 100 : 0)} Y{i} F300 S500");
        }

        var jobTask = grbl.StreamJobAsync(longJob);
        await Task.Delay(80);
        grbl.PauseJob();
        await Task.Delay(50);
        grbl.ResumeJob();
        await Task.Delay(50);
        await grbl.EmergencyStopAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => jobTask);
        Assert.Equal(0, grbl.CurrentRxBufferBytes);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task GrblController_UsesInjectedTransportFactory()
    {
        bool factoryCalled = false;
        using var grbl = new GrblController(transportFactory: port =>
        {
            factoryCalled = true;
            return new VirtualGrblTransport(speedMultiplier: 10.0);
        });

        await grbl.ConnectAsync("COM99", 115200);
        Assert.True(factoryCalled);
        Assert.True(grbl.IsConnected);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task SendRawCommand_RejectsEmbeddedNewlines()
    {
        using var grbl = new GrblController(simSpeedMultiplier: 20.0);
        await grbl.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            grbl.SendRawCommandAsync("G0 X10\nM3 S1000"));

        await grbl.DisconnectAsync();
    }

    [Fact]
    public void GCodeEmitter_SanitizesControlCharsInMachineName()
    {
        var profile = new MachineProfile
        {
            Name = "Laser\r\nM3 S1000"
        };
        var job = new ToolpathJob();

        var lines = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft);

        Assert.DoesNotContain(lines, l => l.Contains('\r') || l.Contains('\n'));
        Assert.DoesNotContain(lines, l => l.Trim() == "M3 S1000");
    }
}
