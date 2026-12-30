using System;
using System.Collections.Generic;
using System.Threading;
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
        await grbl.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200, TestContext.Current.CancellationToken);

        var lines = new List<string> { "G21", "G90", "M4 S0" };
        for (int i = 0; i < 40; i++)
        {
            lines.Add($"G1 X{i * 2.5:0.00} Y{(i % 2) * 10:0.00} F3000 S500");
        }
        lines.Add("M5");
        lines.Add("G0 X0 Y0");

        await grbl.StreamJobAsync(lines, externalCt: TestContext.Current.CancellationToken);

        Assert.True(grbl.PeakRxBufferBytes <= GrblController.MaxRxBufferBytes);
        Assert.Equal(0, grbl.CurrentRxBufferBytes);

        // Wait briefly for virtual simulator motion queue to drain to Idle
        await Task.Delay(150, TestContext.Current.CancellationToken);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task EmergencyStop_CancelsActiveJobAndResetsState()
    {
        using var grbl = new GrblController(simSpeedMultiplier: 0.5);
        await grbl.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200, TestContext.Current.CancellationToken);

        var longJob = new List<string> { "G21", "G90", "M4 S200" };
        for (int i = 0; i < 60; i++)
        {
            longJob.Add($"G1 X{(i % 2 == 0 ? 100 : 0)} Y{i} F300 S500");
        }

        var jobTask = grbl.StreamJobAsync(longJob, externalCt: TestContext.Current.CancellationToken);
        await Task.Delay(80, TestContext.Current.CancellationToken);
        grbl.PauseJob();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        grbl.ResumeJob();
        await Task.Delay(50, TestContext.Current.CancellationToken);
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

        await grbl.ConnectAsync("COM99", 115200, TestContext.Current.CancellationToken);
        Assert.True(factoryCalled);
        Assert.True(grbl.IsConnected);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task SendRawCommand_RejectsEmbeddedNewlines()
    {
        using var grbl = new GrblController(simSpeedMultiplier: 20.0);
        await grbl.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            grbl.SendRawCommandAsync("G0 X10\nM3 S1000", TestContext.Current.CancellationToken));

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

        var lines = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);

        Assert.DoesNotContain(lines, l => l.Contains('\r') || l.Contains('\n'));
        Assert.DoesNotContain(lines, l => l.Trim() == "M3 S1000");
    }

    [Fact]
    public async Task StreamJob_SynchronousMode_KeepsAtMostOneLineInFlight()
    {
        using var grbl = new GrblController(simSpeedMultiplier: 20.0);
        await grbl.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200, new GrblConnectionOptions(StreamingMode: GrblStreamingMode.Synchronous), TestContext.Current.CancellationToken);

        var lines = new List<string> { "G21", "G90", "M4 S0" };
        for (int i = 0; i < 30; i++)
        {
            lines.Add($"G1 X{i * 2.0:0.00} Y{(i % 2) * 5:0.00} F3000 S500");
        }
        lines.Add("M5");

        await grbl.StreamJobAsync(lines, externalCt: TestContext.Current.CancellationToken);

        Assert.Equal(1, grbl.PeakInFlightLines);
        Assert.Equal(0, grbl.CurrentRxBufferBytes);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task StreamJob_BufferedMode_RespectsConfiguredRxBufferSize()
    {
        using var grbl = new GrblController(simSpeedMultiplier: 20.0);
        await grbl.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200, new GrblConnectionOptions(StreamingMode: GrblStreamingMode.Buffered, RxBufferSizeBytes: 64), TestContext.Current.CancellationToken);

        var lines = new List<string> { "G21", "G90", "M4 S0" };
        for (int i = 0; i < 40; i++)
        {
            lines.Add($"G1 X{i * 2.5:0.00} Y{(i % 2) * 10:0.00} F3000 S500");
        }
        lines.Add("M5");

        await grbl.StreamJobAsync(lines, externalCt: TestContext.Current.CancellationToken);

        Assert.InRange(grbl.PeakRxBufferBytes, 1, 64);
        Assert.Equal(0, grbl.CurrentRxBufferBytes);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task StreamJob_DetectsUnexpectedControllerResetDuringJob()
    {
        var fake = new FakeGrblTransport();
        int sent = 0;
        fake.OnSendLine = _ =>
        {
            sent++;
            if (sent == 1)
            {
                fake.EmitLine("ok");
            }
            else if (sent == 2)
            {
                fake.EmitLine("Grbl 1.1h ['$' for help]");
            }
        };

        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StreamingMode: GrblStreamingMode.Synchronous, StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            grbl.StreamJobAsync(new[] { "G21", "G90", "G0 X10 Y10" }, externalCt: TestContext.Current.CancellationToken));

        Assert.Contains("reset", ex.Message, StringComparison.OrdinalIgnoreCase);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task StreamJob_WakesAndFailsOnTransportError()
    {
        var fake = new FakeGrblTransport();
        fake.OnSendLine = _ => fake.EmitError("Serial read error: Port disconnected");

        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StreamingMode: GrblStreamingMode.Synchronous, StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            grbl.StreamJobAsync(new[] { "G21", "G90" }, externalCt: TestContext.Current.CancellationToken));

        Assert.Contains("Port disconnected", ex.Message);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task StreamJob_HandlesPaddedAndStatusInterleavedOk()
    {
        var fake = new FakeGrblTransport();
        int idx = 0;
        fake.OnSendLine = _ =>
        {
            idx++;
            if (idx == 1)
            {
                fake.EmitLine("ok ");
            }
            else if (idx == 2)
            {
                fake.EmitLine("<Run|MPos:1.000,2.000,0.000|FS:1000,500>ok");
            }
            else
            {
                fake.EmitLine("ok<Idle|MPos:1.000,2.000,0.000|FS:0,0>");
            }
        };

        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StreamingMode: GrblStreamingMode.Synchronous, StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        await grbl.StreamJobAsync(new[] { "G21", "G1 X1 Y2 F1000 S500", "M5" }, externalCt: TestContext.Current.CancellationToken);

        Assert.Equal(0, grbl.CurrentRxBufferBytes);
        Assert.Equal(GrblState.Idle, grbl.CurrentStatus.State);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task StreamJob_RespectsPollStatusDuringJobFalse()
    {
        var fake = new FakeGrblTransport();
        int pollsDuringJob = 0;
        int inJob = 0;
        int linesSent = 0;
        var jobLines = new[] { "G21", "G90", "G0 X10 Y10", "G1 X20 Y20 F1000 S500", "M5" };
        fake.OnRealtimeByte = b =>
        {
            if (b == (byte)'?' && Volatile.Read(ref inJob) == 1)
            {
                Interlocked.Increment(ref pollsDuringJob);
            }
        };
        fake.OnSendLine = _ =>
        {
            int sent = Interlocked.Increment(ref linesSent);
            if (sent == 1)
            {
                Volatile.Write(ref inJob, 1);
            }

            Task.Run(async () =>
            {
                await Task.Delay(50);
                if (sent == jobLines.Length)
                {
                    Volatile.Write(ref inJob, 0);
                }

                fake.EmitLine("ok");
            });
        };

        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(
                StreamingMode: GrblStreamingMode.Synchronous,
                StatusPollIntervalMs: 100,
                PollStatusDuringJob: false), TestContext.Current.CancellationToken);

        await grbl.StreamJobAsync(jobLines, externalCt: TestContext.Current.CancellationToken);

        Assert.Equal(0, Volatile.Read(ref pollsDuringJob));
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task HomeAndWaitAsync_SendsHomeCommandAndWaitsForAck()
    {
        var fake = new FakeGrblTransport();
        string? sentCmd = null;
        bool ackEmitted = false;
        fake.OnSendLine = line =>
        {
            sentCmd = line;
            Task.Run(async () =>
            {
                await Task.Delay(40);
                ackEmitted = true;
                fake.EmitLine("ok");
            });
        };

        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM5", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        var homeTask = grbl.HomeAndWaitAsync(TestContext.Current.CancellationToken);
        Assert.False(homeTask.IsCompleted);

        await homeTask;

        Assert.Equal("$H", sentCmd);
        Assert.True(ackEmitted);
        Assert.Equal(0, grbl.CurrentRxBufferBytes);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task HomeAndWaitAsync_ThrowsWhenControllerRejectsHoming()
    {
        var fake = new FakeGrblTransport();
        fake.OnSendLine = _ => fake.EmitLine("error:5");

        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM5", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => grbl.HomeAndWaitAsync(TestContext.Current.CancellationToken));

        Assert.Contains("$22=1", ex.Message);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public void ResolveAutoConnectPort_SelectsLastOrSingleRealPortAndSkipsVirtual()
    {
        Assert.Equal("COM5", SerialGrblTransport.ResolveAutoConnectPort(
            new[] { SerialGrblTransport.VirtualPortName, "COM3", "COM5" }, "com5"));

        Assert.Equal("COM5", SerialGrblTransport.ResolveAutoConnectPort(
            new[] { SerialGrblTransport.VirtualPortName, "COM5" }, null));

        Assert.Equal("COM6", SerialGrblTransport.ResolveAutoConnectPort(
            new[] { SerialGrblTransport.VirtualPortName, "COM6" }, "COM5"));

        Assert.Null(SerialGrblTransport.ResolveAutoConnectPort(
            new[] { SerialGrblTransport.VirtualPortName }, SerialGrblTransport.VirtualPortName));

        Assert.Null(SerialGrblTransport.ResolveAutoConnectPort(
            new[] { SerialGrblTransport.VirtualPortName, "COM3", "COM5" }, "COM9"));
    }

    [Fact]
    public async Task VirtualGrblTransport_ParsesCaseInsensitiveCommandsAndSignedDecimalWords()
    {
        using var sim = new VirtualGrblTransport(speedMultiplier: 100.0);
        var parser = new GrblStatusParser();
        GrblStatus? latest = null;
        sim.LineReceived += line =>
        {
            if (parser.TryParse(line, out var parsed))
            {
                latest = parsed;
            }
        };

        await sim.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200, TestContext.Current.CancellationToken);

        // Lowercase G90, M3, G1, and negative/leading-decimal X/Y/F/S words
        await sim.SendLineAsync("g90 m3 s250.4", TestContext.Current.CancellationToken);
        await sim.SendLineAsync("g1 x-12.5 y.75 f1500.5", TestContext.Current.CancellationToken);
        GrblStatus status = await WaitForIdleStatusAsync(sim, () => latest);
        Assert.Equal(GrblState.Idle, status.State);
        Assert.Equal(-12.5, status.MachinePos.X, 3);
        Assert.Equal(0.75, status.MachinePos.Y, 3);
        Assert.Equal(250, status.SpindleS);

        // Lowercase G91 relative move with negative Y and positive X
        await sim.SendLineAsync("g91 g1 x+2.5 y-1.25", TestContext.Current.CancellationToken);
        status = await WaitForIdleStatusAsync(sim, () => latest);
        Assert.Equal(-10.0, status.MachinePos.X, 3);
        Assert.Equal(-0.5, status.MachinePos.Y, 3);

        // Lowercase G90 and G0 rapid move returns to origin
        await sim.SendLineAsync("g90 g0 x0 y0", TestContext.Current.CancellationToken);
        status = await WaitForIdleStatusAsync(sim, () => latest);
        Assert.Equal(0.0, status.MachinePos.X, 3);
        Assert.Equal(0.0, status.MachinePos.Y, 3);

        // Lowercase M4 dynamic laser mode turns off S when Idle, and M5 clears modal S
        await sim.SendLineAsync("m4 s400", TestContext.Current.CancellationToken);
        await sim.SendLineAsync("g1 x5 y0 f1200", TestContext.Current.CancellationToken);
        status = await WaitForIdleStatusAsync(sim, () => latest);
        Assert.Equal(5.0, status.MachinePos.X, 3);
        Assert.Equal(0, status.SpindleS);

        await sim.SendLineAsync("m5", TestContext.Current.CancellationToken);
        await sim.SendLineAsync("m3", TestContext.Current.CancellationToken);
        status = await WaitForIdleStatusAsync(sim, () => latest);
        Assert.Equal(0, status.SpindleS);

        await sim.DisconnectAsync();
    }

    [Fact]
    public async Task VirtualGrblTransport_DistinguishesG0RapidFromG1AndG01Boundary()
    {
        using var sim = new VirtualGrblTransport(speedMultiplier: 1.0);
        var parser = new GrblStatusParser();
        GrblStatus? latest = null;
        sim.LineReceived += line =>
        {
            if (parser.TryParse(line, out var parsed))
            {
                latest = parsed;
            }
        };

        await sim.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200, TestContext.Current.CancellationToken);

        // Enter G1 cutting mode with M3 laser active, then send G01 (must NOT match G0 rapid)
        await sim.SendLineAsync("G90 G1 M3 S350 F300", TestContext.Current.CancellationToken);
        await sim.SendLineAsync("G01 X50 Y0", TestContext.Current.CancellationToken);

        GrblStatus running = await WaitForStatusAsync(sim, () => latest, s => s.State == GrblState.Run && s.FeedRate > 0);
        Assert.Equal(GrblState.Run, running.State);
        Assert.Equal(350, running.SpindleS);
        Assert.Equal(300, running.FeedRate);

        // Now send G0 rapid move: feed switches to 4000 and effective S drops to 0 during Run
        sim.SendRealtimeByte(0x18); // soft reset
        await sim.SendLineAsync("G90 M3 S350", TestContext.Current.CancellationToken);
        await sim.SendLineAsync("g0 x100 y0", TestContext.Current.CancellationToken);

        GrblStatus rapidRunning = await WaitForStatusAsync(sim, () => latest, s => s.State == GrblState.Run && s.FeedRate > 0);
        Assert.Equal(GrblState.Run, rapidRunning.State);
        Assert.Equal(0, rapidRunning.SpindleS);
        Assert.Equal(4000, rapidRunning.FeedRate);

        await sim.DisconnectAsync();
    }

    [Fact]
    public async Task VirtualGrblTransport_HandlesCaseInsensitiveJogWithAbsoluteAndRelativeModes()
    {
        using var sim = new VirtualGrblTransport(speedMultiplier: 100.0);
        var parser = new GrblStatusParser();
        GrblStatus? latest = null;
        sim.LineReceived += line =>
        {
            if (parser.TryParse(line, out var parsed))
            {
                latest = parsed;
            }
        };

        await sim.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200, TestContext.Current.CancellationToken);

        // Lowercase absolute jog with signed decimal coordinates and feed
        await sim.SendLineAsync("$j=g90 x15.25 y-4.5 f1200.5", TestContext.Current.CancellationToken);
        GrblStatus status = await WaitForIdleStatusAsync(sim, () => latest);
        Assert.Equal(GrblState.Idle, status.State);
        Assert.Equal(15.25, status.MachinePos.X, 3);
        Assert.Equal(-4.5, status.MachinePos.Y, 3);
        Assert.Equal(0, status.SpindleS);

        // Lowercase relative jog with negative X and leading-decimal Y
        await sim.SendLineAsync("$j=g91 x-5.25 y.5 f800", TestContext.Current.CancellationToken);
        status = await WaitForIdleStatusAsync(sim, () => latest);
        Assert.Equal(GrblState.Idle, status.State);
        Assert.Equal(10.0, status.MachinePos.X, 3);
        Assert.Equal(-4.0, status.MachinePos.Y, 3);

        await sim.DisconnectAsync();
    }

    [Fact]
    public async Task DisconnectAsync_CancelsActiveJobStopsPollingClearsRxBufferAndIsIdempotent()
    {
        var fake = new FakeGrblTransport();
        var lineSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pollObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int pollCount = 0;

        fake.OnSendLine = _ => lineSent.TrySetResult();
        fake.OnRealtimeByte = b =>
        {
            if (b == (byte)'?')
            {
                Interlocked.Increment(ref pollCount);
                pollObserved.TrySetResult();
            }
        };

        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(
                StreamingMode: GrblStreamingMode.Synchronous,
                StatusPollIntervalMs: 100,
                PollStatusDuringJob: true), TestContext.Current.CancellationToken);

        var jobTask = grbl.StreamJobAsync(new[] { "G21", "G90", "G0 X10 Y10" }, externalCt: TestContext.Current.CancellationToken);
        await lineSent.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await pollObserved.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(grbl.CurrentRxBufferBytes > 0);

        await grbl.DisconnectAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => jobTask);
        Assert.False(grbl.IsConnected);
        Assert.False(grbl.IsStreaming);
        Assert.Equal(0, grbl.CurrentRxBufferBytes);
        Assert.Equal(GrblState.Disconnected, grbl.CurrentStatus.State);

        int pollsAfterDisconnect = Volatile.Read(ref pollCount);
        await Task.Delay(250, TestContext.Current.CancellationToken);
        Assert.Equal(pollsAfterDisconnect, Volatile.Read(ref pollCount));

        // Repeated disconnect must complete cleanly
        await grbl.DisconnectAsync();
        Assert.False(grbl.IsConnected);
        Assert.Equal(0, grbl.CurrentRxBufferBytes);
    }

    [Fact]
    public async Task EmergencyStopAsync_CancelsActiveJobClearsRxBufferAndHandlesRepeatedCalls()
    {
        var fake = new FakeGrblTransport();
        var lineSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int softResetCount = 0;
        int m5Count = 0;

        fake.OnSendLine = line =>
        {
            if (line == "M5")
            {
                Interlocked.Increment(ref m5Count);
                return;
            }
            lineSent.TrySetResult();
        };
        fake.OnRealtimeByte = b =>
        {
            if (b == 0x18)
            {
                Interlocked.Increment(ref softResetCount);
            }
        };

        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(
                StreamingMode: GrblStreamingMode.Synchronous,
                StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        var jobTask = grbl.StreamJobAsync(new[] { "G21", "G90", "G1 X50 Y50 F1000 S500" }, externalCt: TestContext.Current.CancellationToken);
        await lineSent.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(grbl.CurrentRxBufferBytes > 0);

        await grbl.EmergencyStopAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => jobTask);
        Assert.False(grbl.IsStreaming);
        Assert.Equal(0, grbl.CurrentRxBufferBytes);
        Assert.Equal(1, Volatile.Read(ref softResetCount));
        Assert.Equal(1, Volatile.Read(ref m5Count));

        // Repeated emergency stop with no active job must still send soft reset + M5 cleanly
        await grbl.EmergencyStopAsync();
        Assert.Equal(0, grbl.CurrentRxBufferBytes);
        Assert.Equal(2, Volatile.Read(ref softResetCount));
        Assert.Equal(2, Volatile.Read(ref m5Count));

        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task VirtualGrblTransport_DisconnectAsync_ClearsStateAndIsIdempotent()
    {
        using var transport = new VirtualGrblTransport(speedMultiplier: 10.0);
        await transport.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200, TestContext.Current.CancellationToken);
        Assert.True(transport.IsConnected);

        await transport.SendLineAsync("G1 X50 Y50 F1000", TestContext.Current.CancellationToken);

        await transport.DisconnectAsync();
        Assert.False(transport.IsConnected);
        Assert.Equal(string.Empty, transport.PortName);

        // Repeated disconnect must complete cleanly
        await transport.DisconnectAsync();
        Assert.False(transport.IsConnected);
        Assert.Equal(string.Empty, transport.PortName);
    }

    [Fact]
    public async Task StreamJob_StripsMultipleCommentsTrailingSemicolonAndHandlesUnclosedParen()
    {
        var fake = new FakeGrblTransport();
        var sentLines = new List<string>();
        fake.OnSendLine = line =>
        {
            sentLines.Add(line);
            fake.EmitLine("ok");
        };

        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StreamingMode: GrblStreamingMode.Synchronous, StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        await grbl.StreamJobAsync(new[]
        {
            "",
            "   ",
            "; full line comment",
            "(first comment) (second comment)",
            " (a) (b) ; trailing comment ",
            "(lead) G1 X10 (mid X99) Y20 (tail Y88)",
            "G1 X15 Y25 ; move to target (X99)",
            "(lead) G1 X12 Y18 (unclosed"
        }, externalCt: TestContext.Current.CancellationToken);

        Assert.Equal(
            new[]
            {
                "G1 X10  Y20",
                "G1 X15 Y25",
                "G1 X12 Y18 (unclosed"
            },
            sentLines);

        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task VirtualGrblTransport_StripsMultipleCommentsTrailingSemicolonAndHandlesUnclosedParen()
    {
        using var transport = new VirtualGrblTransport(speedMultiplier: 100.0);
        var parser = new GrblStatusParser();
        int okCount = 0;
        GrblStatus? lastStatus = null;

        transport.LineReceived += line =>
        {
            if (line.Equals("ok", StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref okCount);
            }
            else if (parser.TryParse(line, out var status))
            {
                lastStatus = status;
            }
        };

        await transport.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200, TestContext.Current.CancellationToken);

        await transport.SendLineAsync("G90", TestContext.Current.CancellationToken);
        await transport.SendLineAsync("M3 S500", TestContext.Current.CancellationToken);

        int okBeforeComments = Volatile.Read(ref okCount);
        await transport.SendLineAsync("   ", TestContext.Current.CancellationToken);
        await transport.SendLineAsync("; semicolon comment", TestContext.Current.CancellationToken);
        await transport.SendLineAsync("(first) (second)", TestContext.Current.CancellationToken);
        await transport.SendLineAsync(" (a) (b) ; trailing ", TestContext.Current.CancellationToken);
        Assert.Equal(okBeforeComments + 4, Volatile.Read(ref okCount));

        async Task<GrblStatus> WaitForIdleAtAsync(double expectedX, double expectedY)
        {
            for (int i = 0; i < 100; i++)
            {
                transport.SendRealtimeByte((byte)'?');
                var status = lastStatus;
                if (status != null &&
                    status.State == GrblState.Idle &&
                    Math.Abs(status.MachinePos.X - expectedX) < 0.01 &&
                    Math.Abs(status.MachinePos.Y - expectedY) < 0.01)
                {
                    return status;
                }
                await Task.Delay(20);
            }

            transport.SendRealtimeByte((byte)'?');
            return lastStatus ?? throw new InvalidOperationException("No status report received from simulator.");
        }

        // Multiple parenthesized comments containing G-code-like tokens must all be stripped
        await transport.SendLineAsync("(lead) G1 X10 (X99 M5) Y20 (Y88 F100) F6000", TestContext.Current.CancellationToken);
        var afterMultiComment = await WaitForIdleAtAsync(10.0, 20.0);
        Assert.Equal(10.0, afterMultiComment.MachinePos.X, 2);
        Assert.Equal(20.0, afterMultiComment.MachinePos.Y, 2);
        Assert.Equal(500, afterMultiComment.SpindleS);

        // Trailing semicolon comment must be stripped
        await transport.SendLineAsync("G1 X15 Y25 F6000 ; X99 Y99 M5", TestContext.Current.CancellationToken);
        var afterSemicolon = await WaitForIdleAtAsync(15.0, 25.0);
        Assert.Equal(15.0, afterSemicolon.MachinePos.X, 2);
        Assert.Equal(25.0, afterSemicolon.MachinePos.Y, 2);
        Assert.Equal(500, afterSemicolon.SpindleS);

        // Unclosed parenthesis must stop stripping cleanly without throwing or looping forever
        await transport.SendLineAsync("(lead) G1 X20 Y30 F6000 (unclosed", TestContext.Current.CancellationToken);
        var afterUnclosed = await WaitForIdleAtAsync(20.0, 30.0);
        Assert.Equal(20.0, afterUnclosed.MachinePos.X, 2);
        Assert.Equal(30.0, afterUnclosed.MachinePos.Y, 2);
        Assert.Equal(500, afterUnclosed.SpindleS);

        await transport.DisconnectAsync();
    }

    [Fact]
    public async Task VirtualGrblTransport_UnlockCommandReturnsOk()
    {
        using var transport = new VirtualGrblTransport(speedMultiplier: 100.0);
        var receivedLines = new List<string>();
        transport.LineReceived += line => receivedLines.Add(line);

        await transport.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200, TestContext.Current.CancellationToken);
        receivedLines.Clear();

        await transport.SendLineAsync("$X", TestContext.Current.CancellationToken);
        await transport.SendLineAsync("$x", TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "ok", "ok" }, receivedLines);
        await transport.DisconnectAsync();
    }

    [Fact]
    public void GrblStatusParser_ParsesAccessoryCoolantFlagsAndClearsOnOverrideWithoutAccessory()
    {
        var parser = new GrblStatusParser();

        Assert.True(parser.TryParse("<Run|MPos:1.000,2.000,0.000|FS:1000,500|Ov:100,100,100|A:SFM>", out var both));
        Assert.True(both.MistCoolantActive);
        Assert.True(both.FloodCoolantActive);

        Assert.True(parser.TryParse("<Run|MPos:1.000,2.000,0.000|FS:1000,500|A:F>", out var floodOnly));
        Assert.False(floodOnly.MistCoolantActive);
        Assert.True(floodOnly.FloodCoolantActive);

        Assert.True(parser.TryParse("<Run|MPos:1.000,2.000,0.000|FS:1000,500|A:M>", out var mistOnly));
        Assert.True(mistOnly.MistCoolantActive);
        Assert.False(mistOnly.FloodCoolantActive);

        Assert.True(parser.TryParse("<Idle|MPos:1.000,2.000,0.000|FS:0,0|Ov:100,100,100>", out var cleared));
        Assert.False(cleared.MistCoolantActive);
        Assert.False(cleared.FloodCoolantActive);
    }

    [Fact]
    public async Task VirtualGrblTransport_SimulatesM7M8M9AndClearsOnSoftReset()
    {
        using var sim = new VirtualGrblTransport(speedMultiplier: 100.0);
        var parser = new GrblStatusParser();
        GrblStatus? latest = null;
        sim.LineReceived += line =>
        {
            if (parser.TryParse(line, out var parsed))
            {
                latest = parsed;
            }
        };

        await sim.ConnectAsync(SerialGrblTransport.VirtualPortName, 115200, TestContext.Current.CancellationToken);

        await sim.SendLineAsync("M7", TestContext.Current.CancellationToken);
        sim.SendRealtimeByte((byte)'?');
        Assert.NotNull(latest);
        Assert.True(latest!.MistCoolantActive);
        Assert.False(latest.FloodCoolantActive);

        await sim.SendLineAsync("M8", TestContext.Current.CancellationToken);
        sim.SendRealtimeByte((byte)'?');
        Assert.True(latest.MistCoolantActive);
        Assert.True(latest.FloodCoolantActive);

        await sim.SendLineAsync("M9", TestContext.Current.CancellationToken);
        sim.SendRealtimeByte((byte)'?');
        Assert.False(latest.MistCoolantActive);
        Assert.False(latest.FloodCoolantActive);

        await sim.SendLineAsync("M8", TestContext.Current.CancellationToken);
        sim.SendRealtimeByte(0x18);
        sim.SendRealtimeByte((byte)'?');
        Assert.False(latest.MistCoolantActive);
        Assert.False(latest.FloodCoolantActive);

        await sim.DisconnectAsync();
    }

    [Fact]
    public async Task GrblController_SendsM7M8M9AndSendsM9OnEmergencyStop()
    {
        var sent = new List<string>();
        var fake = new FakeGrblTransport
        {
            OnSendLine = line => sent.Add(line)
        };
        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        await grbl.SendAirAssistMistOnAsync(TestContext.Current.CancellationToken);
        await grbl.SendAirAssistFloodOnAsync(TestContext.Current.CancellationToken);
        await grbl.SendAirAssistOffAsync(TestContext.Current.CancellationToken);
        Assert.Equal(new[] { "M7", "M8", "M9" }, sent);

        sent.Clear();
        await grbl.EmergencyStopAsync();
        Assert.Equal(new[] { "M5", "M9" }, sent);

        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task WaitForIdleAsync_VirtualGrblLongMove_WaitsUntilMotionFinishesAndReportsIdle()
    {
        using var grbl = new GrblController(simSpeedMultiplier: 20.0);
        await grbl.ConnectAsync(
            SerialGrblTransport.VirtualPortName,
            115200,
            new GrblConnectionOptions(StreamingMode: GrblStreamingMode.Synchronous, StatusPollIntervalMs: 100),
            TestContext.Current.CancellationToken);

        // At 600 mm/min with 20x simulation speed = 200 mm/s, a 120 mm move takes ~600 ms after streaming finishes.
        var lines = new[]
        {
            "G21",
            "G90",
            "M4 S0",
            "G1 X120 Y0 F600 S500",
            "M2",
            "G1 S0",
            "M5"
        };

        await grbl.StreamJobAsync(lines, externalCt: TestContext.Current.CancellationToken);

        // Streaming finishes before the physical move finishes; WaitForIdleAsync must wait until Idle at X=120.
        await grbl.WaitForIdleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(GrblState.Idle, grbl.CurrentStatus.State);
        Assert.InRange(grbl.CurrentStatus.MachinePos.X, 119.5, 120.5);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task WaitForIdleAsync_StaleInitialIdleFollowedByRunAndHold_WaitsUntilFinalIdle()
    {
        int pollCount = 0;
        var sawRun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sawHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowIdle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        FakeGrblTransport? fake = null;
        fake = new FakeGrblTransport
        {
            OnRealtimeByte = b =>
            {
                if (b != (byte)'?') return;
                int n = Interlocked.Increment(ref pollCount);
                if (n == 1)
                {
                    // Simulate a stale in-flight Idle response from before motion began.
                    fake!.EmitLine("<Idle|MPos:0.000,0.000,0.000|FS:0,0>");
                }
                else if (n == 2)
                {
                    fake!.EmitLine("<Run|MPos:10.000,0.000,0.000|FS:600,500>");
                    sawRun.TrySetResult();
                }
                else if (!allowIdle.Task.IsCompleted)
                {
                    fake!.EmitLine("<Hold:0|MPos:20.000,0.000,0.000|FS:0,0>");
                    sawHold.TrySetResult();
                }
                else
                {
                    fake!.EmitLine("<Idle|MPos:100.000,0.000,0.000|FS:0,0>");
                }
            }
        };

        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync(
            "COM1",
            115200,
            new GrblConnectionOptions(StatusPollIntervalMs: 100, PollStatusDuringJob: false),
            TestContext.Current.CancellationToken);

        Task waitTask = grbl.WaitForIdleAsync(TestContext.Current.CancellationToken);

        await sawRun.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(waitTask.IsCompleted);

        await sawHold.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(waitTask.IsCompleted);

        allowIdle.TrySetResult();
        await waitTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(GrblState.Idle, grbl.CurrentStatus.State);
        Assert.Equal(100.0, grbl.CurrentStatus.MachinePos.X, 3);
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task WaitForIdleAsync_ThrowsOnAlarmAndReset_AndCancelsOnEmergencyStop()
    {
        // 1. Alarm status report aborts WaitForIdleAsync
        FakeGrblTransport? alarmFake = null;
        alarmFake = new FakeGrblTransport
        {
            OnRealtimeByte = b =>
            {
                if (b == (byte)'?')
                {
                    alarmFake!.EmitLine("<Alarm|MPos:5.000,0.000,0.000|FS:0,0>");
                }
            }
        };
        using (var grbl = new GrblController(transportFactory: _ => alarmFake))
        {
            await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 100), TestContext.Current.CancellationToken);
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => grbl.WaitForIdleAsync(TestContext.Current.CancellationToken));
            Assert.Contains("Alarm", ex.Message, StringComparison.OrdinalIgnoreCase);
            await grbl.DisconnectAsync();
        }

        // 2. Unexpected controller reset aborts WaitForIdleAsync
        var resetPollSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeGrblTransport? resetFake = null;
        resetFake = new FakeGrblTransport
        {
            OnRealtimeByte = b =>
            {
                if (b == (byte)'?')
                {
                    resetFake!.EmitLine("<Run|MPos:5.000,0.000,0.000|FS:500,500>");
                    resetPollSeen.TrySetResult();
                }
            }
        };
        using (var grbl = new GrblController(transportFactory: _ => resetFake))
        {
            await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 100), TestContext.Current.CancellationToken);
            Task waitTask = grbl.WaitForIdleAsync(TestContext.Current.CancellationToken);
            await resetPollSeen.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            resetFake.EmitLine("Grbl 1.1h ['$' for help]");
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => waitTask);
            Assert.Contains("reset", ex.Message, StringComparison.OrdinalIgnoreCase);
            await grbl.DisconnectAsync();
        }

        // 3. EmergencyStopAsync cancels WaitForIdleAsync
        var estopPollSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeGrblTransport? estopFake = null;
        estopFake = new FakeGrblTransport
        {
            OnRealtimeByte = b =>
            {
                if (b == (byte)'?')
                {
                    estopFake!.EmitLine("<Run|MPos:5.000,0.000,0.000|FS:500,500>");
                    estopPollSeen.TrySetResult();
                }
            }
        };
        using (var grbl = new GrblController(transportFactory: _ => estopFake))
        {
            await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 100), TestContext.Current.CancellationToken);
            Task waitTask = grbl.WaitForIdleAsync(TestContext.Current.CancellationToken);
            await estopPollSeen.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await grbl.EmergencyStopAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waitTask);
            await grbl.DisconnectAsync();
        }
    }

    [Fact]
    public async Task WaitForIdleAsync_DisabledPollingOrSilentTransport_ReturnsGracefully()
    {
        // 1. StatusPollIntervalMs == 0 returns immediately without sending '?'
        int disabledPolls = 0;
        var disabledFake = new FakeGrblTransport
        {
            OnRealtimeByte = b =>
            {
                if (b == (byte)'?') Interlocked.Increment(ref disabledPolls);
            }
        };
        using (var grbl = new GrblController(transportFactory: _ => disabledFake))
        {
            await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);
            await grbl.WaitForIdleAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, disabledPolls);
            await grbl.DisconnectAsync();
        }

        // 2. Silent transport that never replies to '?' falls through after initialStatusTimeout
        var logs = new List<string>();
        var silentFake = new FakeGrblTransport();
        using (var grbl = new GrblController(transportFactory: _ => silentFake))
        {
            grbl.LogAdded += entry => logs.Add(entry.Text);
            await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 100), TestContext.Current.CancellationToken);
            await grbl.WaitForIdleInternalAsync(TimeSpan.FromMilliseconds(150), TestContext.Current.CancellationToken);
            Assert.Contains(logs, m => m.Contains("No GRBL status response", StringComparison.OrdinalIgnoreCase));
            await grbl.DisconnectAsync();
        }
    }

    private static Task<GrblStatus> WaitForIdleStatusAsync(VirtualGrblTransport sim, Func<GrblStatus?> getLatest)
        => WaitForStatusAsync(sim, getLatest, s => s.State == GrblState.Idle);

    private static async Task<GrblStatus> WaitForStatusAsync(
        VirtualGrblTransport sim,
        Func<GrblStatus?> getLatest,
        Func<GrblStatus, bool> predicate,
        int timeoutMs = 2000)
    {
        int elapsed = 0;
        while (elapsed < timeoutMs)
        {
            await Task.Delay(25);
            elapsed += 25;
            sim.SendRealtimeByte((byte)'?');
            GrblStatus? status = getLatest();
            if (status is not null && predicate(status))
            {
                return status;
            }
        }

        sim.SendRealtimeByte((byte)'?');
        return getLatest() ?? throw new TimeoutException("Timed out waiting for VirtualGrblTransport status report.");
    }

    private sealed class FakeGrblTransport : IGrblTransport
    {
        public bool IsConnected { get; private set; }
        public string PortName { get; private set; } = string.Empty;
        public Action<string>? OnSendLine { get; set; }
        public Action<byte>? OnRealtimeByte { get; set; }

        public event Action<string>? LineReceived;
        public event Action<string>? ErrorOccurred;

        public Task ConnectAsync(string port, int baudRate, CancellationToken ct = default)
        {
            IsConnected = true;
            PortName = port;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync()
        {
            IsConnected = false;
            return Task.CompletedTask;
        }

        public Task SendLineAsync(string line, CancellationToken ct = default)
        {
            OnSendLine?.Invoke(line);
            return Task.CompletedTask;
        }

        public void SendRealtimeByte(byte value) => OnRealtimeByte?.Invoke(value);

        public void EmitLine(string line) => LineReceived?.Invoke(line);
        public void EmitError(string error) => ErrorOccurred?.Invoke(error);

        public void Dispose() => IsConnected = false;
    }
}
