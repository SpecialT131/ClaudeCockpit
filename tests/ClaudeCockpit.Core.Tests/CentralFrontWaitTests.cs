// CentralFrontWaitTests.cs – Entscheidung der Zentrale beim Nach-vorn-Holen eines Cockpits
// Stand: 2026-11-22
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralFrontWaitTests
{
    /// <summary>Künstliche Schritte: Vordergrund als Funktion der Zeit, Weg (a) wirkt auf Wunsch nach einer Verzögerung.</summary>
    private sealed class Fake
    {
        public long Now;
        public Func<long, ForegroundHolder> Holder = _ => ForegroundHolder.Central;
        public bool SendOk = true;
        public CentralFrontForce ForceResult = CentralFrontForce.Called;
        public long? TargetAfterForceMs;
        public int Sends;
        public int Samples;
        public int Forces;
        public long? ForcedAt;

        public CentralFrontSteps Steps => new(
            SendFront: () => { Sends++; return SendOk; },
            Foreground: () =>
            {
                Samples++;
                if (ForcedAt is { } at && TargetAfterForceMs is { } after && Now >= at + after) return ForegroundHolder.Target;
                return Holder(Now);
            },
            Force: () => { Forces++; ForcedAt = Now; return ForceResult; },
            NowMs: () => Now,
            Delay: (span, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                Now += (long)Math.Ceiling(span.TotalMilliseconds);
                return Task.CompletedTask;
            });
    }

    private static Task<CentralFrontResult> Run(Fake fake, CancellationToken ct = default) =>
        CentralFrontWait.RunAsync(fake.Steps, ct);

    [Fact]
    public async Task Ziel_sofort_vorn_ohne_Warten_und_ohne_Weg_a()
    {
        var fake = new Fake { Holder = _ => ForegroundHolder.Target };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.ViaMessage, r.Outcome);
        Assert.True(r.Front);
        Assert.Equal(0, r.WaitedMs);
        Assert.Equal(1, fake.Sends);
        Assert.Equal(0, fake.Forces);
        Assert.Null(r.FailureText);
    }

    [Fact]
    public async Task Ziel_spaet_in_der_Frist_vorn_sobald_es_kommt()
    {
        var fake = new Fake { Holder = t => t >= 200 ? ForegroundHolder.Target : ForegroundHolder.Central };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.ViaMessage, r.Outcome);
        Assert.InRange(r.WaitedMs, 200, 215);   // beim ersten Abfragen nach dem Kommen, nicht erst am Ende der Frist
        Assert.Equal(0, fake.Forces);
    }

    [Fact]
    public async Task Ziel_nie_vorn_Zentrale_vorn_Weg_a_nach_der_Frist_und_Nachpruefung()
    {
        var fake = new Fake { TargetAfterForceMs = 6 };   // X1: Weg (a) im Median nach 6 ms vorn
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.ViaForce, r.Outcome);
        Assert.True(r.Front);
        Assert.Equal(1, fake.Forces);
        Assert.InRange(fake.ForcedAt!.Value, 300, 315);
        Assert.InRange(r.WaitedMs, 300, 315);
        Assert.InRange(r.RecheckMs, 6, 30);
        Assert.Null(r.FailureText);
    }

    [Fact]
    public async Task Ziel_kurz_vorn_dann_die_Zentrale_vorn_kein_Weg_a()
    {
        // Wettlauf der Läufe 1–3: das Ziel kommt nach ≈ 30 ms, das „◈ Zentrale“ des Ziels holt nach 38–170 ms die Zentrale.
        var fake = new Fake { Holder = t => t is >= 30 and < 170 ? ForegroundHolder.Target : ForegroundHolder.Central };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.ViaMessage, r.Outcome);
        Assert.InRange(r.WaitedMs, 30, 45);
        Assert.Equal(0, fake.Forces);   // die Zentrale nimmt sich den Vordergrund nicht wieder weg
    }

    [Fact]
    public async Task Zentrale_verliert_den_Vordergrund_an_ein_drittes_Fenster_kein_Weg_a()
    {
        var fake = new Fake { Holder = t => t >= 100 ? ForegroundHolder.Other : ForegroundHolder.Central };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.NotForcedOther, r.Outcome);
        Assert.False(r.Front);
        Assert.Equal(0, fake.Forces);
        Assert.InRange(r.WaitedMs, 300, 315);
        Assert.NotNull(r.FailureText);
    }

    [Fact]
    public async Task Kein_Fenster_vorn_am_Ende_der_Frist_kein_Weg_a()
    {
        // Bleibt der Vordergrund leer, fragt die Zentrale bis Recheck (100 ms) weiter und gibt dann auf.
        var fake = new Fake { Holder = t => t >= 290 ? ForegroundHolder.None : ForegroundHolder.Central };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.NotForcedNone, r.Outcome);
        Assert.Equal(0, fake.Forces);
        Assert.InRange(fake.Now, 400, 415);
        Assert.InRange(r.WaitedMs, 400, 415);
    }

    [Fact]
    public async Task Kurz_kein_Fenster_am_Ende_dann_das_Ziel_vorn()
    {
        // GetForegroundWindow liefert während eines Wechsels 0; das Ziel kommt kurz nach der Frist.
        var fake = new Fake
        {
            Holder = t => t switch { < 290 => ForegroundHolder.Central, < 305 => ForegroundHolder.None, _ => ForegroundHolder.Target },
        };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.ViaMessage, r.Outcome);
        Assert.Equal(0, fake.Forces);
        Assert.InRange(r.WaitedMs, 305, 330);
        Assert.Null(r.FailureText);
    }

    [Fact]
    public async Task Kurz_kein_Fenster_am_Ende_dann_die_Zentrale_vorn_Weg_a()
    {
        var fake = new Fake
        {
            Holder = t => t is >= 290 and < 310 ? ForegroundHolder.None : ForegroundHolder.Central,
            TargetAfterForceMs = 6,
        };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.ViaForce, r.Outcome);
        Assert.Equal(1, fake.Forces);
        Assert.InRange(fake.ForcedAt!.Value, 310, 330);
    }

    [Fact]
    public async Task Kurz_kein_Fenster_am_Ende_dann_ein_anderes_Fenster_kein_Weg_a()
    {
        var fake = new Fake { Holder = t => t switch { < 290 => ForegroundHolder.Central, < 310 => ForegroundHolder.None, _ => ForegroundHolder.Other } };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.NotForcedOther, r.Outcome);
        Assert.Equal(0, fake.Forces);
    }

    [Fact]
    public async Task Front_nicht_gesendet_und_kurz_kein_Fenster_dann_die_Zentrale_Weg_a()
    {
        var fake = new Fake { SendOk = false, Holder = t => t < 20 ? ForegroundHolder.None : ForegroundHolder.Central, TargetAfterForceMs = 0 };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.ViaForce, r.Outcome);
        Assert.InRange(fake.ForcedAt!.Value, 20, 45);
    }

    [Fact]
    public async Task Drittes_Fenster_in_der_Frist_und_am_Ende_wieder_die_Zentrale_Weg_a()
    {
        // Maßgeblich ist der Vordergrund am Ende der Frist, nicht ein Wechsel dazwischen.
        var fake = new Fake
        {
            Holder = t => t is >= 50 and < 200 ? ForegroundHolder.Other : ForegroundHolder.Central,
            TargetAfterForceMs = 0,
        };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.ViaForce, r.Outcome);
        Assert.Equal(1, fake.Forces);
    }

    [Fact]
    public async Task Nachpruefung_nach_Weg_a_ohne_Wirkung_endet_nach_100_ms()
    {
        var fake = new Fake();
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.NotAfterForce, r.Outcome);
        Assert.False(r.Front);
        Assert.Equal(1, fake.Forces);
        Assert.InRange(r.RecheckMs, 100, 115);
        Assert.InRange(fake.Now, 400, 430);
    }

    [Fact]
    public async Task Weg_a_abgelehnt_ohne_Nachpruefung()
    {
        var fake = new Fake { ForceResult = CentralFrontForce.Refused };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.Refused, r.Outcome);
        Assert.Equal(0, r.RecheckMs);
        Assert.InRange(fake.Now, 300, 315);
    }

    [Theory]
    [InlineData(CentralFrontForce.Gone, CentralFrontOutcome.Gone)]
    [InlineData(CentralFrontForce.Hidden, CentralFrontOutcome.Hidden)]
    public async Task Fenster_weg_oder_ausgeblendet(CentralFrontForce force, CentralFrontOutcome expected)
    {
        var fake = new Fake { ForceResult = force };
        var r = await Run(fake);
        Assert.Equal(expected, r.Outcome);
        Assert.False(r.Front);
        Assert.Equal(1, fake.Forces);
    }

    [Fact]
    public async Task Front_nicht_gesendet_und_die_Zentrale_vorn_sofort_Weg_a()
    {
        var fake = new Fake { SendOk = false, TargetAfterForceMs = 0 };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.ViaForce, r.Outcome);
        Assert.False(r.Sent);
        Assert.Equal(0, r.WaitedMs);
    }

    [Fact]
    public async Task Front_nicht_gesendet_und_ein_anderes_Fenster_vorn_kein_Weg_a()
    {
        var fake = new Fake { SendOk = false, Holder = _ => ForegroundHolder.Other };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.NotForcedOther, r.Outcome);
        Assert.Equal(0, fake.Forces);
        Assert.Equal(0, r.WaitedMs);
    }

    [Fact]
    public async Task Front_nicht_gesendet_und_das_Ziel_schon_vorn_kein_Weg_a()
    {
        var fake = new Fake { SendOk = false, Holder = _ => ForegroundHolder.Target };
        var r = await Run(fake);
        Assert.Equal(CentralFrontOutcome.ViaMessage, r.Outcome);
        Assert.Equal(0, fake.Forces);
    }

    [Fact]
    public async Task Abfrage_alle_15_ms_hoechstens_30_Abfragen()
    {
        var fake = new Fake();   // Ziel nie vorn, Weg (a) ohne Wirkung: der längste Weg
        await Run(fake);
        Assert.InRange(fake.Samples, 20, 30);   // 300/15 + 100/15 und je eine Probe am Anfang
    }

    [Fact]
    public async Task Abbruch_ueber_das_Token()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var fake = new Fake();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(fake, cts.Token));
        Assert.Equal(0, fake.Forces);
    }

    [Fact]
    public void Protokollzeile_nur_bei_Fehlschlag_fester_Text_mit_Zahlen()
    {
        Assert.Null(new CentralFrontResult(CentralFrontOutcome.ViaMessage, true, 30).FailureText);
        Assert.Null(new CentralFrontResult(CentralFrontOutcome.ViaForce, true, 300, 15).FailureText);
        Assert.Equal("nach vorn nicht gelungen: Ziel in 300 ms nicht vorn, am Ende ein anderes Fenster vorn; Weg (a) nicht versucht (R9-5).",
            new CentralFrontResult(CentralFrontOutcome.NotForcedOther, true, 300).FailureText);
        Assert.Equal("nach vorn nicht gelungen: Ziel in 301 ms nicht vorn, am Ende kein Fenster vorn; Weg (a) nicht versucht (R9-5).",
            new CentralFrontResult(CentralFrontOutcome.NotForcedNone, true, 301).FailureText);
        Assert.Equal("nach vorn nicht gelungen: Ziel in 300 ms nicht vorn; Weg (a): SetForegroundWindow abgelehnt.",
            new CentralFrontResult(CentralFrontOutcome.Refused, true, 300).FailureText);
        Assert.Equal("nach vorn nicht gelungen: Ziel in 300 ms nicht vorn; Weg (a): SetForegroundWindow angenommen, nach 105 ms nicht vorn.",
            new CentralFrontResult(CentralFrontOutcome.NotAfterForce, true, 300, 105).FailureText);
        Assert.Equal("nach vorn nicht gelungen: Ziel in 300 ms nicht vorn; Fenster gehört nicht mehr dem Cockpit, Weg (a) nicht versucht.",
            new CentralFrontResult(CentralFrontOutcome.Gone, true, 300).FailureText);
        Assert.Equal("nach vorn nicht gelungen: Ziel in 300 ms nicht vorn; Fenster ausgeblendet (das Cockpit schließt), Weg (a) nicht versucht.",
            new CentralFrontResult(CentralFrontOutcome.Hidden, true, 300).FailureText);
        Assert.Equal("nach vorn nicht gelungen: Befehl front nicht gesendet, Ziel nicht vorn, am Ende ein anderes Fenster vorn; Weg (a) nicht versucht (R9-5).",
            new CentralFrontResult(CentralFrontOutcome.NotForcedOther, false, 0).FailureText);
    }

    [Theory]
    [InlineData(0L, 100L, 200L, ForegroundHolder.None)]
    [InlineData(100L, 100L, 200L, ForegroundHolder.Target)]
    [InlineData(200L, 100L, 200L, ForegroundHolder.Central)]
    [InlineData(300L, 100L, 200L, ForegroundHolder.Other)]   // anderes Fenster der Zentrale (Fenster „Aufgaben“, Ordnerdialog) oder fremd
    [InlineData(300L, 100L, 0L, ForegroundHolder.Other)]     // Hauptfenster unbekannt: nie „Zentrale“
    public void Einordnung_nur_das_Hauptfenster_zaehlt_als_Zentrale(long front, long target, long central, ForegroundHolder expected)
    {
        // Weg (a) nimmt dem Fenster „Aufgaben“ oder dem Ordnerdialog der Zentrale nie den Vordergrund.
        Assert.Equal(expected, CentralFrontWait.Classify(front, target, central));
    }

    [Fact]
    public void Frist_wie_P1_Takt_und_Nachpruefung_wie_R9_5()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(300), CentralFrontWait.Wait);
        Assert.Equal(TimeSpan.FromMilliseconds(15), CentralFrontWait.Step);
        Assert.Equal(TimeSpan.FromMilliseconds(100), CentralFrontWait.Recheck);
    }
}
