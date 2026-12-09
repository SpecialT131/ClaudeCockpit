// CentralOverviewScheduleTests.cs – Zeitplanung der Übersicht des Bereichs „Artefakte“ und Regel des Lesestands
// Zweck: wann die Zentrale die Datenversion prüft und wann sie die
//        Übersicht liest (Stufe, Zeit, DataVersion, eigener Commit, laufender Durchgang) und was der Lesestand zeigt
//        (läuft, pausiert, weg). Alles mit gegebener Uhr, ohne Datei und ohne Fenster.
// Stand: 2026-11-23
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralOverviewScheduleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 10, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(double seconds) => T0 + TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));   // gerundet: AddSeconds schneidet ab

    /// <summary>Plan in Stufe <paramref name="stage"/>, erste Übersicht schon gelesen (Version 5 um T0).</summary>
    private static CentralOverviewSchedule Settled(ArtifactsStage stage)
    {
        var plan = new CentralOverviewSchedule();
        plan.SetStage(stage);
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(T0));
        plan.OverviewRead(5, T0);
        return plan;
    }

    [Fact]
    public void Off_tut_nie_etwas_auch_mit_Wunsch()
    {
        var plan = new CentralOverviewSchedule();
        Assert.Equal(ArtifactsStage.Off, plan.Stage);
        plan.Request();
        Assert.Equal(OverviewAction.None, plan.Next(T0));
        Assert.Equal(OverviewAction.None, plan.Next(At(1000)));
    }

    [Theory]
    [InlineData(ArtifactsStage.Watch)]
    [InlineData(ArtifactsStage.Live)]
    public void Eintritt_in_Watch_oder_Live_liest_eine_Uebersicht(ArtifactsStage stage)
    {
        var plan = new CentralOverviewSchedule();
        plan.SetStage(stage);
        Assert.True(plan.Wanted);
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(T0));
        plan.OverviewRead(1, T0);
        Assert.False(plan.Wanted);
        Assert.Equal(OverviewAction.None, plan.Next(T0));   // gerade gelesen: noch nicht prüfen
    }

    [Fact]
    public void Wechsel_der_Stufe_prueft_nur_die_Version_gleiche_Stufe_nichts()
    {
        // gleiche Version: Watch → Live kostet nur die Prüfung der Datenversion, keine Übersicht
        var plan = Settled(ArtifactsStage.Watch);
        plan.SetStage(ArtifactsStage.Live);
        Assert.False(plan.Wanted);
        Assert.Equal(OverviewAction.CheckVersion, plan.Next(At(0.1)));
        Assert.False(plan.VersionChecked(5, At(0.1)));
        Assert.Equal(OverviewAction.None, plan.Next(At(0.2)));
        plan.SetStage(ArtifactsStage.Live);   // gleiche Stufe: nichts
        Assert.Equal(OverviewAction.None, plan.Next(At(0.3)));

        // geänderte Version: dann liest sie
        plan.SetStage(ArtifactsStage.Watch);
        Assert.Equal(OverviewAction.CheckVersion, plan.Next(At(0.4)));
        Assert.True(plan.VersionChecked(6, At(0.4)));
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(At(0.4)));
        plan.OverviewRead(6, At(0.4));

        // aus Off (Wiederherstellen): ebenso, ohne Übersicht ohne Änderung
        plan.SetStage(ArtifactsStage.Off);
        Assert.Equal(OverviewAction.None, plan.Next(At(100)));
        plan.SetStage(ArtifactsStage.Watch);
        Assert.False(plan.Wanted);
        Assert.Equal(OverviewAction.CheckVersion, plan.Next(At(100)));
    }

    [Fact]
    public void Request_waehrend_des_Lesens_geht_nicht_verloren()
    {
        var plan = Settled(ArtifactsStage.Live);
        plan.Request();
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(At(0.2)));   // Lesen beginnt
        plan.Request();                                                    // eigener Commit während des Lesens
        plan.OverviewRead(5, At(0.3));
        Assert.True(plan.Wanted);
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(At(0.4)));
        plan.OverviewRead(5, At(0.5));
        Assert.False(plan.Wanted);

        // auch beim Fehlschlag
        plan.Request();
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(At(0.6)));
        plan.Request();
        plan.OverviewFailed(At(0.7));
        Assert.True(plan.Wanted);
        // eine Versionsänderung während des Lesens ebenso
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(At(0.8)));
        Assert.True(plan.VersionChecked(9, At(0.9)));
        plan.OverviewRead(5, At(1.0));
        Assert.True(plan.Wanted);
    }

    [Fact]
    public void Live_prueft_jede_Sekunde_Watch_alle_zehn()
    {
        var live = Settled(ArtifactsStage.Live);
        Assert.Equal(OverviewAction.None, live.Next(At(0.9)));
        Assert.Equal(OverviewAction.CheckVersion, live.Next(At(1)));

        var watch = Settled(ArtifactsStage.Watch);
        Assert.Equal(OverviewAction.None, watch.Next(At(1)));
        Assert.Equal(OverviewAction.None, watch.Next(At(9.9)));
        Assert.Equal(OverviewAction.CheckVersion, watch.Next(At(10)));
    }

    [Fact]
    public void Gleiche_Version_nichts_neue_Version_eine_Uebersicht()
    {
        var plan = Settled(ArtifactsStage.Live);
        Assert.Equal(OverviewAction.CheckVersion, plan.Next(At(1)));
        Assert.False(plan.VersionChecked(5, At(1)));
        Assert.Equal(OverviewAction.None, plan.Next(At(1.5)));
        Assert.Equal(OverviewAction.CheckVersion, plan.Next(At(2)));
        Assert.True(plan.VersionChecked(6, At(2)));    // ein anderes Cockpit hat committet
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(At(2)));
        plan.OverviewRead(6, At(2));
        Assert.Equal(OverviewAction.None, plan.Next(At(2.5)));
        Assert.Equal(OverviewAction.CheckVersion, plan.Next(At(3)));
        Assert.False(plan.VersionChecked(6, At(3)));
    }

    [Fact]
    public void Eigener_Commit_und_Anfrage_wollen_eine_Uebersicht_auch_in_Watch()
    {
        var plan = Settled(ArtifactsStage.Watch);
        plan.Request();   // eigener Commit, Handschlag oder RequestOverview
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(At(0.2)));
        plan.OverviewRead(5, At(0.2));
        Assert.Equal(OverviewAction.None, plan.Next(At(0.3)));
    }

    [Fact]
    public void Laufender_Durchgang_hoechstens_alle_zwei_Sekunden_eine_Uebersicht()
    {
        var plan = Settled(ArtifactsStage.Live);
        plan.SetRunning(true);
        plan.Request();
        Assert.Equal(OverviewAction.None, plan.Next(At(1.9)));   // Wunsch wartet, nicht einmal prüfen
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(At(2)));
        plan.OverviewRead(5, At(2));
        plan.Request();
        Assert.Equal(OverviewAction.None, plan.Next(At(3.9)));
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(At(4)));
        plan.OverviewRead(5, At(4));
        plan.SetRunning(false);   // Ende: ein Wunsch wartet nicht länger
        plan.Request();
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(At(4.1)));
    }

    [Fact]
    public void Laufender_Durchgang_ohne_Wunsch_prueft_weiter_im_Takt()
    {
        var plan = Settled(ArtifactsStage.Live);
        plan.SetRunning(true);
        Assert.Equal(OverviewAction.CheckVersion, plan.Next(At(1)));
    }

    [Fact]
    public void Gescheiterte_Uebersicht_wird_beim_naechsten_Takt_neu_versucht_nicht_in_einer_Schleife()
    {
        var plan = Settled(ArtifactsStage.Live);
        plan.Request();
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(At(0.2)));
        plan.OverviewFailed(At(0.2));
        Assert.False(plan.Wanted);
        Assert.Equal(OverviewAction.None, plan.Next(At(0.3)));
        Assert.Equal(OverviewAction.CheckVersion, plan.Next(At(1.2)));
        Assert.True(plan.VersionChecked(5, At(1.2)));   // Stand unbekannt → neu lesen
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(At(1.2)));
    }

    [Fact]
    public void Erste_Pruefung_ohne_bekannten_Stand_wuenscht_eine_Uebersicht()
    {
        var plan = new CentralOverviewSchedule();
        plan.SetStage(ArtifactsStage.Watch);
        Assert.Equal(OverviewAction.ReadOverview, plan.Next(T0));
        plan.OverviewFailed(T0);   // nichts gelesen, Stand unbekannt
        Assert.False(plan.Wanted);
        Assert.True(plan.VersionChecked(3, T0));
        Assert.True(plan.Wanted);
    }

    // ---- Wartezeit des Threads: Wait spiegelt Next

    /// <summary>Wait(now) ist genau dann 0, wenn Next(now) etwas zu tun hat; sonst die Zeit bis dahin (oder null).</summary>
    private static void SameAsNext(CentralOverviewSchedule plan, DateTimeOffset now)
    {
        var wait = plan.Wait(now);
        var action = plan.Next(now);
        Assert.Equal(action != OverviewAction.None, wait == TimeSpan.Zero);
    }

    [Fact]
    public void Wait_Off_nie_auch_mit_Wunsch()
    {
        var plan = new CentralOverviewSchedule();
        plan.Request();
        Assert.Null(plan.Wait(T0));
        plan.SetStage(ArtifactsStage.Watch);
        plan.SetStage(ArtifactsStage.Off);
        Assert.Null(plan.Wait(At(100)));
    }

    [Fact]
    public void Wait_mit_Wunsch_sofort_ohne_Wunsch_bis_zur_naechsten_Pruefung()
    {
        var plan = new CentralOverviewSchedule();
        plan.SetStage(ArtifactsStage.Watch);   // erster Eintritt: Wunsch
        Assert.Equal(TimeSpan.Zero, plan.Wait(T0));
        SameAsNext(plan, T0);
        plan.OverviewRead(5, T0);
        Assert.Equal(TimeSpan.FromSeconds(10), plan.Wait(T0));
        Assert.Equal(TimeSpan.FromSeconds(6), plan.Wait(At(4)));
        Assert.Equal(TimeSpan.Zero, plan.Wait(At(10)));
        Assert.Equal(TimeSpan.Zero, plan.Wait(At(12)));   // überfällig: nie negativ
        SameAsNext(plan, At(9.9));
        SameAsNext(plan, At(10));

        var live = Settled(ArtifactsStage.Live);
        Assert.Equal(TimeSpan.FromSeconds(0.5), live.Wait(At(0.5)));
        SameAsNext(live, At(0.5));
        SameAsNext(live, At(1));
    }

    [Fact]
    public void Wait_Wechsel_der_Stufe_prueft_sofort()
    {
        var plan = Settled(ArtifactsStage.Watch);
        Assert.Equal(TimeSpan.FromSeconds(9), plan.Wait(At(1)));
        plan.SetStage(ArtifactsStage.Live);
        Assert.Equal(TimeSpan.Zero, plan.Wait(At(1)));
        SameAsNext(plan, At(1));
    }

    [Fact]
    public void Wait_laufender_Durchgang_wartet_den_Abstand_ab()
    {
        var plan = Settled(ArtifactsStage.Live);
        plan.SetRunning(true);
        plan.Request();
        Assert.Equal(TimeSpan.FromSeconds(1.5), plan.Wait(At(0.5)));   // bis 2 s nach der letzten Übersicht, keine Prüfung dazwischen
        SameAsNext(plan, At(0.5));
        SameAsNext(plan, At(1.9));
        Assert.Equal(TimeSpan.Zero, plan.Wait(At(2)));
        SameAsNext(plan, At(2));
        plan.SetRunning(false);
        plan.OverviewRead(5, At(2));
        plan.Request();
        Assert.Equal(TimeSpan.Zero, plan.Wait(At(2.1)));   // ohne Durchgang wartet ein Wunsch nicht
    }

    // ---- Lesestand

    private static readonly CentralReading Half = new(2, 5, 40);

    [Fact]
    public void Lesestand_laeuft_zeigt_den_Stand_nicht_pausiert()
    {
        var r = CentralOverviewSchedule.ReadingFor(Half with { Paused = true }, running: true, finished: false, multiProject: true,
            areaShown: true, minimized: false);
        Assert.Equal(Half, r);
        Assert.False(r!.Paused);
        // auch ohne gezeigten Bereich, solange er läuft (Einzelprojekt und mehrere)
        Assert.Equal(Half, CentralOverviewSchedule.ReadingFor(Half, true, false, true, areaShown: false, minimized: false));
        Assert.Equal(Half, CentralOverviewSchedule.ReadingFor(Half, true, false, false, areaShown: false, minimized: false));
    }

    [Fact]
    public void Lesestand_unterbrochen_im_gezeigten_Bereich_bleibt_pausiert_stehen()
    {
        var r = CentralOverviewSchedule.ReadingFor(Half, running: false, finished: false, multiProject: true, areaShown: true, minimized: false);
        Assert.Equal(Half with { Paused = true }, r);
    }

    [Fact]
    public void Lesestand_mehrerer_Projekte_verschwindet_beim_Verlassen_oder_Minimieren()
    {
        Assert.Null(CentralOverviewSchedule.ReadingFor(Half, false, false, multiProject: true, areaShown: false, minimized: false));
        Assert.Null(CentralOverviewSchedule.ReadingFor(Half, false, false, multiProject: true, areaShown: true, minimized: true));
    }

    [Fact]
    public void Lesestand_fertig_oder_ohne_Stand_oder_einzelnes_Projekt_unterbrochen_nichts()
    {
        Assert.Null(CentralOverviewSchedule.ReadingFor(Half, false, finished: true, true, true, false));
        Assert.Null(CentralOverviewSchedule.ReadingFor(null, true, false, true, true, false));
        Assert.Null(CentralOverviewSchedule.ReadingFor(Half, false, false, multiProject: false, areaShown: true, minimized: false));
    }
}
