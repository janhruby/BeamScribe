using BeamScribe.Core.Models;

namespace BeamScribe.Core.Grbl;

public interface IGrblController : IDisposable
{
    bool IsConnected { get; }
    bool IsStreaming { get; }
    int CurrentRxBufferBytes { get; }
    int PeakRxBufferBytes { get; }
    int PeakInFlightLines { get; }
    GrblStatus CurrentStatus { get; }

    event Action<GrblStatus>? StatusUpdated;
    event Action<GrblLogEntry>? LogAdded;
    event Action<string>? AlarmOrErrorReceived;

    Task ConnectAsync(string port, int baudRate, CancellationToken ct = default);
    Task ConnectAsync(string port, int baudRate, GrblConnectionOptions? options, CancellationToken ct = default);
    void UpdateOptions(GrblConnectionOptions options);
    Task DisconnectAsync();

    Task SendRawCommandAsync(string cmd, CancellationToken ct = default);
    Task JogAsync(double dxMm, double dyMm, double feedMmPerMin, CancellationToken ct = default);
    Task HomeAsync(CancellationToken ct = default);
    Task HomeAndWaitAsync(CancellationToken ct = default);
    Task UnlockAsync(CancellationToken ct = default);
    Task SetOriginAsync(CancellationToken ct = default);
    Task GoToOriginAsync(CancellationToken ct = default);
    Task SendAirAssistMistOnAsync(CancellationToken ct = default);
    Task SendAirAssistFloodOnAsync(CancellationToken ct = default);
    Task SendAirAssistOffAsync(CancellationToken ct = default);
    Task SetFireLaserAsync(bool enable, double powerPercent, MachineProfile profile, CancellationToken ct = default);
    Task RunFrameAsync(IEnumerable<string> frameGcode, CancellationToken ct = default);

    void PauseJob();
    void ResumeJob();
    Task EmergencyStopAsync();

    Task StreamJobAsync(
        IReadOnlyList<string> rawLines,
        IProgress<JobProgress>? progress = null,
        CancellationToken externalCt = default);

    Task WaitForIdleAsync(CancellationToken ct = default);
}
