using Codex.Persistence;
using Codex.Runtime;
using Codex.Web;
using Raven.Client.Documents.Operations;

namespace Codex.Tests;

/// <summary>What happens to the database before the server takes requests: the one-time upgrades of older campaigns, which may not stop the start however many there
/// are, and the plain message the launcher shows when the database cannot be used at all.</summary>
[Collection("RavenDb"), Trait("Category", "Slow")]
public class StartupStoreTests(RavenDbFixture fixture) : IClassFixture<RavenDbFixture>
{
    private RavenDbService Open() => fixture.Open("startup-" + Guid.NewGuid().ToString("N")[..8]);

    private static Dictionary<string, CampaignDocument> All(RavenDbService db)
    {
        using var session = db.Store.OpenSession();
        return session.Query<CampaignDocument>().Customize(x => x.WaitForNonStaleResults()).ToList().ToDictionary(c => c.Id);
    }

    private static List<string> Applied(RavenDbService db)
    {
        using var session = db.Store.OpenSession();
        return session.Load<DatabaseUpgrades.Ledger>(DatabaseUpgrades.LedgerId).Applied;
    }

    [Fact]
    public void FortyCampaignsWithShortInviteCodes_AreUpgraded_EachOnce()
    {
        using var db = Open();
        using (var session = db.Store.OpenSession())
        {
            // More than the 30 requests one session allows.
            for (var i = 0; i < 40; i++) session.Store(new CampaignDocument { Id = $"c-{i}", OwnerId = "gm", Name = "Old " + i, SystemId = "s", InviteCode = $"abcd{i:0000}" });
            session.Store(new CampaignDocument { Id = "closed", OwnerId = "gm", Name = "Closed", SystemId = "s" });
            session.SaveChanges();
        }

        DatabaseUpgrades.Run(db.Store, _ => null);

        var first = All(db);
        var codes = first.Values.Where(c => c.Id != "closed").Select(c => c.InviteCode).ToList();
        Assert.All(codes, c => Assert.Matches("^[a-z2-7]{26}$", c));
        Assert.Equal(40, codes.Distinct().Count());
        Assert.Empty(first["closed"].InviteCode);
        Assert.Contains(DatabaseUpgrades.LongInviteCodes, Applied(db));

        DatabaseUpgrades.Run(db.Store, _ => null);
        Assert.Equal(first.ToDictionary(c => c.Key, c => c.Value.InviteCode), All(db).ToDictionary(c => c.Key, c => c.Value.InviteCode));
    }

    /// <summary>A campaign as it was stored before 1.1, with its system under the old name.</summary>
    private static void StoreOld(RavenDbService db, string id)
    {
        using (var session = db.Store.OpenSession())
        {
            session.Store(new CampaignDocument { Id = id, OwnerId = "gm", Name = id });
            session.SaveChanges();
        }

        db.Store.Operations.Send(new PatchOperation(id, null, new PatchRequest { Script = "this.System = 'dnd5e'; delete this.SystemId;" }));
    }

    [Fact]
    public void TheSystemRename_RunsOnce_AndIsRecorded()
    {
        using var db = Open();
        StoreOld(db, "old");
        using (var session = db.Store.OpenSession())
        {
            session.Store(new CampaignDocument { Id = "new", OwnerId = "gm", Name = "New", SystemId = "four-degrees" });
            session.SaveChanges();
        }

        DatabaseUpgrades.Run(db.Store, _ => null);

        Assert.Equal("dnd5e", All(db)["old"].SystemId);
        Assert.Equal("four-degrees", All(db)["new"].SystemId);
        Assert.Contains(DatabaseUpgrades.SystemIds, Applied(db));

        // Recorded: a later start does not go through every campaign again.
        StoreOld(db, "later");
        DatabaseUpgrades.Run(db.Store, _ => null);
        Assert.True(string.IsNullOrEmpty(All(db)["later"].SystemId));
    }

    [Fact]
    public void OpeningTheDatabase_ChangesNoCampaign()
    {
        // The upgrades belong to Run, after the systems are loaded: opening the store does no work that grows with the campaigns.
        var name = "startup-open-" + Guid.NewGuid().ToString("N")[..8];
        using (var db = fixture.Open(name))
        {
            using var session = db.Store.OpenSession();
            session.Store(new CampaignDocument { Id = "c", OwnerId = "gm", Name = "Old", SystemId = "s", InviteCode = "abcd1234" });
            session.SaveChanges();
        }

        using var again = fixture.Open(name);
        Assert.Equal("abcd1234", All(again)["c"].InviteCode);
    }

    [Fact]
    public async Task AStoreThatCannotOpen_IsAProblemInPlainWords_AndNothingAfterItRuns()
    {
        var ran = new List<string>();
        var (problem, error) = await StartupCheck.RunAsync(() => null,
            () => throw new InvalidOperationException("outer", new IOException("the data folder is locked\n   at Raven.Server.Start()")),
            () => { ran.Add("rest"); return Task.CompletedTask; });

        Assert.Equal("The database could not be started: the data folder is locked", problem);
        Assert.IsType<InvalidOperationException>(error); // for the log
        Assert.Empty(ran);
        // What the launcher looks for (ServerController.StartupProblemPrefix), on one line.
        Assert.Equal("CODEX_STARTUP_ERROR: " + problem, StartupCheck.Line(problem!));
    }

    [Fact]
    public async Task AFolderThatCannotBeWritten_IsTold_WithoutOpeningTheStore()
    {
        var opened = false;
        var (problem, error) = await StartupCheck.RunAsync(() => "cannot write to 'x'", () => opened = true, () => Task.CompletedTask);
        Assert.Equal("cannot write to 'x'", problem);
        Assert.Null(error);
        Assert.False(opened);
    }

    [Fact]
    public async Task AStoreThatOpens_IsNoProblem_AndAMistakeInTheRestIsNotCalledTheDatabases()
    {
        var steps = new List<string>();
        Assert.Equal((null, null), await StartupCheck.RunAsync(() => null, () => steps.Add("open"), () => { steps.Add("rest"); return Task.CompletedTask; }));
        Assert.Equal(["open", "rest"], steps);

        var (problem, _) = await StartupCheck.RunAsync(() => null, () => { }, () => throw new FormatException("bad upgrade"));
        Assert.Equal("The database could not be read: bad upgrade", problem);
    }
}
