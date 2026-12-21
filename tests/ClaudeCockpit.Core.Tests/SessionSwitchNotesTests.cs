// SessionSwitchNotesTests.cs – Hinweis-Codes des Popups der Wechsel-Automatik (SessionSwitchNotes)
// Zweck: je Code ein Fall (routine-pending, routine-double, routine-no-percent, cli-old),
//        alle vier in fester Reihenfolge, nichts bei ausgeschalteter Routine und neuer CLI. Die Seite entscheidet nur nach Codes.
// Stand: 2026-12-21
using ClaudeCockpit.Core.SessionSwitch;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionSwitchNotesTests
{
    private static SessionSwitchSettings S(bool routine, bool routineActive, bool ownRoutine = false) =>
        new(true, false, ownRoutine, routine, "ordner", "weiter", 3, 30, 10, 5, 30, true, true) { RoutineActive = routineActive };

    [Fact]
    public void Nichts_bei_ausgeschalteter_Routine_und_neuer_CLI()
    {
        Assert.Empty(SessionSwitchNotes.For(S(false, false), false, "2.1.400"));
        Assert.Empty(SessionSwitchNotes.For(S(false, false, ownRoutine: true), false, null));
        Assert.Empty(SessionSwitchNotes.For(S(true, true), true, "2.1.400"));
    }

    [Fact]
    public void Routine_pending_nur_ohne_wirksame_Hooks()
    {
        Assert.Equal(["routine-pending"], SessionSwitchNotes.For(S(true, false), true, "2.1.400"));
        Assert.DoesNotContain("routine-pending", SessionSwitchNotes.For(S(true, true), true, "2.1.400"));
    }

    [Fact]
    public void Routine_double_bei_eigener_Routine()
    {
        Assert.Equal(["routine-double"], SessionSwitchNotes.For(S(true, true, ownRoutine: true), true, "2.1.400"));
    }

    [Fact]
    public void Routine_no_percent_nur_bei_aktiver_Routine_ohne_Prozent()
    {
        Assert.Equal(["routine-no-percent"], SessionSwitchNotes.For(S(true, true), false, "2.1.400"));
        Assert.Empty(SessionSwitchNotes.For(S(false, true), false, "2.1.400"));
        Assert.DoesNotContain("routine-no-percent", SessionSwitchNotes.For(S(true, false), false, "2.1.400"));
    }

    [Fact]
    public void Cli_old_unabhängig_von_der_Routine()
    {
        Assert.Equal(["cli-old"], SessionSwitchNotes.For(S(false, false), true, "2.1.335"));
        Assert.Empty(SessionSwitchNotes.For(S(false, false), true, "2.1.336"));
    }

    [Fact]
    public void Alle_vier_in_fester_Reihenfolge()
    {
        // pending und no-percent schließen sich aus (RoutineActive); die Reihenfolge prüfen beide Mischungen
        Assert.Equal(["routine-pending", "routine-double", "cli-old"], SessionSwitchNotes.For(S(true, false, ownRoutine: true), true, "2.1.300"));
        Assert.Equal(["routine-double", "routine-no-percent", "cli-old"], SessionSwitchNotes.For(S(true, true, ownRoutine: true), false, "2.1.300"));
    }
}
