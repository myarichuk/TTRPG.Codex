using Codex.Plugin.Abstractions;
using Codex.Rules;

namespace Codex.Tests;

/// <summary>Weaknesses and resistances written as rows with a number: which count by themselves, and which the GM is asked about.</summary>
public class DamageTraitsTests
{
    private static readonly SystemDefinition System = new()
    {
        Id = "t", Name = "T",
        Vitals = new VitalsRules
        {
            Damage = new DamageTypeRules
            {
                Flat = true, Types = { "slashing", "piercing", "fire", "spirit" },
                Groups = { ["physical"] = new List<string> { "slashing", "piercing" }, ["all damage"] = new List<string> { "slashing", "piercing", "fire", "spirit" } }
            }
        }
    };

    private static Dictionary<string, object> Row(string type, int value, string? exception = null)
    {
        var row = new Dictionary<string, object> { ["type"] = type, ["value"] = (long)value };
        if (exception != null) row["exception"] = exception;
        return row;
    }

    private static Dictionary<string, object> Sheet(Dictionary<string, object>[] resistances, params Dictionary<string, object>[] vulnerabilities) =>
        new() { ["resistances"] = resistances.Cast<object>().ToList(), ["vulnerabilities"] = vulnerabilities.Cast<object>().ToList() };

    private static int Dealt(Dictionary<string, object> sheet, int amount, string? type, string[]? counted = null, params DamagePart[] also)
    {
        var primary = SystemDefinition.PrimaryKeyOf(System);
        var view = new VitalsView(new Dictionary<string, int> { [primary] = 100, [primary + "_Max"] = 100 }, Array.Empty<string>(), true, sheet, true);
        return VitalsHandlers.Damage(System, view, primary, amount, type, false, also: also, counted: counted).Report.Dealt;
    }

    [Fact]
    public void AGroupCountsForEachOfItsTypes()
    {
        var sheet = Sheet(new[] { Row("physical", 5), Row("slashing", 2) });
        Assert.Equal((5, 5, 10), (Dealt(sheet, 10, "slashing"), Dealt(sheet, 10, "piercing"), Dealt(sheet, 10, "fire")));
        // Each type of one blow meets it by itself.
        Assert.Equal(6 + 4, Dealt(Sheet(new[] { Row("all damage", 3) }), 16, "slashing", null, new DamagePart("fire", 7)));
    }

    [Fact]
    public void ARowWithAnException_OrOfAMaterial_CountsOnlyWhenTheGmSaysSo()
    {
        var sheet = Sheet(new[] { Row("physical", 5, "except silver") }, Row("silver", 3), Row("fire", 5));
        var rules = System.Vitals!.Damage!;
        Assert.Equal(new[] { "Weakness:0", "Resistance:0" }, DamageTraits.Asked(rules, sheet, new[] { "slashing" }).Select(t => t.Key));
        Assert.Equal(new[] { "Weakness:0" }, DamageTraits.Asked(rules, sheet, new[] { "fire" }).Select(t => t.Key));

        Assert.Equal(10, Dealt(sheet, 10, "slashing"));
        Assert.Equal(5, Dealt(sheet, 10, "slashing", new[] { "Resistance:0" }));
        Assert.Equal(13, Dealt(sheet, 10, "slashing", new[] { "Weakness:0" }));
        // The highest weakness counts, not their sum; damage of no type can still be silver.
        Assert.Equal(15, Dealt(sheet, 10, "fire", new[] { "Weakness:0" }));
        Assert.Equal(13, Dealt(sheet, 10, null, new[] { "Weakness:0" }));
        // A material counts once against a blow of two types.
        Assert.Equal(5 + 3 + 10, Dealt(sheet, 10, "slashing", new[] { "Weakness:0" }, new DamagePart("fire", 5)) );
    }

    [Fact]
    public void AnExceptionThatNamesTheTypeDealt_StartsUnticked_AndNeverCountsAgainstThatPart()
    {
        var sheet = Sheet(new[] { Row("all damage", 5, "except force or spirit") });
        var rules = System.Vitals!.Damage!;
        var row = Assert.Single(DamageTraits.Asked(rules, sheet, new[] { "spirit" }));
        Assert.False(DamageTraits.Usual(rules, row, new[] { "spirit" }));
        Assert.True(DamageTraits.Usual(rules, row, new[] { "slashing", "spirit" }));
        Assert.Equal(5 + 4, Dealt(sheet, 14, "slashing", new[] { row.Key }, new DamagePart("spirit", 4)));
    }
}
