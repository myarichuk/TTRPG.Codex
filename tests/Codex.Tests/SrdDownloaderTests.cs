using System.Net;
using Codex.ContentImport;

namespace Codex.Tests;

/// <summary>A source file silently left out is a section silently missing from the regenerated pack, so only a file
/// the upstream does not have may be passed over.</summary>
public sealed class SrdDownloaderTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "codex-srd-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    private sealed class Upstream(Func<string, HttpStatusCode> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(answer(request.RequestUri!.AbsoluteUri)) { Content = new StringContent("[]") });
    }

    private Task Download(string file, HttpStatusCode status) =>
        SrdDownloader.DownloadAsync(folder, "2024", TextWriter.Null, new Upstream(url => url.EndsWith($"5e-SRD-{file}.json", StringComparison.Ordinal) ? status : HttpStatusCode.OK), TimeSpan.Zero);

    [Fact]
    public async Task A_busy_host_is_asked_again()
    {
        var asked = 0;
        var upstream = new Upstream(url => url.EndsWith("5e-SRD-Alignments.json", StringComparison.Ordinal) && ++asked < 3 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);

        await SrdDownloader.DownloadAsync(folder, "2024", TextWriter.Null, upstream, TimeSpan.Zero);

        Assert.Equal(3, asked);
        Assert.True(File.Exists(Path.Combine(folder, "5e-SRD-Alignments.json")));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_failed_download_stops_the_import(HttpStatusCode status)
    {
        await Assert.ThrowsAsync<HttpRequestException>(() => Download("Equipment", status));
    }

    [Fact]
    public async Task A_file_the_upstream_does_not_have_is_skipped_and_an_earlier_copy_is_not_used()
    {
        Directory.CreateDirectory(folder);
        var stale = Path.Combine(folder, "5e-SRD-Monsters.json");
        File.WriteAllText(stale, "[\"from another commit\"]");

        await Download("Monsters", HttpStatusCode.NotFound);

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(Path.Combine(folder, "5e-SRD-Spells.json")));
    }
}
