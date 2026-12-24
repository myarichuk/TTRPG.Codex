using System.Reflection;

namespace Codex.Tests;

/// <summary>
/// Pull requests run only the tests without <c>[Trait("Category", "Slow")]</c>; main runs all of them (.github/workflows/ci.yml). A test that needs a
/// database or a browser is slow, and one that lacks the trait would fail there or hold every pull request up.
/// </summary>
public class SlowTestsTests
{
    [Fact]
    public void EveryDatabaseAndBrowserTest_IsMarkedSlow()
    {
        var unmarked = typeof(SlowTestsTests).Assembly.GetTypes()
            .Where(t => Has(t, typeof(CollectionAttribute), "RavenDb") || (t.Namespace == "Codex.Tests.E2E" && t.GetMethods().Any(m => m.IsDefined(typeof(FactAttribute)))))
            .Where(t => !Has(t, typeof(TraitAttribute), "Category", "Slow"))
            .Select(t => t.FullName);

        Assert.Empty(unmarked);
    }

    private static bool Has(Type type, Type attribute, params string[] arguments) =>
        type.GetCustomAttributesData().Any(a => a.AttributeType == attribute && a.ConstructorArguments.Select(x => x.Value).SequenceEqual(arguments));
}
