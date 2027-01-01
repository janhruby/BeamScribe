using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BeamScribe.Core.Models;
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

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://169.254.0.1/hook/{event}")]
    [InlineData("https://[fe80::1]/hook/{event}")]
    [InlineData("http://[febf::1234]/hook")]
    [InlineData("http://0.0.0.0/hook")]
    [InlineData("http://0.1.2.3/hook")]
    [InlineData("http://[::]/hook")]
    [InlineData("http://[::ffff:169.254.169.254]/latest/meta-data/")]
    [InlineData("http://[::ffff:0.0.0.0]/hook")]
    public async Task BlockedLinkLocalAndMetadataUrls_AreRejectedByValidatorAndClient(string url)
    {
        Assert.False(MachineProfileLimits.TryValidateWebhookUrl(url, out string? errorMessage));
        Assert.False(string.IsNullOrWhiteSpace(errorMessage));

        Assert.Throws<ArgumentException>(() => HttpJobWebhookClient.ResolveEventUri(url, JobWebhookEvent.JobStart));

        bool handlerInvoked = false;
        using var handler = new StubHttpMessageHandler((_, _) =>
        {
            handlerInvoked = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var httpClient = new HttpClient(handler);
        var client = new HttpJobWebhookClient(httpClient);
        var payload = new JobWebhookPayload("job_start", DateTimeOffset.UtcNow, "M", "COM1", "AbsoluteCoords", 1, 1.0, false);

        var result = await client.SendAsync(url, JobWebhookEvent.JobStart, payload, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Null(result.StatusCode);
        Assert.False(handlerInvoked);
    }

    [Theory]
    [InlineData("http://192.168.1.50:8123/api/webhook/{event}")]
    [InlineData("http://10.0.0.5:8123/api/webhook/{event}")]
    [InlineData("http://172.16.0.10:8123/api/webhook/{event}")]
    [InlineData("http://127.0.0.1:8123/hook/{event}")]
    [InlineData("http://[::1]:8123/hook/{event}")]
    [InlineData("http://homeassistant.local:8123/api/webhook/{event}")]
    public void AllowedLanAndLoopbackUrls_PassValidatorAndResolveEventUri(string url)
    {
        Assert.True(MachineProfileLimits.TryValidateWebhookUrl(url, out string? errorMessage));
        Assert.Null(errorMessage);

        var uri = HttpJobWebhookClient.ResolveEventUri(url, JobWebhookEvent.JobStart);
        Assert.NotNull(uri);
    }

    [Theory]
    [InlineData(307, "Temporary Redirect")]
    [InlineData(308, "Permanent Redirect")]
    public async Task SendAsync_RefusesHttpRedirects_AndNeverContactsRedirectLocation(int statusCode, string reasonPhrase)
    {
        var ct = TestContext.Current.CancellationToken;
        using var redirectListener = new TcpListener(IPAddress.Loopback, 0);
        using var internalListener = new TcpListener(IPAddress.Loopback, 0);
        redirectListener.Start();
        internalListener.Start();

        int redirectPort = ((IPEndPoint)redirectListener.LocalEndpoint).Port;
        int internalPort = ((IPEndPoint)internalListener.LocalEndpoint).Port;
        int internalRequestCount = 0;

        using var serverCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var redirectServerTask = Task.Run(async () =>
        {
            using var tcpClient = await redirectListener.AcceptTcpClientAsync(serverCts.Token);
            using var stream = tcpClient.GetStream();
            byte[] buffer = new byte[4096];
            _ = await stream.ReadAsync(buffer, serverCts.Token);
            string response =
                $"HTTP/1.1 {statusCode} {reasonPhrase}\r\n" +
                $"Location: http://127.0.0.1:{internalPort}/internal-target\r\n" +
                "Content-Length: 0\r\n" +
                "Connection: close\r\n\r\n";
            byte[] responseBytes = Encoding.ASCII.GetBytes(response);
            await stream.WriteAsync(responseBytes, serverCts.Token);
            await stream.FlushAsync(serverCts.Token);
        }, ct);

        var internalServerTask = Task.Run(async () =>
        {
            try
            {
                using var tcpClient = await internalListener.AcceptTcpClientAsync(serverCts.Token);
                Interlocked.Increment(ref internalRequestCount);
            }
            catch (OperationCanceledException)
            {
            }
            catch (SocketException)
            {
            }
        }, ct);

        try
        {
            var payload = new JobWebhookPayload("job_start", DateTimeOffset.UtcNow, "Vevor 400x400", "COM3", "AbsoluteCoords", 10, 5.0, false);
            var client = new HttpJobWebhookClient();
            var result = await client.SendAsync(
                $"http://127.0.0.1:{redirectPort}/hook/{{event}}",
                JobWebhookEvent.JobStart,
                payload,
                TimeSpan.FromSeconds(5),
                ct);

            await redirectServerTask;

            Assert.False(result.Succeeded);
            Assert.Equal(statusCode, result.StatusCode);
            Assert.Equal(0, Volatile.Read(ref internalRequestCount));
        }
        finally
        {
            await serverCts.CancelAsync();
            redirectListener.Stop();
            internalListener.Stop();
            await internalServerTask;
        }
    }

    [Theory]
    [InlineData("169.254.169.254")]
    [InlineData("fe80::1")]
    [InlineData("0.0.0.0")]
    [InlineData("::ffff:169.254.169.254")]
    public async Task SendAsync_ConnectCallback_BlocksDnsResolvedLinkLocalAndMetadataAddresses(string resolvedIp)
    {
        IPAddress targetIp = IPAddress.Parse(resolvedIp);
        using var handler = HttpJobWebhookClient.CreateSocketsHttpHandler((_, _) => ValueTask.FromResult<IPAddress[]>([targetIp]));
        using var httpClient = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new HttpJobWebhookClient(httpClient);
        var payload = new JobWebhookPayload("job_start", DateTimeOffset.UtcNow, "M", "COM1", "AbsoluteCoords", 1, 1.0, false);

        var result = await client.SendAsync(
            "http://metadata.example.invalid/hook/{event}",
            JobWebhookEvent.JobStart,
            payload,
            TimeSpan.FromSeconds(5),
            TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Null(result.StatusCode);
        Assert.Contains("link-local", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }
}
