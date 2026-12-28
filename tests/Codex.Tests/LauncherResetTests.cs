using System.Net;
using System.Text.RegularExpressions;
using Codex.Launcher;

namespace Codex.Tests;

/// <summary>The launcher's "Reset a password" against a real server it started (docs/SERVER_ACCESS_AND_VAULT.md 17).</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class LauncherResetTests
{
    [Fact]
    public async Task The_launcher_lists_the_accounts_gets_a_link_for_one_and_keeps_it_out_of_the_log()
    {
        var home = Path.Combine(TestTempData.Root, "codex-reset-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);
        try
        {
            using var controller = new ServerController(AppContext.BaseDirectory, home);
            Assert.Null(await controller.ListAccountsAsync()); // not running

            var settings = new LauncherSettings { Port = FreePort() };
            controller.Start(settings);
            var deadline = DateTime.UtcNow.AddSeconds(90);
            while (controller.State == ServerState.Starting && DateTime.UtcNow < deadline) await Task.Delay(200);
            Assert.True(controller.State == ServerState.Running, string.Join('\n', controller.RecentLines));

            Assert.Empty((await controller.ListAccountsAsync())!); // nobody has an account yet
            Assert.Equal(0, await controller.LiveTablesAsync());
            Assert.True(await controller.BackUpAsync()); // an empty server has nothing to keep, which is no reason to stop an update

            using var http = new HttpClient { BaseAddress = new Uri(settings.LocalUrl) };
            var setup = await http.GetStringAsync("/setup");
            var fields = Regex.Matches(setup, "<input[^>]*type=\"hidden\"[^>]*>").Select(m => m.Value)
                .ToDictionary(i => Attribute(i, "name"), i => Attribute(i, "value"));
            fields["Model.Username"] = "gandalf";
            fields["Model.Password"] = fields["Model.ConfirmPassword"] = "Forgotten-1";
            await http.PostAsync("/setup", new FormUrlEncodedContent(fields));

            var account = Assert.Single((await controller.ListAccountsAsync())!);
            Assert.Equal(("gandalf", true), (account.Name, account.Admin));
            Assert.Null(await controller.RequestPasswordResetAsync("nobody"));
            var path = await controller.RequestPasswordResetAsync(account.Id);
            Assert.NotNull(path);
            using var visitor = new HttpClient { BaseAddress = new Uri(settings.LocalUrl) };
            var page = await visitor.GetStringAsync(path);
            Assert.Contains("value=\"gandalf\"", page);
            Assert.DoesNotContain("reset-invalid", page);
            Assert.DoesNotContain(controller.RecentLines, l => l.Contains("code=") || l.Contains(ServerController.AnswerPrefix.Trim()));

            Assert.True(await controller.BackUpAsync());
            Assert.Single(Directory.GetDirectories(Path.Combine(LauncherPaths.RavenData(home), "Backups")), d => File.Exists(Path.Combine(d, "backup.json")));

            // Answering leaves the clean stop working: the server is still reading its stdin.
            await controller.StopAsync();
            while (controller.State == ServerState.Stopping && DateTime.UtcNow < deadline.AddSeconds(30)) await Task.Delay(100);
            Assert.Equal(ServerState.Stopped, controller.State);
            Assert.DoesNotContain(controller.RecentLines, l => l.Contains("did not stop in time"));
        }
        finally
        {
            TestTempData.DeleteDirectory(home);
        }
    }

    private static string Attribute(string tag, string name) =>
        WebUtility.HtmlDecode(Regex.Match(tag, $"\\b{name}=\"([^\"]*)\"").Groups[1].Value);

    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
