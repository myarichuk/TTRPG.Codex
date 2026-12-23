using System.Globalization;
using Bunit;
using Codex.Plugin.Abstractions;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>The store hands a whole number back as the decimal 8.0. A number box takes only a dot, and shows nothing for the "8,0" a Russian reader's culture writes.</summary>
public class SchemaFormNumberTests : ComponentTestBase
{
    [Fact]
    public void AStoredWholeNumber_IsShownWhole_InEveryLanguage()
    {
        var schema = new UISchema("character", PreferredEditor.Form, new List<FieldDefinition> { new("level", "Level", FieldType.Number) });
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("ru");
        try
        {
            var form = Render<SchemaForm>(p => p.Add(x => x.Schema, schema).Add(x => x.Values, new Dictionary<string, object> { ["level"] = 8.0m }));

            Assert.Equal("8", form.Find("input[type=number]").GetAttribute("value"));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
