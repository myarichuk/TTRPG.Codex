using Codex.Launcher;

namespace Codex.Tests;

public class LauncherSettingsSaveTests
{
    // Writing over the file in place leaves it cut short if the machine goes down mid-write, and the next start then
    // silently reads the defaults. A new file moved into place keeps the old one whole until it is replaced.
    [Fact]
    public void Saving_replaces_the_settings_file_without_writing_into_the_old_one()
    {
        if (OperatingSystem.IsWindows()) return; // there an open file cannot be replaced, which is all this looks through

        var folder = Path.Combine(Path.GetTempPath(), "codex-settings-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(folder, "launcher.json");
        try
        {
            new LauncherSettings { Port = 6000 }.Save(path);
            var before = File.ReadAllText(path);
            using var old = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

            new LauncherSettings { Port = 7000 }.Save(path);

            Assert.Equal(before, old.ReadToEnd());
            Assert.Equal(7000, LauncherSettings.Load(path).Port);
            Assert.Equal(new[] { path }, Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
