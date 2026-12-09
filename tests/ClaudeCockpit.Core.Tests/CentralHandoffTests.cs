// CentralHandoffTests.cs – Entscheidung beim Start der Zentrale (CentralHandoff)
// Stand: 2026-11-20
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralHandoffTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Late = TimeSpan.FromSeconds(6);

    private const CentralMutexState Acquired = CentralMutexState.Acquired;
    private const CentralMutexState Held = CentralMutexState.Held;
    private const CentralMutexState Failed = CentralMutexState.Failed;

    private static CockpitStatus Entry(string kind, int pid, long started, long hwnd) => new(
        kind, pid, started, hwnd, null, null, null, null, CockpitStates.Idle, null, null, null, null, null, null, null, 0,
        null, null, T0);

    private static CockpitStatus Central(int pid = 4711, long started = 1795131900000, long hwnd = 0x1234) =>
        Entry(CockpitStatusKinds.Central, pid, started, hwnd);

    // ---------- Decide ----------

    [Fact]
    public void Konstanten_des_Zweitstarts()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), CentralHandoff.MaxWait);
        Assert.Equal(TimeSpan.FromMilliseconds(100), CentralHandoff.PollInterval);
    }

    [Fact]
    public void Mutex_angelegt_heisst_starten_auch_mit_Statusdatei()
    {
        Assert.Equal(new CentralHandoffDecision.Start(), CentralHandoff.Decide(Acquired, null, TimeSpan.Zero));
        // Eine (veraltete) Datei der Art central zählt nicht, wenn der Mutex frei war; auch nicht nach der Frist und nicht
        // nach einem gescheiterten Weiterreichen.
        Assert.IsType<CentralHandoffDecision.Start>(CentralHandoff.Decide(Acquired, Central(), TimeSpan.Zero));
        Assert.IsType<CentralHandoffDecision.Start>(CentralHandoff.Decide(Acquired, null, TimeSpan.FromSeconds(30)));
        Assert.IsType<CentralHandoffDecision.Start>(CentralHandoff.Decide(Acquired, Central(), Late, forwardFailed: true));
    }

    [Fact]
    public void Laufende_Zentrale_mit_Fenster_bekommt_den_Befehl()
    {
        Assert.Equal(new CentralHandoffDecision.Forward(4711, 0x1234), CentralHandoff.Decide(Held, Central(), TimeSpan.Zero));
        var late = CentralHandoff.Decide(Held, Central(pid: 99, hwnd: 0x7FFF_FFFF_0001), TimeSpan.FromSeconds(4.9));
        Assert.Equal(new CentralHandoffDecision.Forward(99, 0x7FFF_FFFF_0001), late);
        // Kommt die Datei erst nach der Frist an (das Lesen dauerte), gilt sie beim ersten Versuch trotzdem.
        Assert.IsType<CentralHandoffDecision.Forward>(CentralHandoff.Decide(Held, Central(), Late));
    }

    [Theory]
    [InlineData(-1.0)]          // Uhr springt: zählt wie 0
    [InlineData(0.0)]
    [InlineData(0.1)]
    [InlineData(4.999)]
    public void Ohne_Statusdatei_bis_fuenf_Sekunden_warten(double seconds)
    {
        Assert.Equal(new CentralHandoffDecision.Wait(), CentralHandoff.Decide(Held, null, TimeSpan.FromSeconds(seconds)));
        Assert.Equal(new CentralHandoffDecision.Wait(), CentralHandoff.Decide(Held, null, TimeSpan.FromSeconds(seconds), forwardFailed: true));
    }

    [Theory]
    [InlineData(5.0)]
    [InlineData(5.001)]
    [InlineData(60.0)]
    public void Ab_fuenf_Sekunden_ohne_Statusdatei_aufgeben(double seconds)
    {
        Assert.Equal(new CentralHandoffDecision.GiveUp(), CentralHandoff.Decide(Held, null, TimeSpan.FromSeconds(seconds)));
        Assert.Equal(new CentralHandoffDecision.GiveUp(), CentralHandoff.Decide(Held, null, TimeSpan.FromSeconds(seconds), forwardFailed: true));
    }

    [Fact]
    public void Grenze_genau_fuenf_Sekunden()
    {
        var justBefore = CentralHandoff.MaxWait - TimeSpan.FromTicks(1);
        Assert.IsType<CentralHandoffDecision.Wait>(CentralHandoff.Decide(Held, null, justBefore));
        Assert.IsType<CentralHandoffDecision.GiveUp>(CentralHandoff.Decide(Held, null, CentralHandoff.MaxWait));
        Assert.IsType<CentralHandoffDecision.Forward>(CentralHandoff.Decide(Held, Central(), justBefore, forwardFailed: true));
        Assert.IsType<CentralHandoffDecision.GiveUp>(CentralHandoff.Decide(Held, Central(), CentralHandoff.MaxWait, forwardFailed: true));
    }

    [Fact]
    public void Eintraege_ohne_Fenster_oder_anderer_Art_zaehlen_nicht()
    {
        foreach (var useless in new[]
                 {
                     Entry(CockpitStatusKinds.Session, 4711, 1795131900000, 0x1234),   // ein Cockpit, nicht die Zentrale
                     Central(hwnd: 0),                                               // Fenster noch nicht da
                     Entry("neu", 4711, 1795131900000, 0x1234),                      // unbekannte Art
                     Entry("Central", 4711, 1795131900000, 0x1234),                  // Schreibweise zählt
                 })
        {
            Assert.IsType<CentralHandoffDecision.Wait>(CentralHandoff.Decide(Held, useless, TimeSpan.FromSeconds(1)));
            Assert.IsType<CentralHandoffDecision.GiveUp>(CentralHandoff.Decide(Held, useless, TimeSpan.FromSeconds(5)));
            Assert.IsType<CentralHandoffDecision.Start>(CentralHandoff.Decide(Failed, useless, TimeSpan.FromSeconds(1)));
        }
    }

    // ---------- nach einem gescheiterten Weiterreichen weiterfragen (höchstens 5 s insgesamt) ----------

    [Fact]
    public void Gescheitertes_Weiterreichen_fragt_bis_fuenf_Sekunden_weiter()
    {
        // Die Zentrale antwortet weiter (ihre Datei steht noch): erneut weiterreichen, solange die Frist läuft.
        Assert.IsType<CentralHandoffDecision.Forward>(CentralHandoff.Decide(Held, Central(), TimeSpan.FromSeconds(0.4), forwardFailed: true));
        Assert.IsType<CentralHandoffDecision.Forward>(CentralHandoff.Decide(Held, Central(), TimeSpan.FromSeconds(4.9), forwardFailed: true));
        // Ihre Datei ist weg, der Mutex noch nicht frei (sie schließt gerade): warten, dann übernehmen (Mutex angelegt).
        Assert.IsType<CentralHandoffDecision.Wait>(CentralHandoff.Decide(Held, null, TimeSpan.FromSeconds(1), forwardFailed: true));
        Assert.IsType<CentralHandoffDecision.Start>(CentralHandoff.Decide(Acquired, null, TimeSpan.FromSeconds(1.2), forwardFailed: true));
        // Eine andere lebende Zentrale (etwa ein Zweitstart, der übernommen hat) bekommt den Befehl.
        Assert.Equal(new CentralHandoffDecision.Forward(77, 0x77),
            CentralHandoff.Decide(Held, Central(pid: 77, hwnd: 0x77), TimeSpan.FromSeconds(2), forwardFailed: true));
        // Nach der Frist: nicht noch einmal an ein Fenster, das den Befehl schon nicht nahm – aufgeben.
        Assert.Equal(new CentralHandoffDecision.GiveUp(), CentralHandoff.Decide(Held, Central(), Late, forwardFailed: true));
        Assert.Equal(new CentralHandoffDecision.GiveUp(), CentralHandoff.Decide(Failed, Central(), Late, forwardFailed: true));
    }

    // ---------- Ausnahme beim Anlegen des Mutex ----------

    [Fact]
    public void Ausnahme_beim_Mutex_reicht_an_eine_lebende_Zentrale_weiter()
    {
        // Ein gleichnamiges Objekt besteht wahrscheinlich (Zugriff verweigert, andere Art): nie eine zweite Zentrale neben einer
        // lebenden, auch nach der Frist nicht (erster Versuch).
        Assert.Equal(new CentralHandoffDecision.Forward(4711, 0x1234), CentralHandoff.Decide(Failed, Central(), TimeSpan.Zero));
        Assert.IsType<CentralHandoffDecision.Forward>(CentralHandoff.Decide(Failed, Central(), Late));
        Assert.IsType<CentralHandoffDecision.Forward>(CentralHandoff.Decide(Failed, Central(), TimeSpan.FromSeconds(3), forwardFailed: true));
    }

    [Fact]
    public void Ausnahme_beim_Mutex_ohne_lebende_Zentrale_oeffnet()
    {
        // Ohne Eintrag einer Zentrale öffnet dieser Start sofort (ohne Mutex): keine Zentrale wäre schlimmer als zwei.
        Assert.Equal(new CentralHandoffDecision.Start(), CentralHandoff.Decide(Failed, null, TimeSpan.Zero));
        Assert.IsType<CentralHandoffDecision.Start>(CentralHandoff.Decide(Failed, null, Late));
        Assert.IsType<CentralHandoffDecision.Start>(CentralHandoff.Decide(Failed, null, TimeSpan.FromSeconds(1), forwardFailed: true));
    }

    [Fact]
    public void Unbekannter_Zustand_des_Mutex_gilt_als_belegt()
    {
        // Wirft nie; ein Wert außerhalb der Liste öffnet kein zweites Fenster.
        var unknown = (CentralMutexState)99;
        Assert.IsType<CentralHandoffDecision.Wait>(CentralHandoff.Decide(unknown, null, TimeSpan.Zero));
        Assert.IsType<CentralHandoffDecision.GiveUp>(CentralHandoff.Decide(unknown, null, Late));
        Assert.IsType<CentralHandoffDecision.Forward>(CentralHandoff.Decide(unknown, Central(), TimeSpan.Zero));
    }

    // ---------- FindCentral ----------

    [Fact]
    public void FindCentral_nimmt_die_juengste_Zentrale_mit_Fenster()
    {
        Assert.Null(CentralHandoff.FindCentral([]));
        var session = Entry(CockpitStatusKinds.Session, 10, 1795131800000, 0x10);
        Assert.Null(CentralHandoff.FindCentral([session]));
        Assert.Null(CentralHandoff.FindCentral([session, Central(hwnd: 0)]));

        var older = Central(pid: 20, started: 1795131800000, hwnd: 0x20);
        var newer = Central(pid: 30, started: 1795131900000, hwnd: 0x30);
        var withoutWindow = Central(pid: 40, started: 1795132000000, hwnd: 0);
        Assert.Same(newer, CentralHandoff.FindCentral([older, session, newer, withoutWindow]));
        Assert.Same(newer, CentralHandoff.FindCentral([newer, older]));   // Reihenfolge der Liste zählt nicht
        // Gleiche Startzeit: die größere Nummer (wie die Ordnung von CockpitStatusStore.ReadAll).
        var twin = Central(pid: 31, started: 1795131900000, hwnd: 0x31);
        Assert.Same(twin, CentralHandoff.FindCentral([newer, twin]));
        Assert.Same(twin, CentralHandoff.FindCentral([twin, newer]));
        Assert.Throws<ArgumentNullException>(() => CentralHandoff.FindCentral(null!));
    }

    // ---------- OwnStatus ----------

    [Fact]
    public void Eintrag_der_Zentrale_ohne_Sitzung()
    {
        var own = CentralHandoff.OwnStatus(4711, 1795131900000, 0x1234, T0);
        Assert.Equal(Central(), own);   // alle Felder der Sitzung null bzw. 0, Zustand idle
        Assert.Equal(CockpitStatusKinds.Central, own.Kind);
        Assert.Null(own.ClaudePid);
        Assert.Throws<ArgumentOutOfRangeException>(() => CentralHandoff.OwnStatus(0, 1, 0x1, T0));
        Assert.Throws<ArgumentOutOfRangeException>(() => CentralHandoff.OwnStatus(-3, 1, 0x1, T0));
        Assert.Throws<ArgumentOutOfRangeException>(() => CentralHandoff.OwnStatus(1, -1, 0x1, T0));
    }

    [Fact]
    public void Eintrag_der_Zentrale_ueber_die_Statusdatei_gefunden()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "central-handoff-" + Guid.NewGuid().ToString("N"));
        try
        {
            var own = CentralHandoff.OwnStatus(4711, 1795131900000, 0x1234, T0);
            Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(folder, own));
            Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(folder, Entry(CockpitStatusKinds.Session, 12, 1795131000000, 0x12)));
            var found = CentralHandoff.FindCentral(CockpitStatusStore.ReadAll(folder, (_, _) => true, deleteDead: false));
            Assert.Equal(own, found);
            Assert.Equal(new CentralHandoffDecision.Forward(4711, 0x1234), CentralHandoff.Decide(Held, found, TimeSpan.Zero));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
