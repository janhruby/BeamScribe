using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Webhooks;

public sealed class HttpJobWebhookClient : IJobWebhookClient
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly HttpClient SharedHttpClient = CreateDefaultHttpClient();

    private readonly HttpClient _httpClient;

    public HttpJobWebhookClient()
        : this(SharedHttpClient)
    {
    }

    internal HttpJobWebhookClient(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
    }

    public static Uri ResolveEventUri(string urlTemplate, JobWebhookEvent webhookEvent)
    {
        if (string.IsNullOrWhiteSpace(urlTemplate))
        {
            throw new ArgumentException("Webhook URL cannot be empty.", nameof(urlTemplate));
        }

        string trimmed = urlTemplate.Trim();
        if (HasControlCharacters(trimmed))
        {
            throw new ArgumentException("Webhook URL cannot contain control characters.", nameof(urlTemplate));
        }

        string resolved = trimmed.Replace("{event}", webhookEvent.ToEventName(), StringComparison.OrdinalIgnoreCase);
        if (!Uri.TryCreate(resolved, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new ArgumentException("Webhook URL must be an absolute http:// or https:// URL.", nameof(urlTemplate));
        }

        if (WebhookUrlValidator.IsBlockedHost(uri))
        {
            throw new ArgumentException(WebhookUrlValidator.BlockedHostErrorMessage, nameof(urlTemplate));
        }

        return uri;
    }

    public async Task<JobWebhookDispatchResult> SendAsync(
        string urlTemplate,
        JobWebhookEvent webhookEvent,
        JobWebhookPayload payload,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);

        Uri uri;
        try
        {
            uri = ResolveEventUri(urlTemplate, webhookEvent);
        }
        catch (ArgumentException ex)
        {
            return new JobWebhookDispatchResult(false, ErrorMessage: ex.Message);
        }

        TimeSpan effectiveTimeout = timeout < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : timeout;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(effectiveTimeout);

        try
        {
            string json = JsonSerializer.Serialize(payload, SerializerOptions);
            using var request = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };

            using var response = await _httpClient.SendAsync(request, timeoutCts.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return new JobWebhookDispatchResult(true, (int)response.StatusCode);
            }

            string reason = $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}".Trim();
            return new JobWebhookDispatchResult(false, (int)response.StatusCode, reason);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new JobWebhookDispatchResult(false, null, $"Timed out after {effectiveTimeout.TotalSeconds:0.#} s.");
        }
        catch (HttpRequestException ex)
        {
            return new JobWebhookDispatchResult(false, (int?)ex.StatusCode, ex.Message);
        }
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var handler = CreateSocketsHttpHandler(static (host, ct) => new ValueTask<IPAddress[]>(Dns.GetHostAddressesAsync(host, ct)));
        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BeamScribe", "1.0"));
        return client;
    }

    internal static SocketsHttpHandler CreateSocketsHttpHandler(
        Func<string, CancellationToken, ValueTask<IPAddress[]>> resolveHostAddressesAsync) =>
        new()
        {
            AllowAutoRedirect = false,
            ConnectCallback = (context, ct) => ConnectWithAddressValidationAsync(context, resolveHostAddressesAsync, ct)
        };

    private static async ValueTask<Stream> ConnectWithAddressValidationAsync(
        SocketsHttpConnectionContext context,
        Func<string, CancellationToken, ValueTask<IPAddress[]>> resolveHostAddressesAsync,
        CancellationToken cancellationToken)
    {
        string host = context.DnsEndPoint.Host;
        int port = context.DnsEndPoint.Port;

        IPAddress[] addresses;
        if (IPAddress.TryParse(host, out IPAddress? literalAddress))
        {
            addresses = [literalAddress];
        }
        else
        {
            addresses = await resolveHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            if (addresses.Length == 0)
            {
                throw new HttpRequestException($"Could not resolve webhook host '{host}'.");
            }
        }

        foreach (IPAddress address in addresses)
        {
            if (WebhookUrlValidator.IsBlockedAddress(address))
            {
                throw new HttpRequestException(WebhookUrlValidator.BlockedHostErrorMessage);
            }
        }

        Exception? lastException = null;
        foreach (IPAddress address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true
            };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (OperationCanceledException)
            {
                socket.Dispose();
                throw;
            }
            catch (Exception ex) when (ex is SocketException)
            {
                socket.Dispose();
                lastException = ex;
            }
        }

        throw new HttpRequestException($"Failed to connect to webhook host '{host}'.", lastException);
    }

    private static bool HasControlCharacters(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            if (char.IsControl(value[i]))
            {
                return true;
            }
        }

        return false;
    }
}
