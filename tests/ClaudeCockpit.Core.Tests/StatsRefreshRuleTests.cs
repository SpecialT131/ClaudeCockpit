// StatsRefreshRuleTests.cs – Tests der Regeln für die Bitte um Nachzählen
// Stand: 2026-12-02
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsRefreshRuleTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    private static StatsStand Stand(bool complete = true, int schema = 2, DateTimeOffset? start = null, DateTimeOffset? end = null) =>
        new(start, end, complete, schema, []);

    [Fact]
    public void Allowed_JeFall()
    {
        Assert.False(StatsRefreshRule.Allowed(null));
        Assert.False(StatsRefreshRule.Allowed(Stand(complete: false)));
        Assert.False(StatsRefreshRule.Allowed(Stand(schema: 1)));
        Assert.True(StatsRefreshRule.Allowed(Stand(schema: StatsStore.SchemaVersion)));
    }

    [Fact]
    public void Due_JeFall()
    {
        Assert.Equal(TimeSpan.Zero, StatsRefreshRule.Due(null, T));
        Assert.Equal(TimeSpan.FromSeconds(20), StatsRefreshRule.Due(T.AddSeconds(-10), T));
        Assert.Equal(TimeSpan.Zero, StatsRefreshRule.Due(T.AddSeconds(-30), T));
        Assert.Equal(TimeSpan.Zero, StatsRefreshRule.Due(T.AddMinutes(-5), T));
        Assert.Equal(StatsRefreshRule.MinGap, StatsRefreshRule.Due(T.AddHours(1), T));   // Uhr zurückgesprungen
    }

    [Fact]
    public void Served_JeFall()
    {
        var pending = T;
        Assert.False(StatsRefreshRule.Served(pending, null));
        Assert.False(StatsRefreshRule.Served(pending, Stand(start: T.AddSeconds(-1), end: T.AddSeconds(3))));   // begann vor der Bitte
        Assert.False(StatsRefreshRule.Served(pending, Stand(start: T.AddSeconds(1))));   // nicht fertig
        Assert.True(StatsRefreshRule.Served(pending, Stand(start: T, end: T.AddSeconds(3))));
        Assert.True(StatsRefreshRule.Served(pending, Stand(start: T.AddSeconds(2), end: T.AddSeconds(3))));
    }

    [Fact]
    public void Refusal_JeFall_UndNurWennNichtErlaubt()   // Grund der Zeile „Bitte um Nachzählen ohne Wirkung“
    {
        Assert.Equal(StatsLog.RefreshUnreadable, StatsRefreshRule.Refusal(null));
        Assert.Equal(StatsLog.RefreshOtherSchema, StatsRefreshRule.Refusal(Stand(schema: 1)));
        Assert.Equal(StatsLog.RefreshOtherSchema, StatsRefreshRule.Refusal(Stand(complete: false, schema: 3)));   // erst die Fassung
        Assert.Equal(StatsLog.RefreshNotComplete, StatsRefreshRule.Refusal(Stand(complete: false)));
        Assert.Null(StatsRefreshRule.Refusal(Stand()));
        foreach (var s in new[] { null, Stand(complete: false), Stand(schema: 1), Stand(schema: 0), Stand(complete: false, schema: 1), Stand() })
            Assert.Equal(StatsRefreshRule.Allowed(s), StatsRefreshRule.Refusal(s) is null);
    }
}
