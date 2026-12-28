using Codex.Launcher;

namespace Codex.Tests;

public class LauncherLogRollTests
{
    [Theory]
    [InlineData("CODEX_UPDATE: 2.9.0", "2.9.0")]
    [InlineData("CODEX_UPDATE: ../../elsewhere", null)]
    [InlineData("info: CODEX_UPDATE: 2.9.0", null)]
    public void The_servers_word_of_a_newer_release_is_taken_only_as_a_version(string line, string? version)
    {
        var home = Path.Combine(Path.GetTempPath(), "codex-update-" + Guid.NewGuid().ToString("N"));
        using var controller = new ServerController(home, home);
        var told = 0;
        controller.Changed += () => told++;

        controller.Log(line);

        Assert.Equal(version, controller.NewVersion);
        Assert.Equal(version == null ? 0 : 1, told);
    }

    // On Windows a viewer or antivirus can hold server.log while it should roll. The roll failing must cost nothing
    // worse than a long log: the lines arrive on thread-pool threads, where an exception takes the launcher down.
    [Fact]
    public void A_log_that_cannot_roll_keeps_being_written()
    {
        var home = Path.Combine(Path.GetTempPath(), "codex-roll-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var controller = new ServerController(home, home) { MaxLogBytes = 200 };
            controller.OpenLog();
            // A folder where the old log should go makes the move fail.
            Directory.CreateDirectory(controller.LogPath + ".1");

            for (var i = 0; i < 10; i++) controller.Note($"line {i} " + new string('x', 60));
            controller.OpenLog(); // the next start
            controller.Note("after the restart");

            using var reader = new StreamReader(new FileStream(controller.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            var log = reader.ReadToEnd();
            Assert.Contains("line 0", log);
            Assert.Contains("line 9", log);
            Assert.Contains("after the restart", log);
        }
        finally
        {
            try { Directory.Delete(home, recursive: true); } catch (IOException) { }
        }
    }
}
