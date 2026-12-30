using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using BeamScribe.Core.Webhooks;

namespace BeamScribe.App.Workflows;

public interface IJobWebhookCoordinator
{
    Task<bool> TrySendStartAsync(
        MachineProfile machine,
        string portName,
        OriginMode originMode,
        ToolpathJob job,
        bool usesNativeAirAssist,
        TimeSpan timeout,
        Action<string> appendConsole,
        Action flushConsole,
        Action<string> showError,
        CancellationToken cancellationToken);

    Task SendTerminalAsync(
        MachineProfile machine,
        JobWebhookEvent webhookEvent,
        string portName,
        OriginMode originMode,
        ToolpathJob job,
        bool usesNativeAirAssist,
        TimeSpan timeout,
        string? reason,
        Action<string> appendConsole);
}
