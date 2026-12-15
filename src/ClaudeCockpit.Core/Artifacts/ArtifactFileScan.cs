// ArtifactFileScan.cs – liest Bezüge auf Artefakte und die Fakten der Sitzung aus einem Protokoll ab einem Versatz
// Zweck: Gemeinsamer Leser für das Nachlesen der Stufe A (ArtifactTranscriptReader, immer ab 0) und das Artefakt-Verzeichnis. Liefert je Datei die Bezüge (ArtifactRef: Aufruf, Zeit, Sitzung, Agent, cwd),
//        die Typen aus quickstart, die Fakten der Sitzung und den Versatz, ab dem der nächste Lauf weiterliest.
// Stand: 2026-12-15
using System.Globalization;
using System.Text.Json;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Ein Bezug auf ein Artefakt aus einem Protokoll oder einem Hook: Aufruf, Zeit, Sitzung, Agent (Kennung) und
/// Arbeitsordner der Zeile.</summary>
public sealed record ArtifactRef(ArtifactCall Call, DateTimeOffset At, string? SessionId, string? AgentId, string? Cwd);

/// <summary>Fakten einer Sitzung aus dem gelesenen Teil eines Protokolls (Regeln im Kopf von <see cref="ArtifactFileScan"/>).</summary>
public sealed record ArtifactSessionFacts(string SessionId, string? Cwd, string? CustomTitle, string? AiTitle, string? FirstPrompt,
    DateTimeOffset? First, DateTimeOffset? Last);

/// <summary>Ergebnis eines Laufs: Bezüge in Reihenfolge der Datei, Typen aus <c>quickstart</c>, Fakten der Sitzung (oder null),
/// Versatz für den nächsten Lauf und gelesene Bytes.</summary>
public sealed record ArtifactScanResult(IReadOnlyList<ArtifactRef> Refs, IReadOnlyList<ArtifactTypeInfo> Types,
    ArtifactSessionFacts? Facts, long ResumeOffset, long BytesRead);

public static class ArtifactFileScan
{
    /// <summary>
    /// Ein offener Aufruf (tool_use eines Artefakt-Werkzeugs ohne Ergebnis) wird nach so vielen weiteren
    /// vollständigen Zeilen vergessen. Claude schreibt das Ergebnis eines Artefakt-Aufrufs wenige Zeilen nach dem Aufruf. Ohne Grenze hielte ein Aufruf, dessen Ergebnis
    /// nie kommt (Absturz, gestoppter Agent), ResumeOffset für immer fest, und jeder 60-s-Lauf läse die wachsende Datei ab
    /// dort neu (Gedächtnisregel „Ressourcen vor Tempo“); 2000 Zeilen lassen parallelen Werkzeugen reichlich Platz.
    /// </summary>
    internal const int MaxOpenToolUseLines = 2000;

    /// <summary>In so vielen ersten Zeilen wird bis zum ersten Zeitstempel jede Zeile geparst.</summary>
    private const int FirstTimeLines = 64;

    /// <summary>So viele letzte Zeilen (je höchstens <see cref="TailMaxChars"/> Zeichen) liefern den letzten Zeitstempel.</summary>
    private const int TailLines = 8;

    private const int TailMaxChars = 1024 * 1024;

    /// <summary>Liest ab <paramref name="fromOffset"/> (Regeln im Kopf). Der Stream muss lesbar und suchbar sein; der Aufrufer
    /// besitzt ihn. Wirft nie (Abbruch → was bis dahin gelesen wurde, <c>ResumeOffset</c> passend).</summary>
    /// <param name="isAgentTranscript">true für Protokolle von Subagenten, Teammates und Workflow-Agenten.</param>
    /// <param name="agentId">Agentenkennung, die jeder Bezug trägt (Hauptprotokoll: null).</param>
    public static ArtifactScanResult Scan(Stream stream, long fromOffset, bool isAgentTranscript, string? agentId, CancellationToken ct)
    {
        if (fromOffset < 0) fromOffset = 0;
        var state = new ScanState(isAgentTranscript, agentId, searchFirstPrompt: !isAgentTranscript && fromOffset == 0);
        var resume = fromOffset;
        var endOfData = fromOffset;
        try
        {
            ArgumentNullException.ThrowIfNull(stream);
            stream.Seek(fromOffset, SeekOrigin.Begin);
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
                        // Die gehaltene Zeile endete mit „\n“, sonst gäbe es keine nächste.
                        state.Process(held, fromOffset + held.Offset);
                        resume = fromOffset + line.Offset;
                    }
                    held = line;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException or NotSupportedException)
            {
                stopped = true;   // Datei während des Lesens verschwunden oder gesperrt: was bis hier ausgewertet ist, zählt
            }
            endOfData = TranscriptFileScan.SafePosition(stream, fromOffset);
            if (!stopped && held is not null && !ct.IsCancellationRequested
                && TranscriptFileScan.LineEnd(stream, fromOffset + held.Offset + held.Length, endOfData) is { } end)
            {
                state.Process(held, fromOffset + held.Offset);
                resume = end;
            }
        }
        catch
        {
            // Suchen nicht möglich oder Unerwartetes: was bis hier ausgewertet ist, zählt
            endOfData = Math.Max(endOfData, resume);
        }
        if (state.OldestPending is { } pending && pending < resume) resume = pending;
        ArtifactSessionFacts? facts;
        try
        {
            facts = state.Facts();
        }
        catch
        {
            facts = null;
        }
        return new ArtifactScanResult(state.Refs, state.Types, facts, resume, Math.Max(0, endOfData - fromOffset));
    }

    /// <summary>Zustand eines Laufs: offene Aufrufe, Bezüge, Typen und Fakten.</summary>
    private sealed class ScanState(bool isAgentTranscript, string? agentId, bool searchFirstPrompt)
    {
        // offene Aufrufe: Werkzeug, Eingabe, Versatz der tool_use-Zeile und ihre Nummer im Lauf (für MaxOpenToolUseLines)
        private readonly Dictionary<string, (string Name, JsonElement Input, long Offset, int Line)> _pending = new(StringComparer.Ordinal);
        private readonly HashSet<string> _done = new(StringComparer.Ordinal);
        private readonly Queue<RawLine> _tail = new(TailLines);
        private int _lines;
        private string? _sessionId;
        private string? _cwd;
        private string? _customTitle;
        private string? _aiTitle;
        private string? _firstPrompt;
        private bool _firstPromptDone;
        private DateTimeOffset? _first;
        private DateTimeOffset? _lastParsed;

        public List<ArtifactRef> Refs { get; } = [];
        public List<ArtifactTypeInfo> Types { get; } = [];

        /// <summary>Versatz der ältesten tool_use-Zeile ohne Ergebnis; null, wenn keine offen ist.</summary>
        public long? OldestPending => _pending.Count == 0 ? null : _pending.Values.Min(p => p.Offset);

        public ArtifactSessionFacts? Facts()
        {
            if (_sessionId is null) return null;
            var last = TailTime() ?? _lastParsed;
            if (last is not null && _first is not null && last < _first) last = _first;
            return new ArtifactSessionFacts(_sessionId, _cwd, _customTitle, _aiTitle, _firstPrompt, _first, last);
        }

        /// <summary>Wertet eine vollständige Zeile aus (Vorfilter, dann JSON). Wirft nie: Was die Auswertung einer Zeile auch
        /// wirft, die Zeile gilt als ausgewertet, und der Lauf geht weiter (sonst bliebe die Datei an ihr hängen).</summary>
        public void Process(RawLine line, long offset)
        {
            _lines++;
            ForgetStalePending();
            try
            {
                var json = line.Json;
                if (json.StartsWith("{\"type\":\"api-", StringComparison.Ordinal)) return;
                if (json.Length <= TailMaxChars)
                {
                    if (_tail.Count == TailLines) _tail.Dequeue();
                    _tail.Enqueue(line);
                }
                var hasLink = ArtifactPromptLinks.HasLinkCandidate(json);
                var needPrompt = searchFirstPrompt && !_firstPromptDone;
                var wanted = HasToolReference(json) || hasLink
                    || json.Contains("\"custom-title\"", StringComparison.Ordinal)
                    || json.Contains("\"ai-title\"", StringComparison.Ordinal)
                    || (_cwd is null && json.Contains("\"cwd\":\"", StringComparison.Ordinal))
                    || (needPrompt && json.Contains("\"type\":\"user\"", StringComparison.Ordinal))
                    || (_first is null && _lines <= FirstTimeLines);
                if (!wanted) return;
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return;
                Apply(root, line, offset, hasLink, needPrompt);
            }
            catch
            {
                // kaputte Zeile (oder rohes einsames Ersatzzeichen) oder ein Fehler in der Auswertung: Zeile überspringen
            }
        }

        /// <summary>vergisst offene Aufrufe, nach deren tool_use-Zeile schon mehr als
        /// <see cref="MaxOpenToolUseLines"/> vollständige Zeilen ohne Ergebnis kamen.</summary>
        private void ForgetStalePending()
        {
            if (_pending.Count == 0) return;
            List<string>? stale = null;
            foreach (var (id, p) in _pending)
                if (_lines - p.Line > MaxOpenToolUseLines) (stale ??= []).Add(id);
            if (stale is null) return;
            foreach (var id in stale) _pending.Remove(id);
        }

        private bool HasToolReference(string json)
        {
            if (json.Contains("\"Artifact", StringComparison.Ordinal) || json.Contains(ArtifactCalls.DocsPrefix, StringComparison.Ordinal)
                || json.Contains(ArtifactCalls.ServerPrefix, StringComparison.Ordinal)) return true;
            foreach (var id in _pending.Keys)
                if (json.Contains(id, StringComparison.Ordinal)) return true;
            return false;
        }

        private void Apply(JsonElement root, RawLine line, long offset, bool hasLink, bool needPrompt)
        {
            var at = Time(root);
            _first ??= at;
            if (at is not null) _lastParsed = at;
            var session = Str(root, "sessionId");
            _sessionId ??= session;
            var lineCwd = Str(root, "cwd");
            _cwd ??= lineCwd;
            var type = Str(root, "type");
            switch (type)
            {
                case "custom-title":
                    _customTitle = Str(root, "customTitle") ?? _customTitle;
                    return;
                case "ai-title":
                    _aiTitle = Str(root, "aiTitle") ?? _aiTitle;
                    return;
                case "assistant":
                    ToolUses(root, offset);
                    if (hasLink) Mentions(root, at, session, lineCwd);
                    return;
                case "user":
                    ToolResults(root, at, session, lineCwd);
                    break;
                case "attachment":
                    break;
                default:
                    return;
            }

            // erste Eingabe (nur Hauptprotokoll, nur user) und Links (user und queued_command)
            IReadOnlyList<string>? texts = null;
            if (needPrompt && type == "user")
            {
                texts = ArtifactPromptLinks.PromptTexts(line, isAgentTranscript);
                if (texts.Count > 0)
                {
                    _firstPrompt = texts[0];
                    _firstPromptDone = true;
                }
            }
            if (!hasLink) return;
            texts ??= ArtifactPromptLinks.PromptTexts(line, isAgentTranscript);
            foreach (var (text, link) in ArtifactPromptLinks.Pairs(texts))
            {
                var refId = ArtifactPromptLinks.RefId(session, text, link);
                if (!_done.Add(refId)) continue;
                Refs.Add(new ArtifactRef(ArtifactPromptLinks.Call(link, refId), at ?? DateTimeOffset.MinValue, session, agentId,
                    lineCwd ?? _cwd));
            }
        }

        private void ToolUses(JsonElement root, long offset)
        {
            if (!Content(root, out var content)) return;
            foreach (var block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object || Str(block, "type") != "tool_use") continue;
                var id = Str(block, "id");
                var name = Str(block, "name");
                if (string.IsNullOrEmpty(id) || name is null || !ArtifactCalls.IsCandidate(name) || _done.Contains(id)) continue;
                if (_pending.ContainsKey(id)) continue;   // doppelte Zeile: der erste Versatz hält den Lesestand
                var input = block.TryGetProperty("input", out var inp) ? inp.Clone() : default;
                _pending[id] = (name, input, offset, _lines);
            }
        }

        /// <summary>Nennungen in Claudes Antwort am Ende einer Runde: je Text und
        /// Link ein Bezug „genannt“ mit <see cref="ArtifactMentions.RefId"/>, je Kennung einmal; Zeit, Sitzung und cwd der Zeile.</summary>
        private void Mentions(JsonElement root, DateTimeOffset? at, string? session, string? lineCwd)
        {
            foreach (var text in ArtifactMentions.AnswerTexts(root))
            {
                foreach (var mention in ArtifactMentions.Find(text))
                {
                    var refId = ArtifactMentions.RefId(session, text, mention.Link);
                    if (!_done.Add(refId)) continue;
                    Refs.Add(new ArtifactRef(ArtifactMentions.Call(mention.Link, mention.Title, refId), at ?? DateTimeOffset.MinValue,
                        session, agentId, lineCwd ?? _cwd));
                }
            }
        }

        private void ToolResults(JsonElement root, DateTimeOffset? at, string? session, string? lineCwd)
        {
            if (!Content(root, out var content)) return;
            foreach (var block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object || Str(block, "type") != "tool_result") continue;
                var id = Str(block, "tool_use_id");
                if (string.IsNullOrEmpty(id) || !_pending.TryGetValue(id, out var use)) continue;
                if (!root.TryGetProperty("toolUseResult", out var result)) continue;   // Zeile ohne toolUseResult: das erste mit gilt
                _pending.Remove(id);
                _done.Add(id);
                var isError = block.TryGetProperty("is_error", out var err) && err.ValueKind == JsonValueKind.True;
                var text = ResultText(block);
                var input = use.Input.ValueKind == JsonValueKind.Undefined ? (JsonElement?)null : use.Input;
                var res = (JsonElement?)result;
                foreach (var ty in ArtifactCalls.QuickstartTypes(use.Name, input, res)) Types.Add(ty);
                if (ArtifactCalls.Interpret(use.Name, id, input, res, text, isError) is { } call)
                    Refs.Add(new ArtifactRef(call, at ?? DateTimeOffset.MinValue, session, agentId, lineCwd ?? _cwd));
            }
        }

        /// <summary>Jüngster Zeitstempel der letzten kleinen Zeilen (von hinten), sonst null.</summary>
        private DateTimeOffset? TailTime()
        {
            foreach (var line in _tail.Reverse())
            {
                try
                {
                    using var doc = JsonDocument.Parse(line.Json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object && Time(doc.RootElement) is { } t) return t;
                }
                catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
                {
                    // kaputte Zeile: die davor
                }
            }
            return null;
        }
    }

    private static bool Content(JsonElement root, out JsonElement content)
    {
        content = default;
        return root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object
            && message.TryGetProperty("content", out content) && content.ValueKind == JsonValueKind.Array;
    }

    private static DateTimeOffset? Time(JsonElement root) =>
        Str(root, "timestamp") is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t
            : null;

    private static string? ResultText(JsonElement block)
    {
        if (!block.TryGetProperty("content", out var c)) return null;
        if (c.ValueKind == JsonValueKind.String) return c.GetString();
        if (c.ValueKind != JsonValueKind.Array) return null;
        var parts = new List<string>();
        foreach (var p in c.EnumerateArray())
            if (p.ValueKind == JsonValueKind.Object && Str(p, "type") == "text" && Str(p, "text") is { } s) parts.Add(s);
        return string.Join("\n", parts);
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
