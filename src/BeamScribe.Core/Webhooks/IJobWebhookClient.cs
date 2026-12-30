namespace BeamScribe.Core.Webhooks;

public interface IJobWebhookClient
{
    Task<JobWebhookDispatchResult> SendAsync(
        string urlTemplate,
        JobWebhookEvent webhookEvent,
        JobWebhookPayload payload,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
