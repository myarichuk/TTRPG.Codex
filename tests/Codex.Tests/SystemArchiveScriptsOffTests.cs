using System.IO.Compression;
using Codex.Rules.Systems;

namespace Codex.Tests;

/// <summary>
/// A server with scripts turned off must not run an uploaded system's to check it: a module's top-level code runs when it is imported, which the check of
/// its exports did, before the admin had agreed to anything.
/// </summary>
public sealed class SystemArchiveScriptsOffTests : IDisposable
{
    private readonly string _scratch = Directory.CreateTempSubdirectory("codex-archive-scripts-").FullName;

    public void Dispose() => Directory.Delete(_scratch, recursive: true);

    private Task<SystemArchiveCheck> Check(string script, bool allowed)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in new[]
                     {
                         ("system.yaml", "id: street\nname: Street\nversion: 1.0.0\nsetting: { summary: A test world., enemies: [a rival] }\nfunctions:\n  twice: { script: rules.js#twice }\nevents:\n  damage: { script: rules.js#onDamage }\n"),
                         ("rules.js", script)
                     })
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(text);
            }
        }

        stream.Position = 0;
        return SystemArchive.CheckAsync(stream, Path.Combine(_scratch, Guid.NewGuid().ToString("N")), allowed);
    }

    private const string Exports = "export function twice(x) { return 2 * x; }\nexport function onDamage(ev, sheet, ctx) { return []; }\n";

    [Theory]
    [InlineData("throw new Error('the module ran');\n" + Exports)] // it says so when it runs
    [InlineData("while (true) {}\n" + Exports)]
    [InlineData("this is not a script")]
    public async Task WithScriptsOff_TheCheckNeitherRunsNorParsesThem(string script)
    {
        var on = await Check(script, allowed: true);
        var off = await Check(script, allowed: false);

        Assert.Contains(on.Warnings, w => w.Contains("rules.js")); // the same script is a problem where scripts run
        Assert.True(off.CanInstall, string.Join(" ", off.Errors));
        Assert.True(off.NamesScripts);
        Assert.StartsWith(SystemArchive.ScriptsOffWarningStart, Assert.Single(off.Warnings));
    }
}
