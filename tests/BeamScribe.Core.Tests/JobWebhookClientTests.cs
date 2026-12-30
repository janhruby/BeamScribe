using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using BeamScribe.Core.Webhooks;

namespace BeamScribe.Core.Tests;

public class JobWebhookClientTests
{
    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }

    [Theory]
    [InlineData(JobWebhookEvent.JobStart, "job_start")]
    [InlineData(JobWebhookEvent.JobEnd, "job_end")]
    [InlineData(JobWebhookEvent.JobError, "job_error")]
    [InlineData(JobWebhookEvent.JobEStop, "job_estop")]
    public void ResolveEventUri_ReplacesEventPlaceholderCaseInsensitively(JobWebhookEvent webhookEvent, string expectedName)
    {
        var uri = HttpJobWebhookClient.ResolveEventUri("http://homeassistant.local:8123/api/webhook/laser_{EVENT}", webhookEvent);
        Assert.Equal($"http://homeassistant.local:8123/api/webhook/laser_{expectedName}", uri.ToString());
    }

    [Fact]
    public void ResolveEventUri_SupportsPlainHttpsUrlAndRejectsInvalidUrls()
    {
        var uri = HttpJobWebhookClient.ResolveEventUri("  https://ha.example/api/webhook/id  ", JobWebhookEvent.JobStart);
        Assert.Equal("https://ha.example/api/webhook/id", uri.ToString());

        Assert.Throws<ArgumentException>(() => HttpJobWebhookClient.ResolveEventUri("", JobWebhookEvent.JobStart));
        Assert.Throws<ArgumentException>(() => HttpJobWebhookClient.ResolveEventUri("ftp://ha.example/hook", JobWebhookEvent.JobStart));
        Assert.Throws<ArgumentException>(() => HttpJobWebhookClient.ResolveEventUri("http://ha.example/hook\nline", JobWebhookEvent.JobStart));
        Assert.Throws<ArgumentException>(() => HttpJobWebhookClient.ResolveEventUri("not-a-url", JobWebhookEvent.JobStart));
    }

    [Fact]
    public async Task SendAsync_PostsCamelCaseJsonPayloadAndReportsSuccess()
    {
        HttpMethod? capturedMethod = null;
        Uri? capturedUri = null;
        string? capturedMediaType = null;
        string? capturedBody = null;

        using var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedMethod = req.Method;
            capturedUri = req.RequestUri;
            capturedMediaType = req.Content?.Headers.ContentType?.MediaType;
            capturedBody = req.Content is null ? null : await req.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var httpClient = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new HttpJobWebhookClient(httpClient);

        var payload = new JobWebhookPayload(
            Event: JobWebhookEvent.JobStart.ToEventName(),
            TimestampUtc: new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero),
            MachineName: "Vevor 400x400",
            PortName: "COM3",
            OriginMode: "AbsoluteCoords",
            MoveCount: 42,
            EstimatedDurationSeconds: 18.5,
            UsesNativeAirAssist: true,
            Reason: null);

        var result = await client.SendAsync("http://homeassistant.local:8123/api/webhook/beam_{event}", JobWebhookEvent.JobStart, payload, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(200, result.StatusCode);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(HttpMethod.Post, capturedMethod);
        Assert.Equal("http://homeassistant.local:8123/api/webhook/beam_job_start", capturedUri?.ToString());
        Assert.Equal("application/json", capturedMediaType);
        Assert.NotNull(capturedBody);

        using var json = JsonDocument.Parse(capturedBody);
        var root = json.RootElement;
        Assert.Equal("job_start", root.GetProperty("event").GetString());
        Assert.Equal("Vevor 400x400", root.GetProperty("machineName").GetString());
        Assert.Equal("COM3", root.GetProperty("portName").GetString());
        Assert.Equal("AbsoluteCoords", root.GetProperty("originMode").GetString());
        Assert.Equal(42, root.GetProperty("moveCount").GetInt32());
        Assert.Equal(18.5, root.GetProperty("estimatedDurationSeconds").GetDouble());
        Assert.True(root.GetProperty("usesNativeAirAssist").GetBoolean());
    }

    [Fact]
    public async Task SendAsync_HandlesHttpErrorsInvalidUrlsNetworkExceptionsAndTimeouts()
    {
        var payload = new JobWebhookPayload("job_end", DateTimeOffset.UtcNow, "M", "COM1", "AbsoluteCoords", 1, 1.0, false);

        using (var errorHandler = new StubHttpMessageHandler((_, _) =>
                   Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError) { ReasonPhrase = "Boom" })))
        using (var httpClient = new HttpClient(errorHandler))
        {
            var client = new HttpJobWebhookClient(httpClient);
            var result = await client.SendAsync("http://localhost/hook", JobWebhookEvent.JobEnd, payload, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(result.Succeeded);
            Assert.Equal(500, result.StatusCode);
            Assert.Contains("500", result.ErrorMessage);

            var badUrlResult = await client.SendAsync("invalid-url", JobWebhookEvent.JobEnd, payload, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(badUrlResult.Succeeded);
            Assert.Null(badUrlResult.StatusCode);
            Assert.NotNull(badUrlResult.ErrorMessage);
        }

        using (var netHandler = new StubHttpMessageHandler((_, _) =>
                   throw new HttpRequestException("Connection refused")))
        using (var httpClient = new HttpClient(netHandler))
        {
            var client = new HttpJobWebhookClient(httpClient);
            var result = await client.SendAsync("http://localhost/hook", JobWebhookEvent.JobError, payload, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(result.Succeeded);
            Assert.Contains("Connection refused", result.ErrorMessage);
        }

        using (var slowHandler = new StubHttpMessageHandler(async (_, ct) =>
               {
                   await Task.Delay(TimeSpan.FromSeconds(10), ct);
                   return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok", Encoding.UTF8) };
               }))
        using (var httpClient = new HttpClient(slowHandler) { Timeout = Timeout.InfiniteTimeSpan })
        {
            var client = new HttpJobWebhookClient(httpClient);
            var result = await client.SendAsync("http://localhost/hook", JobWebhookEvent.JobStart, payload, TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
            Assert.False(result.Succeeded);
            Assert.Contains("Timed out", result.ErrorMessage);

            using var externalCts = new CancellationTokenSource();
            externalCts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                client.SendAsync("http://localhost/hook", JobWebhookEvent.JobStart, payload, TimeSpan.FromSeconds(5), externalCts.Token));
        }
    }
}
