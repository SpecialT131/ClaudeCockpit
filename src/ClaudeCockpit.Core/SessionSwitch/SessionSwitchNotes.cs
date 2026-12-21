// SessionSwitchNotes.cs – Hinweis-Codes des Popups der Wechsel-Automatik
// Zweck: Rein, ohne Datei und Uhr. Aus den Einstellungen des Projekts, der Weiterleitung der Statuszeile und der Version von
//        Claude Code die Codes, die die Seite als Hinweise zeigt; die Seite entscheidet nur nach Codes, nie nach Text.
//        Reihenfolge fest: routine-pending (Routine an, Hooks noch nicht eingetragen: wirkt ab dem nächsten Start),
//        routine-double (Routine des Cockpits und eigene Routine zugleich), routine-no-percent (Routine läuft, aber ohne
//        Weiterleitung der Statuszeile kein Prozent), cli-old.
// Stand: 2026-12-21
using ClaudeCockpit.Core.Handover;

namespace ClaudeCockpit.Core.SessionSwitch;

public static class SessionSwitchNotes
{
    public static IReadOnlyList<string> For(SessionSwitchSettings s, bool percentForwarded, string? cliVersion)
    {
        ArgumentNullException.ThrowIfNull(s);
        var notes = new List<string>(4);
        if (s.Routine && !s.RoutineActive) notes.Add("routine-pending");
        if (s.Routine && s.OwnRoutine) notes.Add("routine-double");
        if (s.Routine && s.RoutineActive && !percentForwarded) notes.Add("routine-no-percent");
        if (HandoverDefaults.IsCliOld(cliVersion)) notes.Add("cli-old");
        return notes;
    }
}
