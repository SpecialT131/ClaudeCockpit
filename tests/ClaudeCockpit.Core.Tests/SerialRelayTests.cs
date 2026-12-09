// SerialRelayTests.cs – Übergabe in Reihenfolge an genau einen Verbraucher auf dem Thread-Pool
// Zweck: Alles kommt an, in der Reihenfolge eines Erzeugers, nie zwei Verbraucher zugleich; auch unter vielen gleichzeitigen
//        Erzeugern bleibt nichts liegen, ohne dass danach noch etwas eingereiht wird; ein
//        werfender Verbraucher hält die Übergabe nicht an.
// Stand: 2026-11-19
using System.Collections.Concurrent;
using ClaudeCockpit.Core.Logging;

namespace ClaudeCockpit.Core.Tests;

public sealed class SerialRelayTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Fact]
    public void Ein_Erzeuger_in_Reihenfolge_und_nie_zwei_Verbraucher()
    {
        const int Count = 20_000;
        var seen = new List<int>(Count);
        var active = 0;
        var maxActive = 0;
        using var done = new CountdownEvent(Count);
        var relay = new SerialRelay<int>(n =>
        {
            var now = Interlocked.Increment(ref active);
            if (now > Volatile.Read(ref maxActive)) Volatile.Write(ref maxActive, now);
            seen.Add(n);   // ohne Sperre: Es gibt nur einen Verbraucher zur Zeit
            Interlocked.Decrement(ref active);
            done.Signal();
        });
        for (var i = 0; i < Count; i++) relay.Post(i);
        Assert.True(done.Wait(Wait));
        Assert.Equal(Enumerable.Range(0, Count), seen);
        Assert.Equal(1, maxActive);
    }

    [Fact]
    public void Viele_Erzeuger_nichts_bleibt_liegen()
    {
        // Nach dem letzten Post kommt nichts mehr – trotzdem muss jede Nachricht ankommen. Viele kurze Runden, damit
        // Freigabe des Verbrauchers und neue Posts oft zusammenfallen.
        for (var round = 0; round < 200; round++)
        {
            const int Producers = 4, PerProducer = 50;
            var got = new ConcurrentDictionary<(int, int), byte>();
            var last = new int[Producers];
            var ordered = true;
            using var done = new CountdownEvent(Producers * PerProducer);
            var relay = new SerialRelay<(int Producer, int N)>(item =>
            {
                if (item.N != last[item.Producer]) ordered = false;   // je Erzeuger in Reihenfolge
                last[item.Producer] = item.N + 1;
                got[item] = 0;
                done.Signal();
            });
            Parallel.For(0, Producers, p =>
            {
                for (var n = 0; n < PerProducer; n++) relay.Post((p, n));
            });
            Assert.True(done.Wait(Wait), $"Runde {round}: {got.Count} von {Producers * PerProducer} angekommen");
            Assert.True(ordered, $"Runde {round}: Reihenfolge eines Erzeugers verletzt");
        }
    }

    [Fact]
    public void Post_kurz_vor_der_Freigabe_bleibt_nicht_liegen()
    {
        var seen = new ConcurrentQueue<int>();
        SerialRelay<int>? relay = null;
        var injected = 0;
        relay = new SerialRelay<int>(seen.Enqueue)
        {
            BeforeRelease = () =>
            {
                if (Interlocked.Exchange(ref injected, 1) == 0) relay!.Post(2);
            },
        };
        relay.Post(1);
        Assert.True(SpinWait.SpinUntil(() => seen.Count == 2, Wait), $"angekommen: {seen.Count}");
        Assert.Equal([1, 2], seen);
    }

    [Fact]
    public void Werfender_Verbraucher_haelt_nicht_an()
    {
        var seen = new ConcurrentQueue<int>();
        using var done = new CountdownEvent(3);
        var relay = new SerialRelay<int>(n =>
        {
            done.Signal();
            if (n == 1) throw new InvalidOperationException("Prüfung");
            seen.Enqueue(n);
        });
        relay.Post(1);
        relay.Post(2);
        relay.Post(3);
        Assert.True(done.Wait(Wait));
        SpinWait.SpinUntil(() => seen.Count == 2, Wait);
        Assert.Equal([2, 3], seen);
        Assert.Throws<ArgumentNullException>(() => new SerialRelay<int>(null!));
    }
}
