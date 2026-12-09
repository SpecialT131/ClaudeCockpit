// StatsStoreWriter.cs – Schreiben eines Stücks in stats.db
// Zweck: Der Teil von StatsStore, der ein StatsBatch in der Transaktion einträgt: Schlüssel der Summen, Unterschiede im
//        Speicher, Merklisten sofort und Summen einmal je Stück (Writer). Herausgezogen aus StatsStore.cs; die Regeln des
//        Zählens (Entdoppeln, Berichtigung, Werkzeuge, Agenten) stehen im Kopf von StatsStore.cs.
// Stand: 2026-12-01
using ClaudeCockpit.Core.Artifacts;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Stats;

public sealed partial class StatsStore
{
    private enum Outcome { None, New, Corrected }

    private readonly record struct UsageKey(long Session, int Day, string Kind, string Key, string Model, int Tier);

    private readonly record struct ContextKey(long Session, int Day);

    private readonly record struct ToolKey(long Session, int Day, string Kind, string Key, bool Agent, bool ByUser);

    private readonly record struct RunKey(long Session, int Day, string AgentType);

    private sealed class UsageDelta
    {
        public long Answers, Input, W5, W1h, Read, Out;

        public bool IsZero => Answers == 0 && Input == 0 && W5 == 0 && W1h == 0 && Read == 0 && Out == 0;

        public void Add(int sign, StatsUsage u)
        {
            Answers += sign;
            Input += sign * u.Input;
            W5 += sign * u.Write5m;
            W1h += sign * u.Write1h;
            Read += sign * u.Read;
            Out += sign * u.Output;
        }
    }

    private sealed class ContextDelta
    {
        public long Requests, Sum, Max;
    }

    private sealed class ToolDelta
    {
        public long Calls, Chars, Images;
    }

    /// <summary>Gemerkte Werte einer gezählten Antwort.</summary>
    private sealed record Counted(long Session, int Day, bool Main, bool InAgent, string AgentType, string Model, int Tier, string Effort,
        StatsUsage Usage);

    /// <summary>Schreibt ein Stück in der Transaktion. Merklisten (answers, uses, results, agent_files, agent_calls, sessions)
    /// sofort, damit spätere Zeilen desselben Stücks sie sehen; Summen sammelt er im Speicher und schreibt sie in
    /// <see cref="FlushSums"/> je Zeile einmal (Unterschiede; eine Summenzeile ohne Antwort fällt weg).</summary>
    private sealed partial class Writer(SqliteConnection connection, SqliteTransaction tx, string projectDir) : IDisposable
    {
        private readonly Dictionary<string, SqliteCommand> _commands = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _sessions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
        private readonly HashSet<long> _withBaseline = [];
        private readonly Dictionary<long, long> _last = [];
        private readonly Dictionary<UsageKey, UsageDelta> _usage = [];
        private readonly Dictionary<ContextKey, ContextDelta> _context = [];
        private readonly Dictionary<ToolKey, ToolDelta> _tools = [];
        private readonly Dictionary<RunKey, long> _runs = [];
        private long? _project;

        public void Dispose()
        {
            foreach (var cmd in _commands.Values) cmd.Dispose();
        }

        private long Project()
        {
            if (_project is { } known) return known;
            var find = Cmd("SELECT id FROM projects WHERE dir = $dir;");
            Param(find, "$dir", projectDir);
            if (find.ExecuteScalar() is not long id)
            {
                var add = Cmd("INSERT INTO projects(dir) VALUES($dir) RETURNING id;");
                Param(add, "$dir", projectDir);
                id = (long)add.ExecuteScalar()!;
            }
            _project = id;
            return id;
        }

        /// <summary>Kennung der Sitzung (angelegt mit dem Projekt des Stücks, falls neu); der erste cwd bleibt.</summary>
        public long? Session(string? sid, string? cwd)
        {
            if (Blank(sid)) return null;
            cwd = Blank(cwd) ? null : cwd;
            if (_sessions.TryGetValue(sid!, out var known) && cwd is null) return known;
            var cmd = Cmd("""
                INSERT INTO sessions(sid, project, cwd) VALUES($sid, $project, $cwd)
                ON CONFLICT(sid) DO UPDATE SET cwd = coalesce(sessions.cwd, excluded.cwd)
                RETURNING id;
                """);
            Param(cmd, "$sid", sid);
            Param(cmd, "$project", Project());
            Param(cmd, "$cwd", cwd);
            var id = (long)cmd.ExecuteScalar()!;
            _sessions[sid!] = id;
            return id;
        }

        public Outcome Answer(StatsAnswerRow? a)
        {
            if (a is null || Blank(a.Key) || a.Usage is null) return Outcome.None;
            if (Session(a.SessionId, null) is not { } session) return Outcome.None;
            var model = a.Model ?? "";
            var effort = a.Effort ?? "";
            var agentType = a.AgentType ?? "";
            var u = a.Usage;
            var old = Find(a.Key);
            if (old is null)
            {
                var day = a.Day.DayNumber;
                var add = Cmd("""
                    INSERT INTO answers(project, key, session, day, is_main, in_agent, agent_type, model, tier, effort, input, w5, w1h, read, out)
                    VALUES($project, $key, $session, $day, $main, $agent, $type, $model, $tier, $effort, $input, $w5, $w1h, $read, $out);
                    """);
                Param(add, "$project", Project());
                Param(add, "$key", a.Key);
                Param(add, "$session", session);
                Param(add, "$day", day);
                Param(add, "$main", a.Main ? 1 : 0);
                Param(add, "$agent", a.InAgent ? 1 : 0);
                Param(add, "$type", agentType);
                Param(add, "$model", model);
                Param(add, "$tier", a.Tier);
                Param(add, "$effort", effort);
                UsageParams(add, u);
                add.ExecuteNonQuery();
                AddUsage(+1, session, day, a.InAgent, agentType, model, a.Tier, effort, u);
                if (a.Main)
                {
                    var c = Context(session, day);
                    c.Requests++;
                    c.Sum += u.Context;
                    c.Max = Math.Max(c.Max, u.Context);
                    Baseline(session, day, a.Key, u.Context);
                }
                if (a.At is { } at)
                    _last[session] = _last.TryGetValue(session, out var last) ? Math.Max(last, at.UtcTicks) : at.UtcTicks;
                return Outcome.New;
            }
            if (old.Model == model && old.Effort == effort && old.Tier == a.Tier && old.Usage == u) return Outcome.None;

            // Berichtigung: Sitzung, Tag, Haupt/Agent und Art der ersten Zählung bleiben, die Werte der letzten Zeile gelten
            AddUsage(-1, old.Session, old.Day, old.InAgent, old.AgentType, old.Model, old.Tier, old.Effort, old.Usage);
            AddUsage(+1, old.Session, old.Day, old.InAgent, old.AgentType, model, a.Tier, effort, u);
            if (old.Main)
            {
                var c = Context(old.Session, old.Day);
                c.Sum += u.Context - old.Usage.Context;
                c.Max = Math.Max(c.Max, u.Context);   // der Höchstwert sinkt nicht
                var fix = Cmd("UPDATE sessions SET baseline = $ctx WHERE id = $session AND baseline_key = $key;");
                Param(fix, "$ctx", u.Context);
                Param(fix, "$session", old.Session);
                Param(fix, "$key", a.Key);
                fix.ExecuteNonQuery();
            }
            var update = Cmd("""
                UPDATE answers SET model = $model, tier = $tier, effort = $effort, input = $input, w5 = $w5, w1h = $w1h, read = $read,
                  out = $out WHERE project = $project AND key = $key;
                """);
            Param(update, "$model", model);
            Param(update, "$tier", a.Tier);
            Param(update, "$effort", effort);
            UsageParams(update, u);
            Param(update, "$project", Project());
            Param(update, "$key", a.Key);
            update.ExecuteNonQuery();
            return Outcome.Corrected;
        }

        public void AgentCall(string? id, string? agentType)
        {
            if (Blank(id)) return;
            var cmd = Cmd("""
                INSERT INTO agent_calls(project, id, agent_type) VALUES($project, $id, $type)
                ON CONFLICT(project, id) DO UPDATE SET agent_type = excluded.agent_type
                WHERE agent_calls.agent_type = '' AND excluded.agent_type <> '';
                """);
            Param(cmd, "$project", Project());
            Param(cmd, "$id", id);
            Param(cmd, "$type", agentType ?? "");
            cmd.ExecuteNonQuery();
        }

        public void AgentFile(StatsAgentFile? f)
        {
            if (f is null || Blank(f.FileKey)) return;
            if (Session(f.SessionId, null) is not { } session) return;
            var type = f.AgentType ?? "";
            var day = f.Day.DayNumber;
            var cmd = Cmd("""
                INSERT INTO agent_files(project, file_key, session, day, agent_type) VALUES($project, $key, $session, $day, $type)
                ON CONFLICT(project, file_key) DO NOTHING;
                """);
            Param(cmd, "$project", Project());
            Param(cmd, "$key", f.FileKey);
            Param(cmd, "$session", session);
            Param(cmd, "$day", day);
            Param(cmd, "$type", type);
            if (cmd.ExecuteNonQuery() == 0) return;   // schon gezählt (Kopie, späterer Durchgang)
            var key = new RunKey(session, day, type);
            _runs[key] = _runs.GetValueOrDefault(key) + 1;
        }

        /// <summary>Die erste Schreibweise eines Pfads, den Windows nicht nach Groß-/Kleinschreibung unterscheidet. Gefaltet wird
        /// in C# (<c>ToUpperInvariant</c>), denn <c>COLLATE NOCASE</c> von SQLite faltet nur ASCII; die Merkliste gilt für alle
        /// Projekte, damit die Seite eine Datei nur einmal zeigt.</summary>
        private string Shown(string file)
        {
            var fold = file.ToUpperInvariant();
            if (_files.TryGetValue(fold, out var known)) return known;
            var add = Cmd("INSERT INTO file_keys(fold, shown) VALUES($fold, $shown) ON CONFLICT(fold) DO NOTHING;");
            Param(add, "$fold", fold);
            Param(add, "$shown", file);
            add.ExecuteNonQuery();
            var find = Cmd("SELECT shown FROM file_keys WHERE fold = $fold;");
            Param(find, "$fold", fold);
            var shown = (string)find.ExecuteScalar()!;
            _files[fold] = shown;
            return shown;
        }

        public void Use(StatsToolUseRow? u)
        {
            if (u is null || Blank(u.Id) || Blank(u.Kind) || Blank(u.Key)) return;
            if (u.Kind is ToolAgentCall or ToolFile) return;
            if (Session(u.SessionId, null) is not { } session) return;
            var file = Blank(u.File) ? null : Shown(u.File!);
            var day = u.Day.DayNumber;
            var cmd = Cmd("""
                INSERT INTO uses(project, id, session, day, kind, key, file, agent, by_user)
                VALUES($project, $id, $session, $day, $kind, $key, $file, $agent, $user)
                ON CONFLICT(project, id) DO NOTHING;
                """);
            Param(cmd, "$project", Project());
            Param(cmd, "$id", u.Id);
            Param(cmd, "$session", session);
            Param(cmd, "$day", day);
            Param(cmd, "$kind", u.Kind);
            Param(cmd, "$key", u.Key);
            Param(cmd, "$file", file);
            Param(cmd, "$agent", u.InAgent ? 1 : 0);
            Param(cmd, "$user", u.ByUser ? 1 : 0);
            if (cmd.ExecuteNonQuery() == 0) return;   // schon gezählt
            Tool(new ToolKey(session, day, u.Kind, u.Key, u.InAgent, u.ByUser)).Calls++;
            if (file is not null) Tool(new ToolKey(session, day, ToolFile, file, u.InAgent, u.ByUser)).Calls++;
        }

        public void Result(StatsToolResult? r)
        {
            if (r is null || Blank(r.ToolUseId)) return;
            var chars = Math.Max(0, r.Chars);
            var images = Math.Max(0, r.Images);
            var find = Cmd("SELECT session, day, kind, key, file, agent, by_user FROM uses WHERE project = $project AND id = $id;");
            Param(find, "$project", Project());
            Param(find, "$id", r.ToolUseId);
            ToolKey main;
            string? file;
            using (var reader = find.ExecuteReader())
            {
                if (!reader.Read()) return;   // ohne bekannten Aufruf fällt das Ergebnis weg (und wird nicht gemerkt)
                main = new ToolKey(reader.GetInt64(0), (int)reader.GetInt64(1), reader.GetString(2), reader.GetString(3),
                    reader.GetInt64(5) != 0, reader.GetInt64(6) != 0);
                file = Text(reader, 4);
            }
            var add = Cmd("""
                INSERT INTO results(project, use_id, chars, images) VALUES($project, $id, $chars, $images)
                ON CONFLICT(project, use_id, chars, images) DO NOTHING;
                """);
            Param(add, "$project", Project());
            Param(add, "$id", r.ToolUseId);
            Param(add, "$chars", chars);
            Param(add, "$images", images);
            if (add.ExecuteNonQuery() == 0) return;   // dasselbe Ergebnis schon gezählt
            AddResult(Tool(main), chars, images);
            if (file is not null) AddResult(Tool(main with { Kind = ToolFile, Key = file }), chars, images);
        }

        public void File(string? source, CatalogFileState? state)
        {
            if (Blank(source) || state is null) return;
            var head = state.Head ?? [];
            if (head.Length > MaxHeadBytes) head = head[..MaxHeadBytes];
            var cmd = Cmd("""
                INSERT INTO files(source, length, mtime, offset, head) VALUES($source, $length, $mtime, $offset, $head)
                ON CONFLICT(source) DO UPDATE SET length = excluded.length, mtime = excluded.mtime, offset = excluded.offset,
                  head = excluded.head;
                """);
            Param(cmd, "$source", source);
            Param(cmd, "$length", state.Length);
            Param(cmd, "$mtime", state.MTimeTicks);
            Param(cmd, "$offset", state.Offset);
            Param(cmd, "$head", head);
            cmd.ExecuteNonQuery();
        }

        /// <summary>Schreibt die gesammelten Summen und die späteste Antwort je Sitzung.</summary>
        public void FlushSums()
        {
            foreach (var (k, d) in _usage)
            {
                if (d.IsZero) continue;
                var cmd = Cmd("""
                    INSERT INTO usage(session, day, kind, key, model, tier, answers, input, w5, w1h, read, out)
                    VALUES($session, $day, $kind, $key, $model, $tier, $answers, $input, $w5, $w1h, $read, $out)
                    ON CONFLICT(session, day, kind, key, model, tier) DO UPDATE SET answers = answers + excluded.answers,
                      input = input + excluded.input, w5 = w5 + excluded.w5, w1h = w1h + excluded.w1h, read = read + excluded.read,
                      out = out + excluded.out;
                    """);
                UsageKeyParams(cmd, k);
                Param(cmd, "$answers", d.Answers);
                Param(cmd, "$input", d.Input);
                Param(cmd, "$w5", d.W5);
                Param(cmd, "$w1h", d.W1h);
                Param(cmd, "$read", d.Read);
                Param(cmd, "$out", d.Out);
                cmd.ExecuteNonQuery();
                if (d.Answers >= 0) continue;
                var drop = Cmd("""
                    DELETE FROM usage WHERE session = $session AND day = $day AND kind = $kind AND key = $key AND model = $model
                      AND tier = $tier AND answers <= 0;
                    """);
                UsageKeyParams(drop, k);
                drop.ExecuteNonQuery();
            }
            foreach (var (k, d) in _context)
            {
                if (d.Requests == 0 && d.Sum == 0 && d.Max == 0) continue;
                var cmd = Cmd("""
                    INSERT INTO context(session, day, requests, ctx_sum, ctx_max) VALUES($session, $day, $requests, $sum, $max)
                    ON CONFLICT(session, day) DO UPDATE SET requests = requests + excluded.requests, ctx_sum = ctx_sum + excluded.ctx_sum,
                      ctx_max = max(ctx_max, excluded.ctx_max);
                    """);
                Param(cmd, "$session", k.Session);
                Param(cmd, "$day", k.Day);
                Param(cmd, "$requests", d.Requests);
                Param(cmd, "$sum", d.Sum);
                Param(cmd, "$max", d.Max);
                cmd.ExecuteNonQuery();
            }
            foreach (var (k, d) in _tools)
            {
                if (d.Calls == 0 && d.Chars == 0 && d.Images == 0) continue;
                var cmd = Cmd("""
                    INSERT INTO tools(session, day, kind, key, agent, by_user, calls, chars, images)
                    VALUES($session, $day, $kind, $key, $agent, $user, $calls, $chars, $images)
                    ON CONFLICT(session, day, kind, key, agent, by_user) DO UPDATE SET calls = calls + excluded.calls,
                      chars = chars + excluded.chars, images = images + excluded.images;
                    """);
                Param(cmd, "$session", k.Session);
                Param(cmd, "$day", k.Day);
                Param(cmd, "$kind", k.Kind);
                Param(cmd, "$key", k.Key);
                Param(cmd, "$agent", k.Agent ? 1 : 0);
                Param(cmd, "$user", k.ByUser ? 1 : 0);
                Param(cmd, "$calls", d.Calls);
                Param(cmd, "$chars", d.Chars);
                Param(cmd, "$images", d.Images);
                cmd.ExecuteNonQuery();
            }
            foreach (var (k, n) in _runs)
            {
                var cmd = Cmd("""
                    INSERT INTO runs(session, day, agent_type, runs) VALUES($session, $day, $type, $runs)
                    ON CONFLICT(session, day, agent_type) DO UPDATE SET runs = runs + excluded.runs;
                    """);
                Param(cmd, "$session", k.Session);
                Param(cmd, "$day", k.Day);
                Param(cmd, "$type", k.AgentType);
                Param(cmd, "$runs", n);
                cmd.ExecuteNonQuery();
            }
            foreach (var (session, ticks) in _last)
            {
                var cmd = Cmd("UPDATE sessions SET last_at = max(coalesce(last_at, $at), $at) WHERE id = $session;");
                Param(cmd, "$at", ticks);
                Param(cmd, "$session", session);
                cmd.ExecuteNonQuery();
            }
            _usage.Clear();
            _context.Clear();
            _tools.Clear();
            _runs.Clear();
            _last.Clear();
        }

        private Counted? Find(string key)
        {
            var cmd = Cmd("""
                SELECT session, day, is_main, in_agent, agent_type, model, tier, effort, input, w5, w1h, read, out
                FROM answers WHERE project = $project AND key = $key;
                """);
            Param(cmd, "$project", Project());
            Param(cmd, "$key", key);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return new Counted(r.GetInt64(0), (int)r.GetInt64(1), r.GetInt64(2) != 0, r.GetInt64(3) != 0, r.GetString(4), r.GetString(5),
                r.GetInt32(6), r.GetString(7), new StatsUsage(r.GetInt64(8), r.GetInt64(9), r.GetInt64(10), r.GetInt64(11), r.GetInt64(12)));
        }

        /// <summary>Die erste Hauptantwort einer Sitzung setzt die Grundlast mit Tag (nur einmal je Sitzung und Stück gefragt).</summary>
        private void Baseline(long session, int day, string key, long context)
        {
            if (!_withBaseline.Add(session)) return;
            var cmd = Cmd("""
                UPDATE sessions SET baseline = $ctx, baseline_day = $day, baseline_key = $key WHERE id = $session AND baseline IS NULL;
                """);
            Param(cmd, "$ctx", context);
            Param(cmd, "$day", day);
            Param(cmd, "$key", key);
            Param(cmd, "$session", session);
            cmd.ExecuteNonQuery();
        }

        private void AddUsage(int sign, long session, int day, bool inAgent, string agentType, string model, int tier, string effort, StatsUsage u)
        {
            Usage(new UsageKey(session, day, KindAll, inAgent ? KeyAgent : KeyMain, model, tier)).Add(sign, u);
            Usage(new UsageKey(session, day, KindEffort, effort, model, tier)).Add(sign, u);
            if (inAgent) Usage(new UsageKey(session, day, KindAgent, agentType, model, tier)).Add(sign, u);
        }

        private UsageDelta Usage(UsageKey key)
        {
            if (!_usage.TryGetValue(key, out var d)) _usage[key] = d = new UsageDelta();
            return d;
        }

        private ContextDelta Context(long session, int day)
        {
            var key = new ContextKey(session, day);
            if (!_context.TryGetValue(key, out var d)) _context[key] = d = new ContextDelta();
            return d;
        }

        private ToolDelta Tool(ToolKey key)
        {
            if (!_tools.TryGetValue(key, out var d)) _tools[key] = d = new ToolDelta();
            return d;
        }

        private static void AddResult(ToolDelta d, long chars, int images)
        {
            d.Chars += chars;
            d.Images += images;
        }

        private static void UsageParams(SqliteCommand cmd, StatsUsage u)
        {
            Param(cmd, "$input", u.Input);
            Param(cmd, "$w5", u.Write5m);
            Param(cmd, "$w1h", u.Write1h);
            Param(cmd, "$read", u.Read);
            Param(cmd, "$out", u.Output);
        }

        private static void UsageKeyParams(SqliteCommand cmd, UsageKey k)
        {
            Param(cmd, "$session", k.Session);
            Param(cmd, "$day", k.Day);
            Param(cmd, "$kind", k.Kind);
            Param(cmd, "$key", k.Key);
            Param(cmd, "$model", k.Model);
            Param(cmd, "$tier", k.Tier);
        }

        private SqliteCommand Cmd(string sql)
        {
            if (!_commands.TryGetValue(sql, out var cmd))
            {
                cmd = connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                _commands[sql] = cmd;
            }
            cmd.Parameters.Clear();
            return cmd;
        }
    }
}
