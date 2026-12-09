// ConfigSaveQueueTests.cs – Speichern der Farbwahl im Hintergrund: ein Lauf zur Zeit, die neueste Wahl gewinnt (ConfigSaveQueue)
// Zweck: Eine schnelle Folge von Farbwahlen speichert
//        zuletzt die neueste; ein wartender Wert wird vom neueren ersetzt; der Rückruf meldet je Speichern Wert, Grund und
//        ob schon ein neuerer wartet (nur dann zeigt der Host keinen Hinweis). Speichern und Rückruf sind Platzhalter, kein
//        Dateisystem.
// Stand: 2026-10-26
using System.Collections.Concurrent;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Tests;

public sealed class ConfigSaveQueueTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Schnelle_Folge_speichert_zuletzt_den_neuesten_Wert()
    {
        using var gate = new ManualResetEventSlim(false);
        using var started = new ManualResetEventSlim(false);
        var saved = new ConcurrentQueue<string>();
        var done = new ConcurrentQueue<(string, string?, bool)>();
        var queue = new ConfigSaveQueue(v => { saved.Enqueue(v); started.Set(); gate.Wait(TimeSpan.FromSeconds(10)); return null; },
            (v, reason, superseded) => done.Enqueue((v, reason, superseded)));
        queue.Request("dark");
        Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
        queue.Request("light");
        queue.Request("system");
        gate.Set();
        await queue.WhenIdle().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(["dark", "system"], saved);
        Assert.Equal([("dark", (string?)null, true), ("system", (string?)null, false)], done);
    }

    [Fact]
    public async Task Ein_Wert_wird_einmal_gespeichert()
    {
        var saved = new ConcurrentQueue<string>();
        var done = new ConcurrentQueue<(string, string?, bool)>();
        var queue = new ConfigSaveQueue(v => { saved.Enqueue(v); return null; },
            (v, reason, superseded) => done.Enqueue((v, reason, superseded)));

        queue.Request("light");
        await queue.WhenIdle().WaitAsync(Wait);

        Assert.Equal(["light"], saved);
        Assert.Equal([("light", (string?)null, false)], done);
    }

    [Fact]
    public async Task Gescheitertes_Speichern_meldet_den_Grund()
    {
        var done = new ConcurrentQueue<(string, string?, bool)>();
        var queue = new ConfigSaveQueue(_ => "config.json: kein Zugriff",
            (v, reason, superseded) => done.Enqueue((v, reason, superseded)));

        queue.Request("dark");
        await queue.WhenIdle().WaitAsync(Wait);

        Assert.Equal([("dark", (string?)"config.json: kein Zugriff", false)], done);
    }

    [Fact]
    public async Task Ausnahme_beim_Speichern_hält_die_Schlange_nicht_an()
    {
        var saved = new ConcurrentQueue<string>();
        var done = new ConcurrentQueue<(string, string?, bool)>();
        var queue = new ConfigSaveQueue(v =>
            {
                if (v == "dark") throw new InvalidOperationException("kaputt");
                saved.Enqueue(v);
                return null;
            },
            (v, reason, superseded) => done.Enqueue((v, reason, superseded)));

        queue.Request("dark");
        await queue.WhenIdle().WaitAsync(Wait);
        queue.Request("light");
        await queue.WhenIdle().WaitAsync(Wait);

        Assert.Equal(["light"], saved);
        Assert.Equal([("dark", (string?)"Fehler InvalidOperationException", false), ("light", (string?)null, false)], done);
    }

    [Fact]
    public async Task Ausnahme_im_Rückruf_wird_verworfen_und_hält_die_Schlange_nicht_an()
    {
        var saved = new ConcurrentQueue<string>();
        var calls = 0;
        var queue = new ConfigSaveQueue(v => { saved.Enqueue(v); return null; },
            (_, _, _) => { Interlocked.Increment(ref calls); throw new InvalidOperationException("Rückruf kaputt"); });

        queue.Request("dark");
        await queue.WhenIdle().WaitAsync(Wait);
        queue.Request("light");
        await queue.WhenIdle().WaitAsync(Wait);

        Assert.Equal(["dark", "light"], saved);
        Assert.Equal(2, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task Anfrage_kehrt_sofort_zurück_und_speichert_auf_einem_anderen_Thread()
    {
        using var gate = new ManualResetEventSlim(false);
        using var started = new ManualResetEventSlim(false);
        var saveThread = -1;
        var queue = new ConfigSaveQueue(_ =>
            {
                saveThread = Environment.CurrentManagedThreadId;
                started.Set();
                gate.Wait(Wait);
                return null;
            },
            (_, _, _) => { });
        var testThread = Environment.CurrentManagedThreadId;

        queue.Request("dark");   // kehrt zurück, obwohl das Speichern am Tor wartet

        Assert.True(started.Wait(Wait));
        Assert.False(queue.WhenIdle().IsCompleted);
        gate.Set();
        await queue.WhenIdle().WaitAsync(Wait);
        Assert.NotEqual(testThread, saveThread);
    }

    [Fact]
    public void Ohne_Auftrag_ist_die_Schlange_frei()
    {
        var queue = new ConfigSaveQueue(_ => null, (_, _, _) => { });

        Assert.True(queue.WhenIdle().IsCompleted);
    }
}
