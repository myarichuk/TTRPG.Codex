using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Codex.Launcher;

namespace Codex.Tests;

/// <summary>The launcher's one-click update: which copies have it, and that only the file the release lists is ever installed.</summary>
public class LauncherUpdateTests
{
    private const string Setup = "TTRPG.Codex-2.9.0-win-x64-setup.exe";

    [Fact]
    public void Only_a_copy_an_installer_made_can_update_itself()
    {
        var installed = Directory.CreateDirectory(Path.Combine(TestTempData.Root, "codex-update-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string? Windows(Architecture on = Architecture.X64, bool store = false) => AppUpdate.PackageFor("2.9.0", installed, windows: true, mac: false, on, store);
            Assert.Null(Windows()); // an unpacked zip
            File.WriteAllText(Path.Combine(installed, "unins000.exe"), "");
            Assert.Equal(Setup, Windows());
            Assert.Null(Windows(store: true));
            Assert.Null(Windows(Architecture.Arm64));

            string? Mac(string folder, Architecture on = Architecture.Arm64) => AppUpdate.PackageFor("2.9.0", folder, windows: false, mac: true, on, fromStore: false);
            Assert.Equal("TTRPG.Codex-2.9.0-osx-arm64.pkg", Mac("/Applications/TTRPG.Codex"));
            Assert.Null(Mac("/Users/ann/Downloads/TTRPG.Codex-2.8.0-osx-arm64"));
            Assert.Null(Mac("/Applications/TTRPG.Codex", Architecture.X64));

            Assert.Null(AppUpdate.PackageFor("2.9.0", installed, windows: false, mac: false, Architecture.X64, fromStore: false)); // Linux
        }
        finally
        {
            TestTempData.DeleteDirectory(installed);
        }
    }

    [Theory]
    [InlineData("right", true)]
    [InlineData("damaged", false)]
    [InlineData("unlisted", false)]
    public async Task The_download_must_match_the_releases_checksum(string file, bool kept)
    {
        var home = Path.Combine(TestTempData.Root, "codex-update-" + Guid.NewGuid().ToString("N"));
        try
        {
            var body = Encoding.UTF8.GetBytes("installer");
            var sum = Convert.ToHexString(SHA256.HashData(file == "damaged" ? [1] : body)).ToLowerInvariant();
            var asked = new List<string>();
            var update = new AppUpdate(home, new Answers(url =>
            {
                asked.Add(url);
                return url.EndsWith("SHA256SUMS.txt") ? Encoding.UTF8.GetBytes($"{new string('0', 64)}  other.zip\n{sum}  {(file == "unlisted" ? "x-" : "")}{Setup}\n") : body;
            }));
            var percents = new List<int>();
            Task<string> Download() => update.DownloadAsync("2.9.0", Setup, percents.Add, default);

            if (kept)
            {
                Assert.Equal(body, File.ReadAllBytes(await Download()));
                Assert.Equal(100, percents[^1]);
                Assert.All(asked, url => Assert.StartsWith("https://github.com/myarichuk/TTRPG.Codex/releases/download/v2.9.0/", url));
            }
            else
            {
                await Assert.ThrowsAsync<InvalidDataException>(Download);
                Assert.False(File.Exists(Path.Combine(home, "updates", Setup)));
            }

            update.CleanUp();
            Assert.False(Directory.Exists(Path.Combine(home, "updates")));
        }
        finally
        {
            TestTempData.DeleteDirectory(home);
        }
    }

    /// <summary>The package's first step ends every process that names the app's folder, so the script that installs it must not.</summary>
    [Fact]
    public void The_mac_script_waits_for_the_launcher_and_opens_the_app_again()
    {
        Assert.Contains("kill -0 \"$2\"", AppUpdate.MacScript);
        Assert.EndsWith("open /Applications/TTRPG.Codex/TTRPG.Codex.app", AppUpdate.MacScript);
        Assert.DoesNotContain("/Applications/TTRPG.Codex/", AppUpdate.MacScript[..AppUpdate.MacScript.IndexOf("\nopen ", StringComparison.Ordinal)]);
    }

    private sealed class Answers(Func<string, byte[]> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(answer(request.RequestUri!.ToString())) });
    }
}
