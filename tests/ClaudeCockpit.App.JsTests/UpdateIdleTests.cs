// UpdateIdleTests.cs – Tests für update-idle.js
// Zweck: Der Melder sendet update-idle-facts { promptEmpty, lastInputAt } nur in der Phase waitingIdle: sofort und dann je Takt (5000 ms),
//        nur bei Änderung von promptEmpty oder lastInputAt gegenüber dem zuletzt Gesendeten (das erste Mal immer). noteInput()
//        merkt nur die Zeit und sendet nie selbst. Ohne Eingabezeile (Zentrale) ist promptEmpty null. Ein Phasenwechsel stoppt den
//        Takt und vergisst das Gesendete, nicht die Eingabezeit. Uhr, Sperre und Takt sind eingespeist, kein Fenster nötig.
// Stand: 2026-12-17
namespace ClaudeCockpit.App.JsTests;

public sealed class UpdateIdleTests
{
    private const string Setup = """

        const sent = [];
        let clock = 1000;
        let lock = null;
        let timers = [];
        let nextId = 1;
        const make = (o = {}) => createUpdateIdleReporter({
          send: (type, fields) => sent.push([type, fields]),
          now: () => clock,
          readLock: () => { if (lock === 'throw') throw new Error('x'); return lock; },
          hasPrompt: true,
          setTimer: (fn, ms) => { const t = { id: nextId++, fn, ms }; timers.push(t); return t.id; },
          clearTimer: id => { timers = timers.filter(t => t.id !== id); },
          ...o,
        });
        const tick = () => { for (const t of [...timers]) t.fn(); };
        const view = phase => ({ enabled: true, phase });

        """;

    private static void Check(string body) => JsModule.Load("update-idle.js").Check(Setup + body);

    [Fact]
    public void Kein_Takt_ausser_waitingIdle() => Check("""
        const r = make();
        for (const phase of ['none', 'downloading', 'untrusted', 'ready', 'installing']) r.setView(view(phase));
        r.setView(null);
        r.setView(undefined);
        eq([timers.length, sent.length], [0, 0], 'kein Takt, nichts gesendet');
        r.noteInput();
        eq([timers.length, sent.length], [0, 0], 'noteInput startet nichts');
        """);

    [Fact]
    public void Sendet_sofort_und_nur_bei_Aenderung() => Check("""
        const r = make();
        r.setView(view('waitingIdle'));
        eq(sent, [['update-idle-facts', { promptEmpty: true, lastInputAt: null }]], 'sofort, das erste Mal immer');
        eq([timers.length, timers[0].ms], [1, 5000], 'Takt 5000 ms');
        tick(); tick();
        eq(sent.length, 1, 'unverändert: nichts');
        r.setView(view('waitingIdle'));
        eq([timers.length, sent.length], [1, 1], 'weitere update-Nachrichten starten nichts neu');
        lock = 'prompt-not-empty';
        tick();
        eq(sent.at(-1), ['update-idle-facts', { promptEmpty: false, lastInputAt: null }], 'Zeile nicht leer');
        lock = 'menu-open';
        tick();
        eq(sent.length, 2, 'gleicher Wert false: nichts');
        lock = null;
        tick();
        eq(sent.at(-1)[1].promptEmpty, true, 'wieder leer');
        lock = 'throw';
        tick();
        eq(sent.at(-1)[1].promptEmpty, false, 'Lesefehler zählt als nicht leer');
        """);

    [Fact]
    public void NoteInput_setzt_lastInputAt() => Check("""
        const r = make();
        r.setView(view('waitingIdle'));
        clock = 2500;
        r.noteInput();
        eq(sent.length, 1, 'noteInput sendet nicht selbst');
        tick();
        eq(sent.at(-1), ['update-idle-facts', { promptEmpty: true, lastInputAt: 2500 }], 'Änderung nur von lastInputAt löst das Senden aus');
        tick();
        eq(sent.length, 2, 'unverändert: nichts');
        clock = 2600;
        r.noteInput(); r.noteInput();
        tick();
        eq([sent.length, sent.at(-1)[1].lastInputAt], [3, 2600], 'mehrere Eingaben, ein Senden je Takt');
        """);

    [Fact]
    public void Ohne_Eingabezeile_promptEmpty_null() => Check("""
        const r = make({ hasPrompt: false, readLock: () => { throw new Error('nie gelesen'); } });
        r.setView(view('waitingIdle'));
        eq(sent, [['update-idle-facts', { promptEmpty: null, lastInputAt: null }]], 'null');
        clock = 4000;
        r.noteInput();
        tick();
        eq(sent.at(-1), ['update-idle-facts', { promptEmpty: null, lastInputAt: 4000 }], 'nur die Zeit ändert sich');
        const viaFn = make({ hasPrompt: () => false });
        viaFn.setView(view('waitingIdle'));
        eq(sent.at(-1)[1].promptEmpty, null, 'hasPrompt als Funktion');
        """);

    [Fact]
    public void Phasenwechsel_stoppt_und_vergisst() => Check("""
        const r = make();
        clock = 3000;
        r.noteInput(); // vor dem Warten: die Zeit bleibt gemerkt
        r.setView(view('waitingIdle'));
        eq(sent.at(-1)[1], { promptEmpty: true, lastInputAt: 3000 }, 'gemerkte Zeit ist dabei');
        r.setView(view('ready'));
        eq(timers.length, 0, 'Takt gestoppt');
        tick();
        eq(sent.length, 1, 'kein Senden mehr');
        r.setView(view('waitingIdle'));
        eq([sent.length, timers.length], [2, 1], 'erneut: wieder sofort, auch bei gleichen Werten (Gesendetes vergessen)');
        eq(sent.at(-1)[1], { promptEmpty: true, lastInputAt: 3000 }, 'Eingabezeit nicht vergessen');
        r.setView(null);
        eq(timers.length, 0, 'ohne Nachricht gestoppt');
        """);
}
