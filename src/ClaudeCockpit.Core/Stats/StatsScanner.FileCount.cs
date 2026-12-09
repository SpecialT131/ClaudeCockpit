// StatsScanner.FileCount.cs – die Schleife über die Zeilen einer Datei der Statistik: Vorfilter, Zählen, Skills von Hand und
//                             die wartende Befehlszeile
// Zweck: FileCount liest eine geöffnete Datei ab ihrem Startpunkt über ArchiveLineReader und zählt jede vollständige Zeile in das
//        Stück des Laufs (StatsScanner.Run). Die Regeln stehen im Kopf von StatsScanner.cs: Zeilen, Zählen, Skills von Hand, wartende Befehlszeile am Ende (Regel des Bauers). Die Schleife über die Zeilen ist je Leser eigen; das
//        Zeilenende prüft TranscriptFileScan.LineEnd wie im Artefakt-Verzeichnis.
// Stand: 2026-12-01
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Stats;

public static partial class StatsScanner
{
    private const string TypePrefix = "{\"type\":\"";
    private const string AgentCallKind = "agentcall";
    private const string SkillKind = "skill";
    private const string UserPrefix = "u:";
    private const string ToolKind = "tool";
    private const string McpKind = "mcp";
    private const string ReadTool = "Read";
    private const string RuleRead = "H9";
    private const string RuleMcp = "H10";

    /// <summary>Zeile ohne JSON übergehen.</summary>
    internal static bool Skipped(string json)
    {
        if (!json.StartsWith(TypePrefix, StringComparison.Ordinal)) return StatsHintParser.SkipsAttachment(json);
        var rest = json.AsSpan(TypePrefix.Length);
        var end = rest.IndexOfAny('"', '\\');
        // ohne Ende oder maskiert: der Parser entscheidet
        if (end < 0 || rest[end] != '"') return false;
        return rest[..end] is not ("assistant" or "user" or "attachment");
    }

    /// <summary>Absoluter Pfad einer Datei aus einem Aufruf von Read: ein relativer gilt zu <paramref name="cwd"/>; ohne
    /// gültiges cwd oder außerhalb der Pfadregel (Netz-, Geräte-, laufwerksrelativer Pfad) → null. Nur Zeichenkettenarbeit.</summary>
    internal static string? AbsolutePath(string? file, string? cwd)
    {
        if (string.IsNullOrWhiteSpace(file)) return null;
        if (UrlPolicy.CheckLocalPath(file) is { } full) return full;
        // mit Trennzeichen vorn oder einem Laufwerk: nicht relativ zum cwd
        if (file[0] is '\\' or '/' || file.Contains(':') || string.IsNullOrWhiteSpace(cwd)) return null;
        return UrlPolicy.CheckLocalPath(cwd.TrimEnd('\\', '/') + "\\" + file);
    }

    /// <summary>Ein Werkzeugaufruf für die Hinweise: Art, Schlüssel, Datei von Read und das cwd, zu dem sie gilt.</summary>
    private sealed record HintCall(string Kind, string Key, string? File, string? Cwd);

    /// <summary>Eine Befehlszeile, die auf ihren Inhalt wartet.</summary>
    private sealed record Waiting(string Uuid, string Name, long Offset, DateTimeOffset? At, bool InAgent);

    /// <summary>Zählt die Zeilen einer Datei in die Zeilen des Stücks (Regeln im Kopf von StatsScanner.cs).</summary>
    private sealed class FileCount(Run run, TranscriptItem item, string agentType, bool agentCounted)
    {
        private readonly Dictionary<string, HintCall> _calls = new(StringComparer.Ordinal);   // Aufrufe dieses Dateilaufs
        private bool _agentDone = agentCounted;
        private bool _cwdDone;
        private Waiting? _waiting;

        /// <summary>Liest ab <paramref name="from"/>; liefert den Lesestand und die gelesenen Bytes. Wirft nicht für Lese- und
        /// Suchfehler (was bis dahin ausgewertet ist, zählt).</summary>
        public (long Resume, long BytesRead) Read(Stream stream, long from, bool quiet)
        {
            var ct = run.Token;
            var resume = from;
            var endOfData = from;
            var complete = false;
            try
            {
                stream.Seek(from, SeekOrigin.Begin);
                RawLine? held = null;
                var stopped = false;
                try
                {
                    foreach (var line in ArchiveLineReader.Read(stream))
                    {
                        if (ct.IsCancellationRequested)
                        {
                            stopped = true;
                            break;
                        }
                        if (held is not null)
                        {
                            // die gehaltene Zeile endete mit „\n“, sonst gäbe es keine nächste
                            Process(held, from + held.Offset);
                            resume = from + line.Offset;
                        }
                        held = line;
                    }
                }
                catch (Exception e) when (IsStreamError(e))
                {
                    stopped = true;   // Datei während des Lesens verschwunden oder gesperrt: was bis hier ausgewertet ist, zählt
                }
                endOfData = TranscriptFileScan.SafePosition(stream, from);
                if (!stopped && !ct.IsCancellationRequested)
                {
                    complete = true;
                    if (held is not null && TranscriptFileScan.LineEnd(stream, from + held.Offset + held.Length, endOfData) is { } end)
                    {
                        Process(held, from + held.Offset);
                        resume = end;
                    }
                }
            }
            catch (Exception e) when (IsStreamError(e))
            {
                // Suchen nicht möglich: was bis hier ausgewertet ist, zählt
                complete = false;
                endOfData = Math.Max(endOfData, resume);
            }
            // eine wartende Befehlszeile hält den Lesestand an ihrem Anfang, außer nach einem ganzen Lauf ohne Neues (Kopf)
            if (_waiting is { } w && w.Offset < resume && !(quiet && complete)) resume = w.Offset;
            return (resume, Math.Max(0, endOfData - from));
        }

        private void Process(RawLine raw, long offset)
        {
            if (Skipped(raw.Json) || StatsLineParser.Parse(raw.Json) is not { } line) return;
            Count(line, offset);
        }

        private void Count(StatsLine line, long offset)
        {
            var session = item.SessionId;
            var inAgent = item.IsAgent || line.Sidechain;
            if (!item.IsAgent && !_cwdDone && !string.IsNullOrWhiteSpace(line.Cwd))
            {
                _cwdDone = true;
                run.Rows.Sessions.Add((session, line.Cwd));
            }

            if (line.Answer is { } a)
            {
                _waiting = null;   // eine Antwort lässt eine wartende Befehlszeile verfallen
                var day = Day(a.At);
                run.Rows.Answers.Add(new StatsAnswerRow(a.Key, session, day, !inAgent, inAgent, item.IsAgent ? agentType : "", a.Model,
                    StatsAnswerRow.TierOf(a.Usage), a.Effort, a.Usage, a.At));
                if (item.IsAgent && !_agentDone)
                {
                    _agentDone = true;
                    run.AddAgentFile(item.InheritKey, session, day, agentType);
                }
            }

            foreach (var use in line.Uses)
            {
                if (use.Kind == AgentCallKind)
                {
                    if (!item.IsAgent) run.AddCall(use.Id, use.AgentType ?? "");
                    continue;
                }
                if (line.At is not { } at) continue;
                run.Rows.Uses.Add(new StatsToolUseRow(use.Id, session, Day(at), use.Kind, use.Key, use.File, inAgent, ByUser: false));
                _calls.TryAdd(use.Id, new HintCall(use.Kind, use.Key, use.FullPath, line.Cwd));
            }
            run.Rows.Results.AddRange(line.Results);
            CountHints(line, session);

            if (line.UserSkill is { } name)
            {
                // eine neue Befehlszeile ersetzt eine wartende (die verfällt)
                _waiting = line.LineUuid is { Length: > 0 } uuid ? new Waiting(uuid, name, offset, line.At, inAgent) : null;
            }
            else if (line.SkillContentChars is { } chars && _waiting is { } w
                     && string.Equals(line.ParentUuid, w.Uuid, StringComparison.Ordinal))
            {
                _waiting = null;
                if ((w.At ?? line.At) is { } at)
                {
                    var id = UserPrefix + w.Uuid;
                    run.Rows.Uses.Add(new StatsToolUseRow(id, session, Day(at), SkillKind, w.Name, null, w.InAgent, ByUser: true));
                    run.Rows.Results.Add(new StatsToolResult(id, chars, 0));
                }
            }
        }

        /// <summary>Vorkommen und Stand der Zeile (Regeln im Kopf von StatsScanner.cs, Hinweise).</summary>
        private void CountHints(StatsLine line, string session)
        {
            if (line.Hints is null && line.ResultHints is null) return;
            if (string.IsNullOrWhiteSpace(line.LineUuid) || line.At is not { } at) return;
            if (line.Hints is { } hints)
            {
                foreach (var s in hints.Sightings) AddHint(s, $"{line.LineUuid}/{s.Index}", at, hints.Cwd);
                if (hints.Stand is { } stand && !item.IsAgent && !line.Sidechain)
                    run.Rows.Stands.Add(new HintStandRow(stand.Kind, session, at, new HintStandData(hints.Version, stand).ToJson()));
            }
            foreach (var s in line.ResultHints ?? []) AddHint(s, $"{line.LineUuid}/{s.ToolUseId}", at, line.Cwd);
        }

        private void AddHint(HintSighting s, string key, DateTimeOffset at, string? cwd)
        {
            var subject = s.Rule switch
            {
                RuleRead => CallOf(s.ToolUseId, cwd) is { Kind: ToolKind, Key: ReadTool } read ? AbsolutePath(read.File, read.Cwd) : null,
                RuleMcp => CallOf(s.ToolUseId, cwd) is { Kind: McpKind } mcp ? mcp.Key : null,
                _ => s.Subject,
            };
            if (string.IsNullOrWhiteSpace(subject)) return;
            run.Rows.Hints.Add(new HintRow(key, Day(at), s.Rule, subject, at, s.Numbers));
        }

        /// <summary>Der Aufruf einer Kennung: aus diesem Dateilauf, sonst aus dem Speicher (dort gilt ein relativer Pfad zum
        /// <paramref name="cwd"/> der Zeile des Vorkommens); null = unbekannt.</summary>
        private HintCall? CallOf(string? toolUseId, string? cwd)
        {
            if (string.IsNullOrEmpty(toolUseId)) return null;
            if (_calls.TryGetValue(toolUseId, out var known)) return known;
            return run.UseOf(toolUseId) is { } stored ? new HintCall(stored.Kind, stored.Key, stored.File, cwd) : null;
        }

        /// <summary>Datum des Zeitstempels in der Zeitzone des Laufs; an den Rändern des Wertebereichs das UTC-Datum.</summary>
        private DateOnly Day(DateTimeOffset at)
        {
            try
            {
                return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, run.Zone).DateTime);
            }
            catch (ArgumentOutOfRangeException)
            {
                return DateOnly.FromDateTime(at.UtcDateTime);
            }
        }
    }

    private static bool IsStreamError(Exception e) =>
        e is IOException or UnauthorizedAccessException or ObjectDisposedException or NotSupportedException;
}
