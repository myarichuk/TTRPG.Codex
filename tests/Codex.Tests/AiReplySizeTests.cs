using System.Net;
using System.Runtime.CompilerServices;
using Codex.Core.AI;
using Codex.Persistence;
using Codex.Web.Services;
using Microsoft.Extensions.AI;

namespace Codex.Tests;

/// <summary>A provider is whatever address a player typed in, so its reply may never end. Reading it stops near the limit
/// and the call fails, instead of the whole body filling this server's memory first.</summary>
public class AiReplySizeTests
{
    private const long Spare = 256 * 1024;

    // Zeros for ever, as far as the reader can tell; it gives up after 200 MB so that an unfixed reader fails, not the machine.
    private sealed class Endless : Stream
    {
        public long Served { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Served > 200 * 1024 * 1024) return 0;
            Array.Clear(buffer, offset, count);
            Served += count;
            return count;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
    }

    private static HttpResponseMessage Unending(Endless stream, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StreamContent(stream) };

    private static AIConfiguration Config(string provider) => new() { Provider = provider, Endpoint = provider == "openrouter" ? null : "https://images.example.test/v1", ModelId = "m", ApiKey = "k" };

    private static Task<GeneratedImage> Draw(string provider, Func<HttpRequestMessage, HttpResponseMessage> answer) =>
        AiImageGenerator.GenerateAsync(Config(provider), "a toad", ArtShape.Square, new HttpClient(new Handler(answer)));

    [Theory]
    [InlineData("openrouter")]
    [InlineData("custom")]
    public async Task A_reply_that_never_ends_is_dropped_at_the_limit(string provider)
    {
        var body = new Endless();

        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Draw(provider, _ => Unending(body)));

        Assert.InRange(body.Served, 1, AiImageGenerator.MaxReplyBytes + Spare);
    }

    [Theory]
    [InlineData("openrouter", HttpStatusCode.BadRequest)]
    [InlineData("custom", HttpStatusCode.BadRequest)]
    public async Task An_error_that_never_ends_is_cut_short_and_still_says_its_status(string provider, HttpStatusCode status)
    {
        var body = new Endless();

        var error = await Assert.ThrowsAnyAsync<Exception>(() => Draw(provider, _ => Unending(body, status)));

        Assert.Equal(400, AiFailure.StatusOf(error));
        Assert.InRange(body.Served, 1, Spare);
    }

    [Fact]
    public async Task A_linked_picture_that_never_ends_is_dropped_at_the_picture_limit()
    {
        var body = new Endless();

        await Assert.ThrowsAsync<ImageTooLargeException>(() => Draw("custom", request => request.Method == HttpMethod.Post
            ? new HttpResponseMessage { Content = new StringContent("""{"created":1,"data":[{"url":"https://images.example.test/1.png"}]}""") }
            : Unending(body)));

        Assert.InRange(body.Served, 0, AiImageGenerator.MaxImageBytes + Spare);
    }

    [Fact]
    public void The_generator_takes_no_picture_the_store_would_refuse() =>
        Assert.True(AiImageGenerator.MaxImageBytes <= RavenMediaStore.MaxBytes);

    // Streams the same piece until told it has had enough, which an unfixed chat never does before the piece count runs out.
    private sealed class Chatterbox(string piece, int pieces) : IChatClient
    {
        public int Sent { get; private set; }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            while (Sent < pieces)
            {
                Sent++;
                yield return new ChatResponseUpdate(ChatRole.Assistant, piece);
            }
        }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    [Theory]
    [InlineData(10_000, 2_000)] // long pieces
    [InlineData(0, 600_000)] // pieces with nothing in them
    public async Task A_chat_reply_that_never_ends_fails_the_turn_and_is_forgotten(int length, int pieces)
    {
        var model = new Chatterbox(new string('a', length), pieces);
        var saving = WorldBuilderTests.ServiceWithPages(Array.Empty<WikiPageDocument>());
        var chat = new WorldChat(saving.Service, () => Task.FromResult<IChatClient>(model), WorldBuilderTests.Campaign, WorldBuilderTests.Dm);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => chat.SendAsync("Hello", null, CancellationToken.None));

        Assert.Contains("too long", error.Message);
        Assert.True(model.Sent < pieces);
        Assert.Empty(chat.Document.Lines);
    }
}
