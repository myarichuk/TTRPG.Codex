using Bunit;
using Codex.Rules;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>After a level is taken: a feat or a skill increase the level gave is ticked off once no slot is left for it.</summary>
public class LevelUpToDoTests : ComponentTestBase
{
    private IRenderedComponent<LevelUpToDo> Draw(params SlotUse[] slots)
    {
        var plan = new LevelUpPlan(3, null, 3, Array.Empty<LevelFeature>(), null, null, null, null, null,
            new[] { new LevelChoice("generalFeats", "General feats", 1), new LevelChoice("skills", "Skill increases", 1) }, false, Array.Empty<RuleViolation>());
        var evaluation = new SheetEvaluation();
        evaluation.Slots.AddRange(slots);
        return Render<LevelUpToDo>(p => p.Add(x => x.Done, plan).Add(x => x.Evaluation, evaluation));
    }

    [Fact]
    public void ASlotIsTickedOff_WhenNoneIsLeft()
    {
        var items = Draw(new SlotUse("generalFeats", "General feats", "generalFeats", 1, 1), new SlotUse("skillIncreases", "Skill increases", null, 1, 0))
            .FindAll("[data-testid=levelup-todo-item]");

        Assert.Equal(2, items.Count);
        Assert.Contains("levelup-done", items[0].ClassName);
        Assert.DoesNotContain("levelup-done", items[1].ClassName);
        Assert.Contains("Skill increases", items[1].TextContent);
        Assert.NotNull(items[1].QuerySelector("button"));
    }
}
