using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Rules;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>The trades of slots under a pool (<see cref="SlotPoolRule.Trade"/>): one labelled select for each bonus slot, only where a handler takes the pick.</summary>
public sealed class SlotTradeTests : ComponentTestBase
{
    private static readonly SlotPoolRule Pool = new() { LevelLabel = "Rank", Trade = new SlotTradeRule { Feature = "Thesis", Label = "Blending", List = "cantrips" } };

    private static readonly SlotPool Evaluated = new(Pool, new Dictionary<int, int> { [1] = 1, [2] = 3 })
    {
        Trades = new[] { new SlotTrade("slots_trade_2", 2, 1, new[] { 1 }), new SlotTrade("slots_trade_list", null, null, new[] { 1, 2 }) }
    };

    private static readonly Dictionary<string, int> Sheet = new() { ["slots_1"] = 1, ["slots_1_Max"] = 1, ["slots_2"] = 3, ["slots_2_Max"] = 3 };

    [Fact]
    public void EachTradeIsALabelledSelect_AndAPickOrItsUndoingIsHandedOn()
    {
        var picks = new List<(string Key, int? Given)>();
        var tracker = Render<SlotTracker>(p => p.Add(c => c.Pools, new[] { Pool }).Add(c => c.Keys, Sheet.Keys).Add(c => c.Value, k => Sheet.TryGetValue(k, out var v) ? v : null)
            .Add(c => c.Trades, new[] { Evaluated }).Add(c => c.OnTrade, picks.Add));

        var bonus = tracker.Find(Id("slot-trade-slots_trade_2"));
        Assert.Equal("1", bonus.GetAttribute("value"));
        Assert.Contains("Rank 2", tracker.Find($"label[for='{bonus.Id}']").TextContent);

        tracker.Find(Id("slot-trade-slots_trade_list")).Change("2");
        tracker.Find(Id("slot-trade-slots_trade_2")).Change("");
        Assert.Equal(new (string, int?)[] { ("slots_trade_list", 2), ("slots_trade_2", null) }, picks);
    }

    [Fact]
    public void WithNoHandler_AsOnTheTablesCard_NoTradeIsShown()
    {
        var tracker = Render<SlotTracker>(p => p.Add(c => c.Pools, new[] { Pool }).Add(c => c.Keys, Sheet.Keys).Add(c => c.Value, k => Sheet.TryGetValue(k, out var v) ? v : null).Add(c => c.Trades, new[] { Evaluated }));
        Assert.Empty(tracker.FindAll(Id("slot-trades-slots")));
    }
}
