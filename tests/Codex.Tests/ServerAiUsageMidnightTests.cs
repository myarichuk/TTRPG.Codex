using Codex.Web.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Codex.Tests;

/// <summary>A book job can set requests aside before midnight UTC and end after it. What it then gives back was taken from
/// yesterday's count, and what it still spends is today's.</summary>
public class ServerAiUsageMidnightTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 11, 2, 23, 59, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public void PastMidnight() => Now += TimeSpan.FromMinutes(2);
    }

    private static ServerAiUsage Usage(Clock clock) => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["AI:DailyLimitPerUser"] = "10" }).Build(),
        NullLogger<ServerAiUsage>.Instance, clock);

    [Fact]
    public void Yesterdays_reservation_gives_nothing_back_to_today()
    {
        var clock = new Clock();
        var usage = Usage(clock);
        var reservation = usage.Reserve("aria", ServerAiUsage.Kind.Text, 8, unlimited: false);

        clock.PastMidnight();
        for (var i = 0; i < 5; i++) usage.Take("aria", ServerAiUsage.Kind.Text, unlimited: false);
        reservation.Dispose();

        Assert.Equal(5, usage.UsedToday("aria", ServerAiUsage.Kind.Text));
    }

    [Fact]
    public void Reserved_requests_spent_after_midnight_count_on_the_new_day()
    {
        var clock = new Clock();
        var usage = Usage(clock);
        var reservation = usage.Reserve("aria", ServerAiUsage.Kind.Text, 8, unlimited: false);
        Assert.True(reservation.TryUse());

        clock.PastMidnight();
        Assert.True(reservation.TryUse());
        Assert.True(reservation.TryUse());
        reservation.Dispose();

        Assert.Equal(2, usage.UsedToday("aria", ServerAiUsage.Kind.Text));
    }
}
