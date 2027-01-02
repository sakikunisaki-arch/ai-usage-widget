using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AIUsageWidget.Core.Models;

namespace AIUsageWidget.Win.Services;

public interface IUsageProvider
{
    ServiceId ServiceId { get; }
    Task<ServiceUsage> FetchUsageAsync(CancellationToken cancellationToken = default);
}

public static class ProviderHttp
{
    public static HttpClient Client { get; } = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            UseCookies = false
        };
        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
    }

    public static int? ParseRetryAfter(HttpResponseMessage response)
    {
        if (response is null)
        {
            return null;
        }

        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter != null)
        {
            if (retryAfter.Delta.HasValue)
            {
                int seconds = (int)Math.Ceiling(retryAfter.Delta.Value.TotalSeconds);
                return seconds > 0 ? seconds : null;
            }

            if (retryAfter.Date.HasValue)
            {
                int seconds = (int)Math.Ceiling((retryAfter.Date.Value - DateTimeOffset.UtcNow).TotalSeconds);
                return seconds > 0 ? seconds : null;
            }
        }

        if (response.Headers.TryGetValues("Retry-After", out var values))
        {
            var raw = values.FirstOrDefault()?.Trim();
            if (!string.IsNullOrEmpty(raw) && int.TryParse(raw, out int parsed) && parsed > 0)
            {
                return parsed;
            }
        }

        return null;
    }
}
