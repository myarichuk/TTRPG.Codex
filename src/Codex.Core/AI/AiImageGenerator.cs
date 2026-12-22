using System.ClientModel;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.AI;
using OpenAI;

namespace Codex.Core.AI;

/// <summary>One generated picture, ready to store as an attachment.</summary>
public sealed record GeneratedImage(byte[] Bytes, string ContentType);

/// <summary>A linked picture that is bigger than <see cref="AiImageGenerator.MaxImageBytes"/>.</summary>
public sealed class ImageTooLargeException() : InvalidOperationException("The image service sent a picture that is too large.");

/// <summary>How a link named in a provider's reply is fetched when the provider is one a player set up: a link back to the
/// provider's own scheme, host and port goes through <paramref name="Endpoint"/> (which must not follow redirects by
/// itself), and everything else through <paramref name="PublicOnly"/>. A null <paramref name="Endpoint"/> means no link is
/// trusted for being the provider's own.</summary>
public sealed record ImageLinkGuard(HttpClient PublicOnly, HttpClient? Endpoint);

/// <summary>The frame a picture is drawn for: a creature or entry (tall), a place (wide), or a character's avatar (square).</summary>
public enum ArtShape
{
    Tall,
    Wide,
    Square
}

/// <summary>An image model the settings page can set up with one click. <see cref="OpenRouterImages"/>
/// marks OpenRouter, whose image API is <c>POST /images</c> with an aspect ratio, rather than the
/// OpenAI-style <c>/images/generations</c>.</summary>
public sealed record AiImagePreset(string Kind, string Label, string DefaultEndpoint, string DefaultModel, bool RequiresKey, bool OpenRouterImages, string Hint);

/// <summary>
/// Text-to-image for art slots. Kept apart from the chat client on purpose: the best writing model
/// rarely draws, and the two speak different protocols. OpenAI and compatible servers use
/// <c>/images/generations</c>; OpenRouter has its own <c>/images</c> endpoint that serves every image model it lists.
/// </summary>
public static class AiImageGenerator
{
    /// <summary>The largest picture read from a provider: the media store's own limit (<c>RavenMediaStore.MaxBytes</c>).</summary>
    public const int MaxImageBytes = 6 * 1024 * 1024;

    // One picture is asked for; this much room is left for a server that sends several anyway.
    private const int MaxImagesPerReply = 4;

    /// <summary>The largest reply to a drawing request: its pictures in base64 (4 characters for 3 bytes) and 1 MB for the
    /// JSON around them, 33 MB in all.</summary>
    public const int MaxReplyBytes = MaxImageBytes / 3 * 4 * MaxImagesPerReply + 1024 * 1024;

    // Only the first lines of an error are ever shown.
    private const int MaxErrorBytes = 64 * 1024;

    public static readonly IReadOnlyList<AiImagePreset> Presets = new[]
    {
        new AiImagePreset("openai", "OpenAI Images", AIClientFactory.OpenAIEndpoint, "gpt-image-2.5-flare", true, false, "OpenAI's image models (gpt-image-2.5, gpt-image-2.6) with your own key."),
        new AiImagePreset("openrouter", "OpenRouter", AIClientFactory.OpenRouterEndpoint, "google/gemini-2.5-flash-image", true, true, "Any image model OpenRouter lists, e.g. google/gemini-2.5-flash-image or qwen/qwen-image-2.1-turbo. Uses your OpenRouter key."),
        new AiImagePreset("custom", "Custom (OpenAI images API)", string.Empty, string.Empty, false, false, "Any server that implements /v1/images/generations, such as LocalAI or a ComfyUI bridge.")
    };

    public static AiImagePreset? Preset(string? kind) =>
        Presets.FirstOrDefault(p => string.Equals(p.Kind, kind, StringComparison.OrdinalIgnoreCase));

    /// <summary>Null when the configuration is missing an endpoint, a model or a required key.</summary>
    public static string? Problem(AIConfiguration config)
    {
        var preset = Preset(config.Provider);
        var endpoint = Endpoint(config);
        if (string.IsNullOrWhiteSpace(config.ModelId)) return "The image provider needs a model.";
        if (endpoint == null) return "The image provider needs a full base URL.";
        if (preset is { RequiresKey: true } && string.IsNullOrWhiteSpace(config.ApiKey)) return "The image provider needs an API key.";
        return null;
    }

    public static async Task<GeneratedImage> GenerateAsync(AIConfiguration config, string prompt, ArtShape shape, HttpClient http, CancellationToken ct = default, ImageLinkGuard? links = null)
    {
        if (Problem(config) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        var endpoint = Endpoint(config)!;
        var key = string.IsNullOrWhiteSpace(config.ApiKey) ? "none" : config.ApiKey.Trim();
        var guard = new AiKeyGuard(config);
        try
        {
            return IsOpenRouter(config.Provider, endpoint)
                ? await ViaOpenRouterAsync(endpoint, key, config.ModelId!.Trim(), prompt, shape, http, guard, ct)
                : await ViaImagesApiAsync(endpoint, key, config.ModelId!.Trim(), prompt, shape, http, links, ct);
        }
        catch (Exception ex) when (guard.Leaks(ex))
        {
            throw guard.Safe(ex);
        }
    }

    /// <summary>OpenRouter by preset, or by address: a model saved under another service but pointed at openrouter.ai
    /// would otherwise call <c>/images/generations</c>, which OpenRouter answers with a bare 404.</summary>
    public static bool IsOpenRouter(string? kind, Uri endpoint) =>
        Preset(kind)?.OpenRouterImages == true
        || endpoint.Host.Equals("openrouter.ai", StringComparison.OrdinalIgnoreCase)
        || endpoint.Host.EndsWith(".openrouter.ai", StringComparison.OrdinalIgnoreCase);

    private static Uri? Endpoint(AIConfiguration config)
    {
        var raw = string.IsNullOrWhiteSpace(config.Endpoint) ? Preset(config.Provider)?.DefaultEndpoint : config.Endpoint.Trim();
        return Uri.TryCreate(raw, UriKind.Absolute, out var uri) ? uri : null;
    }

#pragma warning disable MEAI001 // IImageGenerator is marked experimental; it is the adapter the OpenAI package ships.
    private static async Task<GeneratedImage> ViaImagesApiAsync(Uri endpoint, string key, string model, string prompt, ArtShape shape, HttpClient http, ImageLinkGuard? links, CancellationToken ct)
    {
        // The SDK reads a whole reply into memory, so it is given a client that stops at the limit. Its requests are timed by ct.
        using var capped = new HttpClient(new CappedReplies(http)) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        var client = new OpenAIClient(new ApiKeyCredential(key), new OpenAIClientOptions { Endpoint = endpoint, Transport = new System.ClientModel.Primitives.HttpClientPipelineTransport(capped) });
        var generator = client.GetImageClient(model).AsIImageGenerator();
        // No response format: gpt-image models reject it and always return base64; dall-e models
        // return a URL, which is downloaded below. Sizes differ per family; others get their default.
        var response = await generator.GenerateImagesAsync(prompt, new ImageGenerationOptions
        {
            Count = 1,
            ImageSize = SizeFor(model, shape)
        }, ct);

        foreach (var content in response.Contents)
        {
            switch (content)
            {
                case DataContent data when data.Data.Length > 0:
                    return Picture(data.Data.ToArray());
                case UriContent link:
                    return await DownloadAsync(link.Uri, endpoint, http, links, ct);
            }
        }

        throw new InvalidOperationException("The image model returned no picture.");
    }
#pragma warning restore MEAI001

    /// <summary>A size of the right shape that the model family accepts, or null to let the server choose.</summary>
    public static System.Drawing.Size? SizeFor(string model, ArtShape shape)
    {
        if (model.StartsWith("gpt-image", StringComparison.OrdinalIgnoreCase))
        {
            return shape switch
            {
                ArtShape.Wide => new System.Drawing.Size(1536, 1024),
                ArtShape.Square => new System.Drawing.Size(1024, 1024),
                _ => new System.Drawing.Size(1024, 1536)
            };
        }

        if (model.StartsWith("dall-e-3", StringComparison.OrdinalIgnoreCase))
        {
            return shape switch
            {
                ArtShape.Wide => new System.Drawing.Size(1792, 1024),
                ArtShape.Square => new System.Drawing.Size(1024, 1024),
                _ => new System.Drawing.Size(1024, 1792)
            };
        }

        return null;
    }

    /// <summary>OpenRouter's aspect ratio for a shape; every image model it lists takes these three.</summary>
    public static string AspectRatio(ArtShape shape) => shape switch
    {
        ArtShape.Wide => "3:2",
        ArtShape.Square => "1:1",
        _ => "2:3"
    };

    private static async Task<GeneratedImage> ViaOpenRouterAsync(Uri endpoint, string key, string model, string prompt, ArtShape shape, HttpClient http, AiKeyGuard guard, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, OpenRouterImagesUri(endpoint));
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        request.Headers.TryAddWithoutValidation("HTTP-Referer", "https://github.com/myarichuk/TTRPG.Codex");
        request.Headers.TryAddWithoutValidation("X-Title", "TTRPG.Codex");
        request.Content = JsonContent.Create(new { model, prompt, aspect_ratio = AspectRatio(shape) });

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        var body = System.Text.Encoding.UTF8.GetString(await ReadReplyAsync(response, ct));
        if (!response.IsSuccessStatusCode)
        {
            // The status rides along inside, so AiFailure can tell a refused key or spent credit from any other failure.
            var message = $"The image service answered {(int)response.StatusCode}: {ErrorMessage(body, guard.Clean)}";
            throw new InvalidOperationException(message, new HttpRequestException(message, null, response.StatusCode));
        }

        return ParseImagesResponse(body) ?? throw new InvalidOperationException("The image model returned no picture.");
    }

    /// <summary><c>{base}/images</c>. A base URL that already names an endpoint (OpenRouter's own error message
    /// suggests <c>/api/v1/images</c>) is cut back to the API root first, so it doesn't become <c>/images/images</c>.</summary>
    public static Uri OpenRouterImagesUri(Uri endpoint)
    {
        var root = endpoint.ToString().TrimEnd('/');
        foreach (var suffix in new[] { "/images/generations", "/chat/completions", "/images" })
        {
            if (root.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                root = root[..^suffix.Length];
                break;
            }
        }

        return new Uri(root + "/images");
    }

    /// <summary>The first picture in an OpenRouter <c>/images</c> reply: <c>data[0].b64_json</c>, typed by its bytes,
    /// whatever its <c>media_type</c> claims. Null when there is none.</summary>
    public static GeneratedImage? ParseImagesResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in data.EnumerateArray())
        {
            if (!item.TryGetProperty("b64_json", out var b64) || b64.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(b64.GetString())) continue;
            return Picture(Convert.FromBase64String(b64.GetString()!));
        }

        return null;
    }

    /// <summary>The <c>error.message</c> of a JSON error reply, so the user reads the reason rather than the raw body.</summary>
    public static string ErrorMessage(string body) => ErrorMessage(body, t => t);

    // Cleaned before it is cut short: a key cut in half would no longer be found.
    private static string ErrorMessage(string body, Func<string, string> clean)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
                && error.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
            {
                return Trim(clean(message.GetString()!));
            }
        }
        catch (JsonException)
        {
        }

        return Trim(clean(body));
    }

    /// <summary>The real image type from the first bytes, so a mislabelled reply still lands as an allowed type.</summary>
    public static string? SniffContentType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return "image/png";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return "image/jpeg";
        if (bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        if (bytes.Length >= 4 && bytes[..4].SequenceEqual("GIF8"u8)) return "image/gif";
        if (IsAvif(bytes)) return "image/avif";
        return null;
    }

    // An ISO media file whose "ftyp" box names AVIF, as its major brand or among the compatible ones.
    private static bool IsAvif(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12 || !bytes[4..8].SequenceEqual("ftyp"u8)) return false;
        var end = (int)Math.Min(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes), (uint)bytes.Length);
        for (var at = 8; at + 4 <= end; at += 4)
        {
            // Offset 12 is the minor version, not a brand.
            if (at != 12 && (bytes.Slice(at, 4).SequenceEqual("avif"u8) || bytes.Slice(at, 4).SequenceEqual("avis"u8))) return true;
        }

        return false;
    }

    // Only bytes that really are a picture are handed on to be stored and served: a label alone would let any reply through.
    private static GeneratedImage Picture(byte[] bytes) =>
        new(bytes, SniffContentType(bytes) ?? throw new InvalidOperationException("The image service sent something that is not a picture."));

    private const int MaxRedirects = 5;

    private static async Task<GeneratedImage> DownloadAsync(Uri uri, Uri endpoint, HttpClient http, ImageLinkGuard? links, CancellationToken ct)
    {
        for (var hop = 0; ; hop++)
        {
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            {
                throw new InvalidOperationException("The image service sent a link that is not a web address.");
            }

            var own = links?.Endpoint != null && Uri.Compare(uri, endpoint, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
            var client = links == null ? http : own ? links.Endpoint! : links.PublicOnly;
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);

            // The provider's own client does not follow redirects: each hop is judged by the same rule as the first link.
            if (own && (int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } next && hop < MaxRedirects)
            {
                uri = new Uri(uri, next);
                continue;
            }

            response.EnsureSuccessStatusCode();
            return Picture(await ReadCappedAsync(response.Content, MaxImageBytes, ct) ?? throw new ImageTooLargeException());
        }
    }

    // A drawing reply or its error: an error is cut short, so that its status still gets through; a reply over the limit fails.
    private static async Task<byte[]> ReadReplyAsync(HttpResponseMessage response, CancellationToken ct) =>
        response.IsSuccessStatusCode
            ? await ReadCappedAsync(response.Content, MaxReplyBytes, ct) ?? throw new InvalidOperationException("The image service sent a reply that is too large.")
            : await ReadCappedAsync(response.Content, MaxErrorBytes, ct, cut: true) ?? [];

    // Counted while reading, whatever length the server declares. Null past the limit, or with cut, the first bytes up to it.
    private static async Task<byte[]?> ReadCappedAsync(HttpContent content, int limit, CancellationToken ct, bool cut = false)
    {
        if (!cut && content.Headers.ContentLength > limit) return null;
        await using var stream = await content.ReadAsStreamAsync(ct);
        using var read = new MemoryStream();
        var buffer = new byte[81920];
        int count;
        while ((count = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (read.Length + count > limit)
            {
                if (!cut) return null;
                read.Write(buffer, 0, limit - (int)read.Length);
                break;
            }

            read.Write(buffer, 0, count);
        }

        return read.ToArray();
    }

    // Sends a copy of the SDK's request through the caller's client, taking headers first so the body is read under the limit.
    private sealed class CappedReplies(HttpClient inner) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var copy = new HttpRequestMessage(request.Method, request.RequestUri) { Content = request.Content, Version = request.Version };
            foreach (var header in request.Headers) copy.Headers.TryAddWithoutValidation(header.Key, header.Value);

            using var response = await inner.SendAsync(copy, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var reply = new HttpResponseMessage(response.StatusCode)
            {
                ReasonPhrase = response.ReasonPhrase,
                RequestMessage = request,
                Content = new ByteArrayContent(await ReadReplyAsync(response, cancellationToken))
            };
            foreach (var header in response.Headers) reply.Headers.TryAddWithoutValidation(header.Key, header.Value);
            if (response.Content.Headers.ContentType is { } type) reply.Content.Headers.ContentType = type;
            return reply;
        }
    }

    private static string Trim(string text) => text.Length > 200 ? text[..200] + "…" : text;
}
