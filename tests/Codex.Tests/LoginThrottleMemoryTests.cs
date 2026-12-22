using System.Collections;
using System.Reflection;
using Codex.Persistence;
using Codex.Web;
using Xunit;

namespace Codex.Tests;

/// <summary>The sign-in form is open to anyone, and every name typed there becomes a throttle key: the throttle must not grow with
/// what strangers type.</summary>
public class LoginThrottleMemoryTests
{
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }

    private static int Tracked(RecentFailures failures) =>
        ((ICollection)typeof(RecentFailures).GetField("failures", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(failures)!).Count;

    [Fact]
    public void Keys_Disappear_WhenTheirFailuresAgeOut()
    {
        var clock = new Clock();
        var attempts = new LoginAttempts(clock);
        for (var i = 0; i < 100; i++) attempts.Failed($"name{i}|10.0.0.1");

        clock.Advance(LoginAttempts.Window);
        attempts.Failed("later|10.0.0.1");

        Assert.Equal(1, Tracked(attempts));
    }

    [Fact]
    public void ManyDifferentNames_DoNotGrowTheThrottleWithoutEnd_AndALockedOneStaysLocked()
    {
        var clock = new Clock();
        var attempts = new LoginAttempts(clock);
        for (var i = 0; i < LoginAttempts.MaxFailures; i++) attempts.Failed("dm|10.0.0.66");

        for (var i = 0; i < 100_000; i++) attempts.Failed($"name{i}|10.0.0.1");

        Assert.InRange(Tracked(attempts), 1, 10_000);
        Assert.False(attempts.Allows("dm|10.0.0.66"));
        Assert.True(attempts.Allows("dm|127.0.0.1"));
        clock.Advance(LoginAttempts.Window);
        Assert.True(attempts.Allows("dm|10.0.0.66"));
    }

    [Fact]
    public void AKey_StaysShort_HoweverLongTheNameTyped()
    {
        var huge = new string('a', 1_000_000);
        var key = LoginAttempts.Key(huge, "10.0.0.1");

        Assert.InRange(key.Length, 1, 200);
        Assert.Equal(key, LoginAttempts.Key(" " + huge.ToUpperInvariant(), "10.0.0.1"));
        Assert.NotEqual(key, LoginAttempts.Key(huge + "b", "10.0.0.1"));
        Assert.Equal("анна|10.0.0.1", LoginAttempts.Key(" Анна ", "10.0.0.1"));
    }

    [Theory]
    [InlineData(65, 'a')]
    [InlineData(5000, 'a')]
    public void ANewName_MayNotBeLongerThan64(int length, char letter) =>
        Assert.Equal("Page.Register.BadName", PasswordRules.Problem(new string(letter, length), "Passw0rdOk", "Passw0rdOk"));

    [Theory]
    [InlineData("an\tn")]
    [InlineData("an\nn")]
    public void ANewName_MayNotHoldControlCharacters(string name) =>
        Assert.Equal("Page.Register.BadName", PasswordRules.Problem(name, "Passw0rdOk", "Passw0rdOk"));

    [Theory]
    [InlineData("Анна Петрова")]
    [InlineData("דניאל")]
    [InlineData("o'Neil <the bold> 🐉")]
    public void ANewName_MayBeInAnyAlphabet(string name) => Assert.Null(PasswordRules.Problem(name, "Passw0rdOk", "Passw0rdOk"));
}
