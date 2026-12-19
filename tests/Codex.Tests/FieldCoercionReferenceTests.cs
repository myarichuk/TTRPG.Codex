using System.Text.Json;
using Codex.Core.AI;

namespace Codex.Tests;

/// <summary>A reference the model writes is an offered option or any id the type has (the offer is only the first of a long list); a list-valued field takes a list, and what exists in neither way is dropped.</summary>
public class FieldCoercionReferenceTests
{
    private static readonly string[] Offered = { "alpha (Alpha)", "beta (Beta)" };

    private static FieldSpec Spec(bool multiple) =>
        new("skillFeat", "Skill feat", "EntityReference", Offered, null, null, Multiple: multiple, ExistingId: id => id is "gamma" ? "gamma" : null);

    private static object? Coerce(string json, bool multiple) => FieldCoercion.Coerce(JsonDocument.Parse(json).RootElement, Spec(multiple));

    [Fact]
    public void ASingleReference_IsAnOfferedOption_OrAnyIdTheTypeHas_AndNothingElse()
    {
        Assert.Equal("alpha", Coerce("\"Alpha\"", false));
        Assert.Equal("gamma", Coerce("\"gamma\"", false)); // not among the 80 offered, but it exists
        Assert.Null(Coerce("\"nowhere\"", false));
    }

    [Fact]
    public void AListField_TakesAList_OrIdsJoinedByABar_AndDropsWhatDoesNotExist()
    {
        Assert.Equal(new object[] { "alpha", "gamma" }, (IEnumerable<object>)Coerce("[\"alpha\", \"gamma\", \"nowhere\", \"alpha\"]", true)!);
        Assert.Equal(new object[] { "beta", "gamma" }, (IEnumerable<object>)Coerce("\"beta|gamma\"", true)!);
        Assert.Null(Coerce("[\"nowhere\"]", true));
        Assert.Null(Coerce("7", true));
    }
}
