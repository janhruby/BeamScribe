namespace BeamScribe.Core.Webhooks;

public enum JobWebhookEvent
{
    JobStart,
    JobEnd,
    JobError,
    JobEStop
}

public static class JobWebhookEventExtensions
{
    public static string ToEventName(this JobWebhookEvent webhookEvent) => webhookEvent switch
    {
        JobWebhookEvent.JobStart => "job_start",
        JobWebhookEvent.JobEnd => "job_end",
        JobWebhookEvent.JobError => "job_error",
        JobWebhookEvent.JobEStop => "job_estop",
        _ => throw new ArgumentOutOfRangeException(nameof(webhookEvent), webhookEvent, "Unsupported job webhook event.")
    };
}

public sealed record JobWebhookPayload(
    string Event,
    DateTimeOffset TimestampUtc,
    string MachineName,
    string PortName,
    string OriginMode,
    int MoveCount,
    double EstimatedDurationSeconds,
    bool UsesNativeAirAssist,
    string? Reason = null);

public sealed record JobWebhookDispatchResult(
    bool Succeeded,
    int? StatusCode = null,
    string? ErrorMessage = null);
