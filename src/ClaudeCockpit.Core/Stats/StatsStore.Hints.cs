// StatsStore.Hints.cs – Lesen der Hinweise aus stats.db: HintFacts und UseOf
// Stand: 2026-12-01
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Stats;

public sealed partial class StatsStore
{
    internal const string RuleLongPrompt = "H15";

    /// <summary>Art, Schlüssel und Datei (null = ohne) des gezählten Aufrufs <paramref name="toolUseId"/> im Projekt; null, wenn unbekannt.</summary>
    public (string Kind, string Key, string? File)? UseOf(string project, string toolUseId)
    {
        if (string.IsNullOrWhiteSpace(project) || string.IsNullOrEmpty(toolUseId)) return null;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT u.kind, u.key, u.file FROM uses AS u JOIN projects AS p ON p.id = u.project WHERE p.dir = $dir AND u.id = $id;";
            Param(cmd, "$dir", project);
            Param(cmd, "$id", toolUseId);
            using var r = cmd.ExecuteReader();
            return r.Read() ? (r.GetString(0), r.GetString(1), Text(r, 2)) : null;
        }
    }

    /// <summary>Projekte, Vorkommen und Stände der Hinweise in einer Lese-Transaktion; Tage vor <paramref name="recentFrom"/> mit
    /// Day null zusammengefasst.</summary>
    public HintFacts HintFacts(DateOnly recentFrom)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var tx = _connection.BeginTransaction(deferred: true);
            var from = recentFrom.DayNumber;

            var projects = new List<HintProject>();
            using (var cmd = Command(tx, """
                SELECT p.dir, (SELECT s.cwd FROM sessions AS s WHERE s.project = p.id
                               ORDER BY s.last_at IS NULL, s.last_at DESC, s.id DESC LIMIT 1)
                FROM projects AS p ORDER BY p.id;
                """))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read()) projects.Add(new HintProject(r.GetString(0), Text(r, 1)));
            }

            var counts = new List<HintCount>();
            ReadCounts(tx, from, counts);
            ReadLongPrompt(tx, from, counts);

            var stands = new List<HintStandFact>();
            using (var cmd = Command(tx, """
                SELECT p.dir, st.kind, st.session, st.at, st.data,
                       (SELECT a.model FROM answers AS a WHERE a.project = s.project AND a.key = s.baseline_key),
                       (SELECT max(c.ctx_max) FROM context AS c WHERE c.session = s.id)
                FROM stands AS st JOIN projects AS p ON p.id = st.project LEFT JOIN sessions AS s ON s.sid = st.session
                ORDER BY p.id, st.kind;
                """))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                    stands.Add(new HintStandFact(r.GetString(0), r.GetString(1), r.GetString(2), FromTicks(r.GetInt64(3)), r.GetString(4),
                        Text(r, 5), Long(r, 6) ?? 0));
            }
            tx.Commit();
            return new HintFacts(recentFrom, projects, counts, stands);
        }
    }

    private void ReadCounts(SqliteTransaction tx, int from, List<HintCount> counts)
    {
        using var cmd = Command(tx, """
            SELECT p.dir, h.rule, h.fold, h.day, h.subject, h.count, h.last_at, h.value, h.lim, h.unit
            FROM hints AS h JOIN projects AS p ON p.id = h.project
            ORDER BY p.id, h.rule, h.fold, h.day;
            """);
        using var r = cmd.ExecuteReader();
        string? key = null;
        string dir = "", rule = "", subject = "";
        long lastTicks = 0, older = 0;
        int lastDay = 0;
        HintNumbers? numbers = null;
        var days = new List<HintDay>();
        void Flush()
        {
            if (key is null) return;
            var all = new List<HintDay>(days);
            if (older > 0) all.Insert(0, new HintDay(null, older));
            counts.Add(new HintCount(dir, rule, subject, all, Day(lastDay), FromTicks(lastTicks), numbers));
        }
        while (r.Read())
        {
            var k = r.GetString(0) + "\u0001" + r.GetString(1) + "\u0001" + r.GetString(2);
            if (!string.Equals(k, key, StringComparison.Ordinal))
            {
                Flush();
                key = k;
                dir = r.GetString(0);
                rule = r.GetString(1);
                days = [];
                older = 0;
                lastTicks = long.MinValue;
                lastDay = int.MinValue;
            }
            var day = (int)r.GetInt64(3);
            var n = r.GetInt64(5);
            if (day >= from) days.Add(new HintDay(Day(day), n));
            else older += n;
            lastDay = Math.Max(lastDay, day);
            var at = r.GetInt64(6);
            if (at >= lastTicks)
            {
                lastTicks = at;
                subject = r.GetString(4);
                numbers = r.IsDBNull(7) || r.IsDBNull(9) ? null : new HintNumbers(r.GetInt64(7), Long(r, 8), r.GetString(9));
            }
        }
        Flush();
    }

    private void ReadLongPrompt(SqliteTransaction tx, int from, List<HintCount> counts)
    {
        var perKey = new Dictionary<(string Dir, string Prefix), SortedDictionary<int, long>>();
        var order = new List<(string Dir, string Prefix)>();
        using (var cmd = Command(tx, """
            SELECT p.dir, u.model, u.day, sum(u.answers)
            FROM usage AS u JOIN sessions AS s ON s.id = u.session JOIN projects AS p ON p.id = s.project
            WHERE u.kind = 'all' AND u.tier = 1
            GROUP BY p.dir, u.model, u.day
            ORDER BY p.id, u.model, u.day;
            """))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var weight = ModelWeights.Find(r.GetString(1));
                if (weight?.Long is null) continue;
                var k = (r.GetString(0), weight.Prefix);
                if (!perKey.TryGetValue(k, out var byDay))
                {
                    perKey[k] = byDay = [];
                    order.Add(k);
                }
                var day = (int)r.GetInt64(2);
                byDay[day] = byDay.GetValueOrDefault(day) + r.GetInt64(3);
            }
        }
        foreach (var k in order)
        {
            var byDay = perKey[k];
            long older = 0;
            var days = new List<HintDay>();
            foreach (var (day, n) in byDay)
            {
                if (day >= from) days.Add(new HintDay(Day(day), n));
                else older += n;
            }
            if (older > 0) days.Insert(0, new HintDay(null, older));
            counts.Add(new HintCount(k.Dir, RuleLongPrompt, k.Prefix, days, Day(byDay.Keys.Max()), null, null));
        }
    }
}
