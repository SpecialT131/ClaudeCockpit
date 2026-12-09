// CentralRunningStateTests.cs – „läuft eine Zentrale?“ im Cockpit (CentralRunningState): eine veraltete Antwort der Prüfung
//                               überschreibt keinen neueren Befehl
// Stand: 2026-11-22
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralRunningStateTests
{
    [Fact]
    public void Pruefung_ohne_Befehl_dazwischen_gilt()
    {
        var state = new CentralRunningState();
        Assert.False(state.Running);
        var check = state.BeginCheck();
        Assert.True(state.ApplyCheck(check, running: true));
        Assert.True(state.Running);
        var again = state.BeginCheck();
        Assert.True(state.ApplyCheck(again, running: false));
        Assert.False(state.Running);
    }

    [Fact]
    public void Detach_waehrend_der_Pruefung_gewinnt_K_3()
    {
        // Die Zentrale schließt: das Cockpit wird aktiviert (Prüfung beginnt, die Statusdatei der Zentrale ist noch da), dann
        // kommt detach; das spätere Ergebnis „läuft“ darf „⇤ In den Rahmen“ nicht zurückholen.
        var state = new CentralRunningState();
        state.Set(true);
        var check = state.BeginCheck();
        state.Set(false);                                   // detach
        Assert.False(state.ApplyCheck(check, running: true));
        Assert.False(state.Running);
    }

    [Fact]
    public void Frame_waehrend_der_Pruefung_gewinnt_K_3()
    {
        var state = new CentralRunningState();
        var check = state.BeginCheck();
        state.Set(true);                                    // frame bzw. release: die Zentrale läuft
        Assert.False(state.ApplyCheck(check, running: false));
        Assert.True(state.Running);
        // Zwei Prüfungen nacheinander: nur die jüngere ohne Befehl dazwischen gilt.
        var first = state.BeginCheck();
        var second = state.BeginCheck();
        Assert.True(state.ApplyCheck(second, running: true));
        Assert.True(state.ApplyCheck(first, running: true));   // kein Befehl dazwischen: gleiches Ergebnis schadet nicht
    }
}