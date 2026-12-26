using Bunit;
using Codex.Localization;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Components.Campaign;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Codex.Tests.Components;

/// <summary>The form for a campaign's own difficulty numbers, for both shapes a system can have.</summary>
public class DifficultyNumbersFormTests : ComponentTestBase
{
    private readonly ICampaignRepository _campaigns = Substitute.For<ICampaignRepository>();
    private readonly CampaignDocument _stored = new() { Id = "c1" };
    private int _saved;

    private IRenderedComponent<CascadingValue<CampaignContext>> Open(string fixture, string culture = "en")
    {
        _campaigns.UpdateAsDmAsync(Arg.Any<CampaignAccess>(), Arg.Any<Action<CampaignDocument>>()).Returns(call =>
        {
            call.Arg<Action<CampaignDocument>>()(_stored);
            return Task.FromResult<CampaignDocument?>(_stored);
        });
        var w = new EncounterWorld(system: EncounterWorld.Fixture(fixture));
        Services.AddSingleton(_campaigns);
        Services.AddSingleton(Localizer.For(culture));
        var ctx = new CampaignContext
        {
            Campaign = w.Campaign, Access = w.Gm, UserId = w.Gm.UserId, System = EncounterWorld.Fixture(fixture), Actors = Array.Empty<ActorDocument>(), AllActors = Array.Empty<ActorDocument>(),
            ReloadAsync = () => throw new InvalidOperationException("a reload would drop the unsaved plan"), Notify = _ => { }, AccessChangedAsync = () => Task.CompletedTask
        };
        var cut = Render<CascadingValue<CampaignContext>>(p => p.Add(x => x.Value, ctx).AddChildContent<DifficultyNumbersForm>(f => f.Add(x => x.OnSaved, () => _saved++)));
        cut.Find(Id("difficulty-numbers-toggle")).Click();
        return cut;
    }

    private static string Box(string key) => $"[data-testid='difficulty-number-{key}']";

    [Theory]
    [InlineData("difficulty-sum", "budget/2/low", "16", "Level 2, Low")]
    [InlineData("difficulty-bylevel", "worth/-2", "2", "What a creature is worth, 2 below the party")]
    [InlineData("difficulty-bylevel", "band/fair/each", "3", "Fair, Each one more or fewer")]
    public void ANumber_IsNamedForAScreenReader_AndSavingKeepsOnlyWhatChanged(string fixture, string key, string number, string name)
    {
        var cut = Open(fixture);
        Assert.Equal(name, cut.Find(Box(key)).GetAttribute("aria-label"));

        cut.Find(Box(key)).Change(number);
        cut.Find(Id("difficulty-numbers-save")).Click();

        cut.WaitForAssertion(() => Assert.Equal(1, _saved));
        Assert.Equal(new Dictionary<string, int> { [key] = int.Parse(number) }, _stored.DifficultyNumbers);

        // Back to the system's: filled in first, stored only on Save.
        cut.Find(Id("difficulty-numbers-fill")).Click();
        Assert.Single(_stored.DifficultyNumbers);
        cut.Find(Id("difficulty-numbers-save")).Click();
        cut.WaitForAssertion(() => Assert.Empty(_stored.DifficultyNumbers));
    }

    [Theory]
    [InlineData("budget/2/low", "many", "Level 2, Low: use a whole number from 0 to 1000000.")]
    [InlineData("budget/2/moderate", "3", "Level 2: Moderate may not be lower than Low.")]
    public void AWrongNumber_IsSaidAtItsBox_AndNothingIsStored(string key, string typed, string problem)
    {
        var cut = Open("difficulty-sum");

        cut.Find(Box(key)).Change(typed);
        cut.Find(Id("difficulty-numbers-save")).Click();

        Assert.Equal(problem, cut.Find(Id("difficulty-numbers-problem")).TextContent);
        Assert.Equal("true", cut.Find(Box(key)).GetAttribute("aria-invalid"));
        Assert.Empty(_stored.DifficultyNumbers);
        Assert.Equal(0, _saved);
    }
}
