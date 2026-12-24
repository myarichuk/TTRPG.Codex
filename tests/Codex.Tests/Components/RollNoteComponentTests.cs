using Bunit;
using Codex.Runtime;
using Codex.Web.Components.Shared;

namespace Codex.Tests.Components;

/// <summary>The note under a roll: who sees the pencil, what is sent, and that leaving without saving sends nothing.</summary>
public sealed class RollNoteComponentTests : ComponentTestBase
{
    private static RollLogEntry Roll(RollNoteText? note = null) => new() { Expression = "1d20", Total = 12, Note = note };

    private IRenderedComponent<RollNote> Draw(RollLogEntry entry, bool canWrite, Action<string>? saved = null) => Render<RollNote>(p => p
        .Add(c => c.Entry, entry).Add(c => c.Author, "Aria").Add(c => c.CanWrite, canWrite).Add(c => c.OnSave, text => saved?.Invoke(text)));

    [Fact]
    public void AReader_SeesTheNoteItsWriterAndThatItWasEdited_AndNoPencil()
    {
        var cut = Draw(Roll(new RollNoteText("for the rope swing", "p1", true)), canWrite: false);

        Assert.Equal("for the rope swing · Aria · edited", cut.Find(Id("roll-note")).TextContent);
        Assert.Empty(cut.FindAll(Id("roll-note-open")));
        Assert.Empty(Draw(Roll(), canWrite: false).Markup.Trim());
    }

    [Fact]
    public void ItsWriter_ChangesIt_AndEscapeLeavesItAlone()
    {
        var saved = new List<string>();
        var cut = Draw(Roll(new RollNoteText("old", "p1", false)), canWrite: true, saved.Add);

        cut.Find(Id("roll-note-open")).Click();
        cut.Find(Id("roll-note-text")).Input("new");
        cut.Find(Id("roll-note-form")).KeyDown("Escape");
        Assert.Empty(cut.FindAll(Id("roll-note-form")));
        Assert.Empty(saved);

        cut.Find(Id("roll-note-open")).Click();
        Assert.Equal("old", cut.Find(Id("roll-note-text")).GetAttribute("value"));
        cut.Find(Id("roll-note-text")).Input("new");
        cut.Find(Id("roll-note-form")).Submit();
        Assert.Equal(["new"], saved);
    }
}
