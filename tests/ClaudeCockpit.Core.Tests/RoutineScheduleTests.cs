// RoutineScheduleTests.cs – Taktregel für routine.json
// Zweck: RoutineSchedule.ShouldSend: erster Auftrag sofort; ein geänderter Auftrag frühestens 2 s nach dem letzten Senden,
//        Ausschalten (Routine true → false) sofort; ein gleicher Auftrag alle 60 s.
//        Gleich heißt gleicher Inhalt (Record-Gleichheit, Stufen elementweise). Dazu ContextOf: Sitzung und abgerundetes Prozent.
// Stand: 2026-12-21
using ClaudeCockpit.Core.Handover;

namespace ClaudeCockpit.Core.Tests;

public sealed class RoutineScheduleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    private static RoutineRequest Request(bool routine = true, int? percent = 41, bool auto = false) =>
        new(@"C:\S\routine.json", 7, 8, "de", routine, auto, @"C:\P", HandoverDefaults.CockpitFolder,
            new RoutineLevels(30, 35, [40, 45]), 14, percent is { } p ? new RoutineContext("s1", p) : null, @"C:\L");

    [Fact]
    public void Erster_Auftrag_sofort()
    {
        Assert.True(new RoutineSchedule().ShouldSend(Request(), T0));
        Assert.True(new RoutineSchedule().ShouldSend(Request(routine: false, percent: null), T0));
    }

    [Fact]
    public void Änderung_frühestens_nach_2_s()
    {
        var s = new RoutineSchedule();
        Assert.True(s.ShouldSend(Request(percent: 41), T0));
        Assert.False(s.ShouldSend(Request(percent: 42), T0.AddSeconds(1.9)));
        Assert.True(s.ShouldSend(Request(percent: 42), T0.AddSeconds(2)));
        Assert.False(s.ShouldSend(Request(percent: 43, auto: true), T0.AddSeconds(3.9)));   // gezählt ab dem letzten Senden
        Assert.True(s.ShouldSend(Request(percent: 43, auto: true), T0.AddSeconds(4)));
    }

    [Fact]
    public void Gleicher_Auftrag_alle_60_s()
    {
        var s = new RoutineSchedule();
        Assert.True(s.ShouldSend(Request(), T0));
        Assert.False(s.ShouldSend(Request(), T0.AddSeconds(59)));
        Assert.True(s.ShouldSend(Request(), T0.AddSeconds(60)));
        Assert.False(s.ShouldSend(Request(), T0.AddSeconds(61)));
        Assert.True(s.ShouldSend(Request(), T0.AddSeconds(120)));
    }

    [Fact]
    public void Routine_aus_schreibt_sofort()
    {
        var s = new RoutineSchedule();
        Assert.True(s.ShouldSend(Request(routine: true), T0));
        Assert.True(s.ShouldSend(Request(routine: false), T0.AddSeconds(0.5)));
        Assert.False(s.ShouldSend(Request(routine: true), T0.AddSeconds(1)));   // Wiedereinschalten nach der 2-s-Regel
        Assert.True(s.ShouldSend(Request(routine: true), T0.AddSeconds(2.5)));
    }

    [Fact]
    public void Zurückgehaltene_Änderung_zurückgenommen_gilt_als_gleich()
    {
        var s = new RoutineSchedule();
        Assert.True(s.ShouldSend(Request(percent: 41), T0));
        Assert.False(s.ShouldSend(Request(percent: 42), T0.AddSeconds(1)));
        Assert.False(s.ShouldSend(Request(percent: 41), T0.AddSeconds(3)));   // wieder wie zuletzt gesendet: Takt 60 s
        Assert.True(s.ShouldSend(Request(percent: 41), T0.AddSeconds(60)));
    }

    [Fact]
    public void Gleicher_Inhalt_in_neuen_Objekten_ist_gleich()
    {
        var s = new RoutineSchedule();
        Assert.True(s.ShouldSend(Request(), T0));
        Assert.False(s.ShouldSend(Request(), T0.AddSeconds(30)));   // neue Liste der Stufen, neuer Kontext: gleicher Inhalt
    }

    [Fact]
    public void Zurückgestellte_Uhr_sendet_einmal()
    {
        var s = new RoutineSchedule();
        Assert.True(s.ShouldSend(Request(), T0));
        Assert.True(s.ShouldSend(Request(), T0.AddHours(-1)));   // sonst stünde die Datei eine Stunde still
        Assert.False(s.ShouldSend(Request(), T0.AddHours(-1).AddSeconds(1)));
    }

    [Fact]
    public void ShouldSend_ohne_Auftrag_wirft()
    {
        Assert.Throws<ArgumentNullException>(() => new RoutineSchedule().ShouldSend(null!, T0));
    }

    [Fact]
    public void Kontext_nur_mit_Sitzung_und_Prozent_abgerundet()
    {
        Assert.Equal(new RoutineContext("s1", 41), RoutineSchedule.ContextOf("s1", 41.9));
        Assert.Equal(new RoutineContext("s1", 40), RoutineSchedule.ContextOf("s1", 40));
        Assert.Null(RoutineSchedule.ContextOf(null, 41));
        Assert.Null(RoutineSchedule.ContextOf("", 41));
        Assert.Null(RoutineSchedule.ContextOf("s1", null));
        Assert.Equal(0, RoutineSchedule.ContextOf("s1", -0.5)!.Percent);
        Assert.Equal(100, RoutineSchedule.ContextOf("s1", 250)!.Percent);
    }
}
