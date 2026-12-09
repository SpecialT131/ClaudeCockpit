// RetryingLookupTests.cs – Endpfad des Arbeitsordners für Vorschau und Ordnersuche: Erfolg gemerkt, Fehlschlag höchstens
//                          alle 10 s erneut versucht, ein Abruf zur Zeit
// Stand: 2026-10-25
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class RetryingLookupTests
{
    private TimeSpan _now = TimeSpan.FromSeconds(100);
    private string? _result;
    private int _calls;
    private readonly List<int> _failures = [];
    private int _recovered;

    private RetryingLookup Lookup() =>
        new(() => { _calls++; return _result; }, () => _now, n => _failures.Add(n), () => _recovered++);

    [Fact]
    public void Erfolg_wird_gemerkt()
    {
        _result = @"\\?\C:\proj";
        var lookup = Lookup();
        Assert.Equal(0, _calls);   // erst beim ersten Bedarf
        Assert.Equal(@"\\?\C:\proj", lookup.Value);
        _result = null;
        _now += TimeSpan.FromHours(1);
        Assert.Equal(@"\\?\C:\proj", lookup.Value);
        Assert.Equal(1, _calls);
        Assert.Empty(_failures);
        Assert.Equal(0, _recovered);
    }

    [Fact]
    public void Fehlschlag_wird_höchstens_alle_10_s_erneut_versucht()
    {
        Assert.Equal(TimeSpan.FromSeconds(10), RetryingLookup.RetryInterval);
        var lookup = Lookup();
        Assert.Null(lookup.Value);
        Assert.Equal(1, _calls);
        _now += TimeSpan.FromMilliseconds(9999);
        Assert.Null(lookup.Value);                 // noch keine 10 s: kein Abruf
        Assert.Equal(1, _calls);
        _now += TimeSpan.FromMilliseconds(1);
        Assert.Null(lookup.Value);                 // 10 s: erneut versucht, wieder gescheitert
        Assert.Equal(2, _calls);
        Assert.Equal([1, 2], _failures);

        _result = @"\\?\C:\proj";                  // Laufwerk wieder erreichbar
        _now += TimeSpan.FromSeconds(5);
        Assert.Null(lookup.Value);                 // gilt erst beim nächsten fälligen Versuch
        Assert.Equal(2, _calls);
        _now += TimeSpan.FromSeconds(5);
        Assert.Equal(@"\\?\C:\proj", lookup.Value);
        Assert.Equal(3, _calls);
        Assert.Equal(1, _recovered);
        _result = null;
        _now += TimeSpan.FromMinutes(5);
        Assert.Equal(@"\\?\C:\proj", lookup.Value);   // der Erfolg bleibt
        Assert.Equal(3, _calls);
        Assert.Equal([1, 2], _failures);
    }

    [Fact]
    public void Ausnahme_des_Abrufs_zählt_als_Versuch()
    {
        var lookup = new RetryingLookup(() => { _calls++; throw new IOException("Laufwerk"); }, () => _now);
        Assert.Throws<IOException>(() => lookup.Value);
        Assert.Null(lookup.Value);                 // binnen 10 s kein neuer Versuch, keine Ausnahme
        Assert.Equal(1, _calls);
        _now += RetryingLookup.RetryInterval;
        Assert.Throws<IOException>(() => lookup.Value);
        Assert.Equal(2, _calls);
    }

    [Fact]
    public async Task Gleichzeitige_Aufrufer_warten_auf_denselben_Abruf()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var lookup = new RetryingLookup(() =>
        {
            Interlocked.Increment(ref _calls);
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return @"\\?\C:\proj";
        }, () => _now);
        var first = Task.Run(() => lookup.Value);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
        var second = Task.Run(() => lookup.Value);
        Assert.NotSame(second, await Task.WhenAny(second, Task.Delay(200)));   // wartet auf den laufenden Abruf
        release.Set();
        Assert.Equal(@"\\?\C:\proj", await first);
        Assert.Equal(@"\\?\C:\proj", await second);
        Assert.Equal(1, _calls);
    }

    [Fact]
    public void Rückrufe_null_sind_Fehler()
    {
        Assert.Throws<ArgumentNullException>(() => new RetryingLookup(null!, () => _now));
        Assert.Throws<ArgumentNullException>(() => new RetryingLookup(() => null, null!));
    }
}
