// AgentTickMeterTests.cs – Messung und Protokollzeile eines langsamen Agenten-Takts (Hänger-Diagnose, 2026-12-01)
// Zweck: Phasen des Takts (Poll mit Sperre, Läufen, Agenten, Hauptprotokoll, Teams, Rest; Artefakte,
//        Git, Senden, Ereignisse, Zustand, Automatik, Sitzungswechsel, Editor, Fenster), nur Teile ab 5 ms, der Anfang „Agenten-Takt dauerte ‹n› ms“
//        bleibt wörtlich; Schwelle 100 ms, Drossel 60 s, ab 1000 ms ohne Drossel. Dazu die Abschnitte,
//        die AgentTracker.Poll meldet, und das Warten auf seine Sperre.
// Stand: 2026-12-11
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Diagnostics;

namespace ClaudeCockpit.Core.Tests;

public sealed class AgentTickMeterTests
{
    private long _time;          // ms, Frequenz 1000
    private double _gcMs;
    private readonly List<string> _sections = [];
    private readonly AgentTickMeter _meter;

    public AgentTickMeterTests() =>
        _meter = new AgentTickMeter(_sections.Add, () => _time, 1000, () => TimeSpan.FromMilliseconds(_gcMs));

    private void Part(AgentTickPart part, long ms)
    {
        _meter.Enter(part);
        _time += ms;
    }

    [Fact]
    public void Zeile_mit_allen_Phasen_nur_Teile_ab_5_ms()
    {
        _meter.Begin();
        Part(AgentTickPart.Lock, 0);
        Part(AgentTickPart.Runs, 12);
        Part(AgentTickPart.Agents, 3700);
        Part(AgentTickPart.PollRest, 4);
        Part(AgentTickPart.MainTranscript, 60);
        Part(AgentTickPart.PollRest, 4);
        Part(AgentTickPart.Teams, 8);
        Part(AgentTickPart.PollRest, 2);
        Part(AgentTickPart.Artifacts, 1);
        Part(AgentTickPart.Git, 0);
        Part(AgentTickPart.Send, 9);
        Part(AgentTickPart.Events, 4);
        Part(AgentTickPart.State, 2);
        Part(AgentTickPart.Automation, 0);
        Part(AgentTickPart.SessionSwitch, 0);
        Part(AgentTickPart.Editor, 0);
        Part(AgentTickPart.Windows, 0);
        Assert.Equal(3806, _meter.End());
        Assert.Equal("Agenten-Takt dauerte 3806 ms (Poll 3790: Läufe 12, Agenten 3700, Hauptprotokoll 60, Teams 8, Rest 10; Senden 9; GC-Pausen 0).",
                     _meter.Describe());
    }

    [Fact]
    public void Alle_Teile_gross()
    {
        _meter.Begin();
        foreach (var part in Enum.GetValues<AgentTickPart>())
            Part(part, 10 + (int)part);
        _gcMs = 120.7;
        _meter.End();
        Assert.Equal("Agenten-Takt dauerte 255 ms (Poll 75: Sperre 10, Läufe 11, Agenten 12, Hauptprotokoll 13, Teams 14, Rest 15; "
                     + "Artefakte 16; Git 17; Senden 18; Ereignisse 19; Zustand 20; Automatik 21; Sitzungswechsel 22; Editor 23; Fenster 24; GC-Pausen 120).",
                     _meter.Describe());
    }

    [Fact]
    public void Viele_kleine_Teile_bleiben_weg_die_Pausen_nicht()
    {
        _meter.Begin();
        Part(AgentTickPart.Lock, 4);
        Part(AgentTickPart.Runs, 4);
        Part(AgentTickPart.Agents, 4);
        Part(AgentTickPart.Git, 4);
        _time += 100;   // zählt zum offenen Teil
        _meter.End();
        Assert.Equal("Agenten-Takt dauerte 116 ms (Poll 12; Git 104; GC-Pausen 0).", _meter.Describe());

        _meter.Begin();
        Part(AgentTickPart.Lock, 1);
        Assert.Equal(1, _meter.End());
        Assert.Equal("Agenten-Takt dauerte 1 ms (GC-Pausen 0).", _meter.Describe());   // der vorige Takt zählt nicht mit
    }

    [Fact]
    public void Wiederholtes_Betreten_zaehlt_zusammen_und_vor_Begin_und_nach_End_zaehlt_nichts()
    {
        _meter.Enter(AgentTickPart.Git);
        _time += 1000;
        _meter.Begin();
        Part(AgentTickPart.Send, 30);
        Part(AgentTickPart.Git, 7);
        Part(AgentTickPart.Send, 30);
        Assert.Equal(67, _meter.End());
        _time += 5000;
        _meter.Enter(AgentTickPart.Editor);
        _time += 5000;
        Assert.Equal("Agenten-Takt dauerte 67 ms (Git 7; Senden 60; GC-Pausen 0).", _meter.Describe());
    }

    [Fact]
    public void Jeder_Teil_meldet_seinen_Abschnitt()
    {
        _meter.Begin();
        _meter.Enter(AgentTickPart.Lock);
        _meter.Enter(AgentTickPart.Windows);
        Assert.Equal(["Agenten-Takt: Sperre", "Agenten-Takt: Fenster"], _sections);
    }

    [Fact]
    public void Messen_belegt_keinen_Speicher()
    {
        var meter = new AgentTickMeter(static _ => { });
        meter.Begin();
        meter.Enter(AgentTickPart.Lock);
        meter.End();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            meter.Begin();
            meter.Enter(AgentTickPart.Lock);
            meter.Enter(AgentTickPart.Runs);
            meter.Enter(AgentTickPart.Agents);
            meter.Enter(AgentTickPart.Windows);
            meter.End();
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Schwelle_und_Drossel()
    {
        var gate = new SlowTickGate();
        Assert.False(gate.ShouldLog(100, 0));          // erst über 100 ms
        Assert.True(gate.ShouldLog(101, 0));
        Assert.False(gate.ShouldLog(999, 59_999));     // höchstens eine je Minute …
        Assert.True(gate.ShouldLog(1000, 59_999));     // … aber ab 1000 ms jede
        Assert.True(gate.ShouldLog(17_000, 60_000));
        Assert.False(gate.ShouldLog(101, 119_999));    // jede Zeile beginnt die Minute neu
        Assert.True(gate.ShouldLog(101, 120_000));
    }

    // ── AgentTracker.Poll ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Poll_meldet_seine_Abschnitte_in_der_Reihenfolge_des_Takts()
    {
        using var tracker = new AgentTracker(clock: () => DateTimeOffset.UnixEpoch);
        _meter.Begin();
        tracker.Poll(_meter);
        Assert.Equal(["Agenten-Takt: Sperre", "Agenten-Takt: Läufe", "Agenten-Takt: Agenten", "Agenten-Takt: Poll-Rest",
                      "Agenten-Takt: Hauptprotokoll", "Agenten-Takt: Poll-Rest", "Agenten-Takt: Teams", "Agenten-Takt: Poll-Rest"], _sections);
        Assert.False(tracker.Poll());   // ohne Messer wie bisher
    }

    [Fact]
    public void Das_Warten_auf_die_Sperre_des_Trackers_wird_gemessen()
    {
        using var inside = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        var block = false;
        using var tracker = new AgentTracker(clock: () =>
        {
            if (Volatile.Read(ref block))
            {
                Volatile.Write(ref block, false);
                inside.Set();
                go.Wait(TimeSpan.FromSeconds(10));
            }
            return DateTimeOffset.UnixEpoch;
        });
        Volatile.Write(ref block, true);
        var holder = new Thread(() => tracker.Poll()) { IsBackground = true };   // hält die Sperre, bis go kommt
        holder.Start();
        Assert.True(inside.Wait(TimeSpan.FromSeconds(10)));

        using var waiting = new ManualResetEventSlim();
        var meter = new AgentTickMeter(section => { if (section == "Agenten-Takt: Sperre") waiting.Set(); });
        var poller = new Thread(() =>
        {
            meter.Begin();
            tracker.Poll(meter);
            meter.End();
        }) { IsBackground = true };
        poller.Start();
        var waited = waiting.Wait(TimeSpan.FromSeconds(10));
        Thread.Sleep(100);
        go.Set();   // vor jeder Prüfung: die Threads enden auch, wenn der Test scheitert
        Assert.True(poller.Join(TimeSpan.FromSeconds(10)));
        Assert.True(holder.Join(TimeSpan.FromSeconds(10)));
        Assert.True(waited);
        Assert.Matches(@"^Agenten-Takt dauerte \d+ ms \(Poll \d+: Sperre \d{2,}", meter.Describe());
    }
}
