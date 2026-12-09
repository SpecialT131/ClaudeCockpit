// StatsStoreWriter.Hints.cs – Schreiben der Vorkommen und Stände der Hinweise in stats.db
// Zweck: Der Teil des Writers für HintRow und HintStandRow: Entdoppeln je Projekt über hint_lines, Zählen je (Regel, gefalteter
//        Gegenstand, Tag), Zeit und Zahlen der spätesten Zeile, Stand nur mit späterer Zeit. Läuft in der Transaktion von
//        StatsStore.Commit nach Use/Result und vor File. Nur Zahlen, Zeitpunkte, Pfade und Namen, nie Inhalte.
// Stand: 2026-12-01
namespace ClaudeCockpit.Core.Stats;

public sealed partial class StatsStore
{
    /// <summary>Regeln, deren Gegenstand ein Pfad ist und für den Schlüssel gefaltet wird.</summary>
    private static bool FoldsPath(string rule) => rule is "H3" or "H9";

    /// <summary>Schlüssel des Gegenstands: bei Pfaden <c>/</c> → <c>\</c> und <c>ToUpperInvariant</c>, sonst der Gegenstand selbst.</summary>
    private static string FoldOf(string rule, string subject) =>
        FoldsPath(rule) ? subject.Replace('/', '\\').ToUpperInvariant() : subject;

    private sealed partial class Writer
    {
        public void Hint(HintRow? h)
        {
            if (h is null || Blank(h.LineKey) || Blank(h.Rule) || Blank(h.Subject)) return;
            var seen = Cmd("INSERT INTO hint_lines(project, key) VALUES($project, $key) ON CONFLICT(project, key) DO NOTHING;");
            Param(seen, "$project", Project());
            Param(seen, "$key", h.LineKey);
            if (seen.ExecuteNonQuery() == 0) return;   // dasselbe Stück schon gezählt (Kopie, Lesen von vorn)
            var cmd = Cmd("""
                INSERT INTO hints(project, rule, fold, day, subject, count, last_at, value, lim, unit)
                VALUES($project, $rule, $fold, $day, $subject, 1, $at, $value, $lim, $unit)
                ON CONFLICT(project, rule, fold, day) DO UPDATE SET
                  count = count + 1,
                  subject = CASE WHEN excluded.last_at >= last_at THEN excluded.subject ELSE subject END,
                  value = CASE WHEN excluded.last_at >= last_at THEN excluded.value ELSE value END,
                  lim = CASE WHEN excluded.last_at >= last_at THEN excluded.lim ELSE lim END,
                  unit = CASE WHEN excluded.last_at >= last_at THEN excluded.unit ELSE unit END,
                  last_at = max(last_at, excluded.last_at);
                """);
            Param(cmd, "$project", Project());
            Param(cmd, "$rule", h.Rule);
            Param(cmd, "$fold", FoldOf(h.Rule, h.Subject));
            Param(cmd, "$day", h.Day.DayNumber);
            Param(cmd, "$subject", h.Subject);
            Param(cmd, "$at", h.At.UtcTicks);
            Param(cmd, "$value", h.Numbers?.Value);
            Param(cmd, "$lim", h.Numbers?.Limit);
            Param(cmd, "$unit", h.Numbers?.Unit);
            cmd.ExecuteNonQuery();
        }

        public void Stand(HintStandRow? s)
        {
            if (s is null || Blank(s.Kind) || Blank(s.SessionId) || s.Data is null) return;
            var cmd = Cmd("""
                INSERT INTO stands(project, kind, session, at, data) VALUES($project, $kind, $session, $at, $data)
                ON CONFLICT(project, kind) DO UPDATE SET session = excluded.session, at = excluded.at, data = excluded.data
                WHERE excluded.at > stands.at;
                """);
            Param(cmd, "$project", Project());
            Param(cmd, "$kind", s.Kind);
            Param(cmd, "$session", s.SessionId);
            Param(cmd, "$at", s.At.UtcTicks);
            Param(cmd, "$data", s.Data);
            cmd.ExecuteNonQuery();
        }
    }
}
