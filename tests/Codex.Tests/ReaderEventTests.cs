using System.Globalization;
using Codex.Localization;

namespace Codex.Tests;

/// <summary>An event across people's pages calls each handler in the language it was added in, not the raiser's.</summary>
public class ReaderEventTests
{
    private static void In(string culture, Action action)
    {
        var (was, wasUi) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try { action(); }
        finally { (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (was, wasUi); }
    }

    [Fact]
    public void EachHandlerRunsInItsOwnReadersLanguage_AndTheRaiserKeepsTheirs()
    {
        var changed = new ReaderEvent<Action>();
        var heard = new List<string>();
        void Listen() => heard.Add(CultureInfo.CurrentUICulture.Name + "/" + CultureInfo.CurrentCulture.Name);
        In("en", () => changed.Add(Listen));
        In("ru", () => changed.Add(Listen));

        In("he", () =>
        {
            changed.Raise(handler => handler());
            Assert.Equal("he", CultureInfo.CurrentUICulture.Name);
            Assert.Throws<InvalidOperationException>(() => changed.Raise(_ => throw new InvalidOperationException()));
            Assert.Equal("he", CultureInfo.CurrentUICulture.Name);
        });

        Assert.Equal(["en/en", "ru/ru"], heard);
    }

    [Fact]
    public void ARemovedHandlerIsNotCalled_AndRemovingAnotherIsIgnored()
    {
        var changed = new ReaderEvent<Action>();
        var calls = 0;
        void Listen() => calls++;
        changed.Add(Listen);
        changed.Add(null);
        changed.Remove(() => { });
        changed.Remove(null);
        Assert.Equal(1, changed.Count);

        changed.Remove(Listen);
        changed.Raise(handler => handler());
        Assert.Equal(0, changed.Count);
        Assert.Equal(0, calls);
    }
}
