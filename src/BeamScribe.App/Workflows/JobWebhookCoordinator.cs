using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using BeamScribe.Core.Webhooks;

namespace BeamScribe.App.Workflows;

public sealed class JobWebhookCoordinator : IJobWebhookCoordinator
{
    private readonly IJobWebhookClient _webhookClient;

    public JobWebhookCoordinator(IJobWebhookClient webhookClient)
    {
        ArgumentNullException.ThrowIfNull(webhookClient);
        _webhookClient = webhookClient;
    }

    public async Task<bool> TrySendStartAsync(
        MachineProfile machine,
        string portName,
        OriginMode originMode,
        ToolpathJob job,
        bool usesNativeAirAssist,
        TimeSpan timeout,
        Action<string> appendConsole,
        Action flushConsole,
        Action<string> showError,
        CancellationToken cancellationToken)
    {
        if (!machine.EnableJobWebhooks)
        {
            return true;
        }

        string webhookUrl = machine.JobWebhookUrl;
        if (string.IsNullOrWhiteSpace(webhookUrl))
        {
            if (machine.AbortJobOnStartWebhookFailure)
            {
                appendConsole("[ERROR] Start webhook aborted job: Webhook URL is empty.");
                flushConsole();
                showError("Job lifecycle webhooks are enabled, but the Webhook URL is empty. Configure a valid URL in Machine Settings or disable webhooks.");
                return false;
            }

            appendConsole("[WARN] Job lifecycle webhooks are enabled, but the Webhook URL is empty (continuing).");
            return true;
        }

        var payload = BuildPayload(JobWebhookEvent.JobStart, machine.Name, portName, originMode, job, usesNativeAirAssist, reason: null);
        var result = await _webhookClient.SendAsync(webhookUrl, JobWebhookEvent.JobStart, payload, timeout, cancellationToken);
        if (result.Succeeded)
        {
            appendConsole($"[WEBHOOK] job_start delivered (HTTP {result.StatusCode}).");
            return true;
        }

        if (machine.AbortJobOnStartWebhookFailure)
        {
            string msg = result.ErrorMessage ?? "Unknown webhook error.";
            appendConsole($"[ERROR] Start webhook failed (job aborted): {msg}");
            flushConsole();
            showError($"Start webhook failed, so the job was not started:\n{msg}");
            return false;
        }

        appendConsole($"[WARN] Start webhook failed (continuing): {result.ErrorMessage}");
        return true;
    }

    public async Task SendTerminalAsync(
        MachineProfile machine,
        JobWebhookEvent webhookEvent,
        string portName,
        OriginMode originMode,
        ToolpathJob job,
        bool usesNativeAirAssist,
        TimeSpan timeout,
        string? reason,
        Action<string> appendConsole)
    {
        if (!machine.EnableJobWebhooks || string.IsNullOrWhiteSpace(machine.JobWebhookUrl))
        {
            return;
        }

        try
        {
            var payload = BuildPayload(webhookEvent, machine.Name, portName, originMode, job, usesNativeAirAssist, reason);
            var result = await _webhookClient.SendAsync(machine.JobWebhookUrl, webhookEvent, payload, timeout, CancellationToken.None);
            if (result.Succeeded)
            {
                appendConsole($"[WEBHOOK] {webhookEvent.ToEventName()} delivered (HTTP {result.StatusCode}).");
            }
            else
            {
                appendConsole($"[WARN] {webhookEvent.ToEventName()} webhook failed: {result.ErrorMessage}");
            }
        }
        catch (Exception ex)
        {
            appendConsole($"[WARN] {webhookEvent.ToEventName()} webhook failed: {ex.Message}");
        }
    }

    private static JobWebhookPayload BuildPayload(
        JobWebhookEvent webhookEvent,
        string machineName,
        string portName,
        OriginMode originMode,
        ToolpathJob job,
        bool usesNativeAirAssist,
        string? reason) => new(
        Event: webhookEvent.ToEventName(),
        TimestampUtc: DateTimeOffset.UtcNow,
        MachineName: machineName,
        PortName: portName,
        OriginMode: originMode.ToString(),
        MoveCount: job.Moves.Count,
        EstimatedDurationSeconds: Math.Round(job.EstimatedDuration.TotalSeconds, 1),
        UsesNativeAirAssist: usesNativeAirAssist,
        Reason: reason);
}
