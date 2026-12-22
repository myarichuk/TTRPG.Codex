using Codex.Core.AI;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Codex.Tests;

/// <summary>A player may point their picture model at their own machine, so whatever it answers is theirs to write: a link in
/// it must not make this server fetch something for them that they could not reach themselves (the database listens on
/// loopback), and what comes back must be a picture before it is kept.</summary>
public class AiImageLinkTests
{
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2 };
    private static readonly byte[] Secret = """{"Results":[{"PasswordHash":"abc"}]}"""u8.ToArray();

    private static AiProviderService Service(UserDocument user)
    {
        var users = Substitute.For<IUserRepository>();
        users.GetUserByIdAsync("users/1").Returns(user);
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient());
        var configuration = new ConfigurationBuilder().Build();
        return new AiProviderService(new EphemeralDataProtectionProvider(), users, new AIConfiguration(), new AIImageConfiguration(), factory,
            NullLogger<AiProviderService>.Instance, configuration, new ServerAiUsage(configuration, NullLogger<ServerAiUsage>.Instance));
    }

    private static UserDocument User(string endpoint, bool admin = false)
    {
        var user = new UserDocument { Id = "users/1", Roles = admin ? new List<string> { "Player", "ServerAdmin" } : new List<string> { "Player" } };
        user.ImageProviders.Add(new AiProviderConfig { Id = "p", Name = "mine", Kind = "custom", BaseUrl = endpoint + "/v1", ModelId = "sd" });
        return user;
    }

    private static Task<GeneratedImage> Draw(UserDocument user) => Service(user).GenerateImageAsync("users/1", "a toad", ArtShape.Square);

    private static string Link(string url) => $$"""{"created":1,"data":[{"url":"{{url}}"}]}""";

    private static LoopbackServer Internal(byte[] body) => new(_ => new LoopbackServer.Reply(200, body));

    // The provider answers the drawing request with a link; anything else it is asked for is the picture route.
    private static LoopbackServer Provider(Func<string> link, Func<LoopbackServer.Reply>? picture = null) =>
        new(path => path.StartsWith("/v1/", StringComparison.Ordinal) ? LoopbackServer.Reply.Json(Link(link())) : picture!());

    [Fact]
    public async Task A_link_to_another_address_inside_the_host_is_never_requested()
    {
        using var database = Internal(Secret);
        using var provider = Provider(() => database.Origin + "/databases/x/streams/queries?query=from%20Users");

        await Assert.ThrowsAnyAsync<Exception>(() => Draw(User(provider.Origin)));

        Assert.Empty(database.Requests);
    }

    [Fact]
    public async Task A_link_back_to_the_players_own_provider_is_downloaded()
    {
        LoopbackServer? self = null;
        using var provider = self = Provider(() => self!.Origin + "/view/1.png", () => new LoopbackServer.Reply(200, Png));

        var image = await Draw(User(provider.Origin));

        Assert.Equal(Png, image.Bytes);
        Assert.Equal("image/png", image.ContentType);
    }

    [Fact]
    public async Task A_redirect_from_the_provider_to_another_address_is_not_followed()
    {
        using var database = Internal(Png);
        LoopbackServer? self = null;
        using var provider = self = Provider(() => self!.Origin + "/view/1.png",
            () => new LoopbackServer.Reply(302, [], database.Origin + "/secret"));

        await Assert.ThrowsAnyAsync<Exception>(() => Draw(User(provider.Origin)));

        Assert.Empty(database.Requests);
    }

    [Fact]
    public async Task A_redirect_within_the_provider_is_followed()
    {
        var calls = 0;
        LoopbackServer? self = null;
        using var provider = self = Provider(() => self!.Origin + "/view/1.png",
            () => calls++ == 0 ? new LoopbackServer.Reply(302, [], "/view/2.png") : new LoopbackServer.Reply(200, Png));

        Assert.Equal(Png, (await Draw(User(provider.Origin))).Bytes);
    }

    [Fact]
    public async Task Bytes_that_are_not_a_picture_are_refused_not_labelled_png()
    {
        LoopbackServer? self = null;
        using var provider = self = Provider(() => self!.Origin + "/view/1.png", () => new LoopbackServer.Reply(200, Secret));
        using var inline = new LoopbackServer(_ => LoopbackServer.Reply.Json(
            $$"""{"created":1,"data":[{"b64_json":"{{Convert.ToBase64String(Secret)}}"}]}"""));

        var linked = await Assert.ThrowsAsync<InvalidOperationException>(() => Draw(User(provider.Origin)));
        var sent = await Assert.ThrowsAsync<InvalidOperationException>(() => Draw(User(inline.Origin)));

        Assert.Contains("not a picture", linked.Message);
        Assert.Contains("not a picture", sent.Message);
        Assert.Throws<InvalidOperationException>(() => AiImageGenerator.ParseImagesResponse(
            $$"""{"data":[{"b64_json":"{{Convert.ToBase64String(Secret)}}","media_type":"image/png"}]}"""));
    }

    [Theory]
    [InlineData("avif")]
    [InlineData("avis")]
    public void An_avif_picture_is_recognised(string brand)
    {
        var bytes = new byte[] { 0, 0, 0, 16 }.Concat(System.Text.Encoding.ASCII.GetBytes("ftyp" + brand + "\0\0\0\0")).ToArray();

        Assert.Equal("image/avif", AiImageGenerator.SniffContentType(bytes));
    }

    [Fact]
    public async Task The_admin_owns_the_computer_and_may_use_a_picture_from_anywhere_on_it()
    {
        using var files = Internal(Png);
        using var provider = Provider(() => files.Origin + "/out.png");

        Assert.Equal(Png, (await Draw(User(provider.Origin, admin: true))).Bytes);
    }

    [Fact]
    public async Task The_settings_test_does_not_tell_a_player_which_ports_on_this_computer_answer()
    {
        using var answering = new LoopbackServer(_ => LoopbackServer.Reply.Json("""{"error":{"message":"inside detail"}}""", 404));
        var closed = new LoopbackServer(_ => LoopbackServer.Reply.Json("{}"));
        closed.Dispose();
        AiProviderConfig At(string origin) => new() { Id = "p", Name = "x", Kind = "ollama", BaseUrl = origin + "/v1", ModelId = "llama" };
        var player = User(answering.Origin);
        var admin = User(answering.Origin, admin: true);

        var (openOk, open) = await Service(player).TestAsync(At(answering.Origin), null, player);
        var (shutOk, shut) = await Service(player).TestAsync(At(closed.Origin), null, player);
        var (_, told) = await Service(admin).TestAsync(At(answering.Origin), null, admin);

        Assert.False(openOk);
        Assert.False(shutOk);
        Assert.Equal(open.Key, shut.Key);
        Assert.Equal("Common.Ai.Problem.Network", open.Key);
        Assert.Equal("Service.Ai.Unreachable", told.Key);
    }
}
