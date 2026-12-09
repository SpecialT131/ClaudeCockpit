// StatsRefreshRequestTests.cs – Tests der Bitte um Nachzählen
// Zweck: Name und Inhalt, Größe (4 KiB + 1), Anzahl (51), Alter (2 min), Withdraw, Clear. Nur Temp-Ordner.
// Stand: 2026-12-02
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsRefreshRequestTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cockpit-bitte-" + Guid.NewGuid().ToString("N"), "requests");
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_dir)!, true); } catch (IOException) { }
    }

    [Fact]
    public void Write_NameUndInhalt()
    {
        var path = StatsRefreshRequest.Write(_dir, Now);
        Assert.Equal(_dir, Path.GetDirectoryName(path));
        Assert.Matches(new Regex("^" + Now.UtcTicks + "-[0-9a-f]{32}\\.json$"), Path.GetFileName(path));
        Assert.Equal("{\"version\":1,\"at\":\"2026-12-02T12:00:00Z\"}", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void TakeAll_LiefertUndLoescht_AeltesteZuerst()
    {
        StatsRefreshRequest.Write(_dir, Now.AddSeconds(-5));
        StatsRefreshRequest.Write(_dir, Now.AddSeconds(-20));
        var taken = StatsRefreshRequest.TakeAll(_dir, Now);
        Assert.Equal([Now.AddSeconds(-20), Now.AddSeconds(-5)], taken);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void TakeAll_OhneOrdner_IstLeer()
    {
        Assert.Empty(StatsRefreshRequest.TakeAll(_dir, Now));
    }

    [Fact]
    public void ZuGrosseDatei_WirdGeloeschtOhneZuLiefern()
    {
        Directory.CreateDirectory(_dir);
        var head = "{\"version\":1,\"at\":\"2026-12-02T12:00:00Z\"}";
        var big = Path.Combine(_dir, Now.UtcTicks + "-big.json");
        File.WriteAllText(big, head + new string(' ', StatsRefreshRequest.MaxBytes + 1 - head.Length));
        Assert.Equal(StatsRefreshRequest.MaxBytes + 1, new FileInfo(big).Length);
        Assert.Empty(StatsRefreshRequest.TakeAll(_dir, Now));
        Assert.False(File.Exists(big));
    }

    [Fact]
    public void ExaktVierKiB_WirdGelesen()
    {
        Directory.CreateDirectory(_dir);
        var head = "{\"version\":1,\"at\":\"2026-12-02T12:00:00Z\"}";
        File.WriteAllText(Path.Combine(_dir, Now.UtcTicks + "-ok.json"), head + new string(' ', StatsRefreshRequest.MaxBytes - head.Length));
        Assert.Single(StatsRefreshRequest.TakeAll(_dir, Now));
    }

    [Fact]
    public void EinundfuenfzigDateien_AelteresteDarueberGeloeschtOhneZuLesen()
    {
        for (var i = 0; i < 51; i++) StatsRefreshRequest.Write(_dir, Now.AddSeconds(-60 + i));
        var taken = StatsRefreshRequest.TakeAll(_dir, Now);
        Assert.Equal(50, taken.Count);
        Assert.DoesNotContain(Now.AddSeconds(-60), taken);   // die älteste fiel weg
        Assert.Contains(Now.AddSeconds(-10), taken);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void AelterAlsZweiMinuten_WirdGeloeschtNichtGeliefert()
    {
        StatsRefreshRequest.Write(_dir, Now.AddMinutes(-2).AddSeconds(-1));
        StatsRefreshRequest.Write(_dir, Now.AddMinutes(-2));
        var taken = StatsRefreshRequest.TakeAll(_dir, Now);
        Assert.Equal([Now.AddMinutes(-2)], taken);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void KaputteDatei_WirdGeloeschtNichtGeliefert()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "x.json"), "kein json");
        Assert.Empty(StatsRefreshRequest.TakeAll(_dir, Now));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Withdraw_ZiehtZurueck_NachTakeAllFalseOhneAusnahme()
    {
        var path = StatsRefreshRequest.Write(_dir, Now);
        Assert.True(StatsRefreshRequest.Withdraw(path));
        Assert.False(File.Exists(path));
        var again = StatsRefreshRequest.Write(_dir, Now);
        StatsRefreshRequest.TakeAll(_dir, Now);
        Assert.False(StatsRefreshRequest.Withdraw(again));
        Assert.False(StatsRefreshRequest.Withdraw(Path.Combine(_dir, "gibt-es-nicht", "x.json")));
    }

    [Fact]
    public void Clear_LoeschtAlles_AuchOhneOrdner()
    {
        StatsRefreshRequest.Clear(_dir);
        StatsRefreshRequest.Write(_dir, Now);
        StatsRefreshRequest.Write(_dir, Now);
        StatsRefreshRequest.Clear(_dir);
        Assert.Empty(Directory.GetFiles(_dir));
    }
}
