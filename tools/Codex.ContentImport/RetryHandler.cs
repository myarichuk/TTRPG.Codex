using System.Net;

namespace Codex.ContentImport;

/// <summary>
/// Asks again when a host is busy (429 or a 5xx) or the connection fails, up to eight more times. A pack check in CI downloads about 25 files
/// from a host that at times turns away a good part of its requests, and one 503 failed the whole run. Any other answer, and the last one, goes to the caller as it is.
/// </summary>
public sealed class RetryHandler(HttpMessageHandler inner, TimeSpan? firstWait = null) : DelegatingHandler(inner)
{
    // With the waits (2, 4, then 8 seconds each) under a minute in all: HttpClient gives up on a request, tries included, after 100 seconds.
    private const int Retries = 8;
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(8);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var wait = firstWait ?? TimeSpan.FromSeconds(2);
        for (var attempt = 0; ; attempt++)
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
            wait = wait * 2 < LongestWait ? wait * 2 : LongestWait;
        }
    }
}
