using System.Text;

namespace BeamScribe.Core.Models;

public static class WebhookUrlValidator
{
    public const int MinWebhookTimeoutSeconds = 1;
    public const int MaxWebhookTimeoutSeconds = 30;
    public const int DefaultWebhookTimeoutSeconds = 5;
    public const int MaxWebhookUrlLength = 2_048;

    public static int ClampWebhookTimeoutSeconds(int value) =>
        value <= 0 ? DefaultWebhookTimeoutSeconds : Math.Clamp(value, MinWebhookTimeoutSeconds, MaxWebhookTimeoutSeconds);

    public static string SanitizeWebhookUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(Math.Min(value.Length, MaxWebhookUrlLength));
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (!char.IsControl(c))
            {
                sb.Append(c);
            }

            if (sb.Length >= MaxWebhookUrlLength)
            {
                break;
            }
        }

        return sb.ToString().Trim();
    }

    public static bool TryValidateWebhookUrl(string? value, out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errorMessage = null;
            return true;
        }

        string trimmed = value.Trim();
        if (trimmed.Length > MaxWebhookUrlLength)
        {
            errorMessage = $"Webhook URL must be at most {MaxWebhookUrlLength} characters.";
            return false;
        }

        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                errorMessage = "Webhook URL cannot contain whitespace or control characters.";
                return false;
            }
        }

        string sample = trimmed.Replace("{event}", "job_start", StringComparison.OrdinalIgnoreCase);
        if (!Uri.TryCreate(sample, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            errorMessage = "Webhook URL must be an absolute http:// or https:// URL.";
            return false;
        }

        errorMessage = null;
        return true;
    }
}
