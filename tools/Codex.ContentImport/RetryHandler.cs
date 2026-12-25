using System.Net;

namespace Codex.ContentImport;

/// <summary>
/// Asks again when a host is busy (429 or a 5xx) or the connection fails, up to three more times. A pack check in CI downloads about 25 files,
/// and one 503 from the host's cache failed the whole run. Any other answer, and the last one, goes to the caller as it is.
/// </summary>
public sealed class RetryHandler(HttpMessageHandler inner, TimeSpan? firstWait = null) : DelegatingHandler(inner)
{
    private const int Retries = 3;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var wait = firstWait ?? TimeSpan.FromSeconds(2);
        for (var attempt = 0; ; attempt++, wait *= 2)
        {
            try
            {
                var response = await base.SendAsync(request, cancellationToken);
                if (attempt == Retries || (response.StatusCode != HttpStatusCode.TooManyRequests && (int)response.StatusCode < 500))
                {
                    return response;
                }

                response.Dispose();
            }
            catch (HttpRequestException) when (attempt < Retries)
            {
                // Waits and asks again below.
            }

            await Task.Delay(wait, cancellationToken);
        }
    }
}
