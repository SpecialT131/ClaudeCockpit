// UsageLedger.cs – zählt aus Claudes Protokollzeilen, was die Sitzung kostet und was in den Kontext geladen wird
// Zweck: je Agentenart, Teammate und Workflow die Token „neu“
//        (Eingabe + Cache-Schreiben + Ausgabe) und „aus dem Cache“, je Datei die Ladungen von Anweisungsdateien
//        (attachment instructions und nested_memory, Rückfall: Hook InstructionsLoaded) und die Lesezugriffe (Read, volle
//        Länge des Ergebnisses), dazu die letzte Markdown-Fassung von /context. Liest rohes JSON je Zeile (nicht über TranscriptLine, das
//        Ergebnisse auf 20 000 Zeichen kürzt), aber nur über die sicheren Helfer aus Text/Json.cs (einsame
//        Ersatzzeichen werfen dort nicht). Entdoppelt nach message.id, tool_use_id und uuid, damit Nachlesen und
//        Weiterlesen dieselben Zeilen nicht doppelt zählen. Antworten mit künstlichem Modell zählen nicht. Keine festen Listen von Modellen, Agentenarten, Skills
//        oder Servern.
//        Geschätzte Token = Zeichen / Faktor; liegt eine /context-Ausgabe vor, eicht der Ledger
//        den Faktor an den Memory-Dateien, die er selbst geladen sah, und nimmt deren Token genau. Threadsicher
//        (eine Sperre; Pumpe und Hooks rufen von verschiedenen Threads). „Größte Posten“ ohne die MCP-Server aus
//        „Other MCP tools, by server“.
//        Gezählt wird je Schlüssel des Akteurs; Gruppe und Art kommen erst beim Bericht
//        aus dem aktuellen Akteur je Schlüssel (der zuletzt übergebene oder UpdateActor) – berichtigt der Tracker später
//        Art oder Typ (Platzhalter „agent“ → echter Typ, Subagent → Teammate), stehen alle bisherigen Zahlen unter der
//        neuen Gruppe, ohne dass etwas doppelt zählt. Ebenso der Grund „Agent ‹Gruppe›“ und die Spalte „von wem“.
//        je geladener Datei die Art roh und der Auslöser (Triggers:
//        trigger_file_path des Hooks InstructionsLoaded, normalisiert; das Protokoll trägt ihn nicht). Der Hook ergänzt eine
//        Zeile aus dem Protokoll – zugeordnet über den normalisierten Pfad und den Akteur, gleich ob er vor oder nach der
//        Zeile kam – und zählt dabei nicht mit; der Rückfall nur aus Hooks bleibt, wie er war.
// Stand: 2026-12-06
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Usage;

public enum ActorKind { Main, Subagent, Teammate, WorkflowAgent }

/// <summary>Wer eine Zeile geschrieben hat. <paramref name="Key"/> unterscheidet Läufe (Agent-Kennung, „main“),
/// <paramref name="Group"/> ist die Gruppe der Tabelle (Hauptsitzung, Agentenart, Name des Teammates bzw. Workflows).</summary>
public sealed record UsageActor(string Key, ActorKind Kind, string Group);

public sealed class UsageLedger
{
    private const long BigThreshold = 10_000;
    private const int TopCount = 10;
    private const string MainGroup = "Hauptsitzung";

    private readonly object _gate = new();
    private readonly double _defaultCharsPerToken;
    private long _version;

    private sealed record MessageUsage(string ActorKey, string? Model, long New, long Cached);

    /// <summary>Grund einer Ladung; mit <paramref name="AgentKey"/> heißt er beim Bericht „Agent ‹Gruppe des Akteurs›“.</summary>
    private readonly record struct Reason(string Text, string? AgentKey, string? Code = null);

    private sealed class FileAcc
    {
        public string Path = "";
        public int Count;
        public long LastChars = -1; // -1: Größe unbekannt (nur Hook)
        public readonly List<Reason> Reasons = [];
        public readonly List<(string ActorKey, int Count)> By = [];
        public readonly List<string> Kinds = [];
        public readonly List<string> Triggers = [];

        public void Add(string actorKey, Reason reason, long chars)
        {
            Count++;
            if (chars >= 0) LastChars = chars;
            if (!Reasons.Contains(reason)) Reasons.Add(reason);
            var i = By.FindIndex(b => b.ActorKey == actorKey);
            if (i < 0) By.Add((actorKey, 1)); else By[i] = (actorKey, By[i].Count + 1);
        }

        /// <summary>Art und Auslöser merken (eindeutig, Reihenfolge des ersten Auftretens); zählt nichts.</summary>
        public void Note(string? kind, string? trigger)
        {
            AddKind(Kinds, kind);
            AddTrigger(Triggers, trigger);
        }
    }

    /// <summary>Was ein Hook <c>InstructionsLoaded</c> über eine Ladung weiß (ergänzt die Zeile aus dem Protokoll).</summary>
    private readonly record struct HookDetail(string ActorKey, string? Kind, string? Trigger);

    private static string PathKey(string path) => path.Replace('/', '\\');

    private static void AddKind(List<string> kinds, string? kind)
    {
        if (!string.IsNullOrWhiteSpace(kind) && !kinds.Contains(kind, StringComparer.Ordinal)) kinds.Add(kind);
    }

    private static void AddTrigger(List<string> triggers, string? trigger)
    {
        if (string.IsNullOrWhiteSpace(trigger)) return;
        var path = PathKey(trigger);
        if (!triggers.Contains(path, StringComparer.OrdinalIgnoreCase)) triggers.Add(path);
    }

    private readonly Dictionary<string, UsageActor> _actors = new(StringComparer.Ordinal);   // Schlüssel → aktueller Akteur
    private readonly Dictionary<string, MessageUsage> _messages = [];
    private readonly Dictionary<string, FileAcc> _instructions = new(StringComparer.OrdinalIgnoreCase); // aus dem Protokoll
    private readonly Dictionary<string, FileAcc> _hookLoads = new(StringComparer.OrdinalIgnoreCase);    // Rückfall
    private readonly Dictionary<string, List<HookDetail>> _hookDetails = new(StringComparer.OrdinalIgnoreCase);   // Pfad → Hooks
    private readonly Dictionary<string, FileAcc> _reads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _readTargets = [];          // tool_use_id → Pfad
    private readonly HashSet<string> _seen = [];                            // Entdoppelung (Art|Schlüssel)
    private readonly HashSet<string> _compactPending = [];                  // Akteure, deren nächste instructions nach /compact kommen
    private readonly List<string> _skillNames = [];
    private readonly List<string> _mcpNames = [];
    private ContextReport? _lastReport;
    private DateTimeOffset? _lastReportAt;
    private bool _attachmentLoads;

    public UsageLedger(double defaultCharsPerToken = 2.0) =>
        _defaultCharsPerToken = defaultCharsPerToken > 0 ? defaultCharsPerToken : 2.0;

    /// <summary>Steigt mit jeder Änderung des Zählstands (nicht bei bekannten Zeilen).</summary>
    public long Version
    {
        get { lock (_gate) return _version; }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _actors.Clear(); _messages.Clear(); _instructions.Clear(); _hookLoads.Clear(); _hookDetails.Clear(); _reads.Clear(); _readTargets.Clear();
            _seen.Clear(); _compactPending.Clear(); _skillNames.Clear(); _mcpNames.Clear();
            _lastReport = null; _lastReportAt = null; _attachmentLoads = false;
            _version++;
        }
    }

    // --- Eingang ---

    /// <summary>Eine Protokollzeile (rohes JSON); wirft nie, kaputte und fremde Zeilen ergeben nichts.</summary>
    public void ApplyLine(UsageActor actor, string jsonLine)
    {
        if (string.IsNullOrWhiteSpace(jsonLine)) return;
        try
        {
            using var doc = JsonDocument.Parse(jsonLine);
            lock (_gate)
            {
                if (Remember(actor) | Apply(actor, doc.RootElement, jsonLine)) _version++;
            }
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { }
    }

    /// <summary>Meldung des Hooks <c>InstructionsLoaded</c>; zählt nur, solange keine instructions-Zeile aus dem Protokoll
    /// kam (Rückfall: die Zeile nennt dieselbe Ladung mit Inhalt). Art (<paramref name="memoryType"/>) und Auslöser
    /// (<paramref name="triggerFilePath"/>) ergänzen auch die Zeile aus dem Protokoll mit demselben Pfad und Akteur.</summary>
    public void ApplyInstructionsLoaded(UsageActor actor, string filePath, string? memoryType, string? loadReason,
        string? triggerFilePath = null)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        lock (_gate)
        {
            Remember(actor);
            Add(_hookLoads, filePath, actor.Key, HookReason(loadReason), -1, memoryType).Note(null, triggerFilePath);
            var detail = new HookDetail(actor.Key, memoryType, triggerFilePath);
            if (!_hookDetails.TryGetValue(PathKey(filePath), out var details)) _hookDetails[PathKey(filePath)] = details = [];
            if (!details.Contains(detail)) details.Add(detail);
            _version++;
        }
    }

    /// <summary>Neue Gruppe bzw. Art für den Schlüssel von <paramref name="actor"/> (der Tracker weiß es jetzt genauer): Alle
    /// bisherigen Zahlen dieses Schlüssels stehen im Bericht unter ihr. Unverändert → keine neue Version.</summary>
    public void UpdateActor(UsageActor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        lock (_gate)
        {
            if (Remember(actor)) _version++;
        }
    }

    /// <summary>Merkt den Akteur als aktuellen seines Schlüssels; true, wenn sich dadurch der Bericht ändert (ein anderer
    /// Akteur desselben Schlüssels war schon bekannt).</summary>
    private bool Remember(UsageActor actor)
    {
        if (_actors.TryGetValue(actor.Key, out var old) && old == actor) return false;
        _actors[actor.Key] = actor;
        return old is not null;
    }

    private UsageActor ActorOf(string key) => _actors.TryGetValue(key, out var a) ? a : new UsageActor(key, ActorKind.Subagent, key);

    private static Reason HookReason(string? loadReason) => loadReason switch
    {
        "session_start" => CodedReason("start"),
        "compact" => CodedReason("compact"),
        "path_glob_match" => CodedReason("rule"),
        "nested_traversal" => CodedReason("subfolder"),
        { Length: > 0 } other => new Reason(other, null),   // unbekanntes Wort aus Claudes Daten: bleibt Text, ohne Code
        _ => CodedReason("start"),
    };

    /// <summary>Grund mit Code (start, compact, rule, subfolder) und dem deutschen Wort für die alten Felder.</summary>
    private static Reason CodedReason(string code) => new(code switch { "compact" => "/compact", "rule" => "Regel", "subfolder" => "Unterordner", _ => "Start" }, null, code);

    // --- Zeilen ---

    private bool Apply(UsageActor actor, JsonElement root, string raw)
    {
        if (root.ValueKind != JsonValueKind.Object) return false;
        return root.StrictStr("type") switch
        {
            "assistant" => ApplyAssistant(actor, root, raw),
            "user" => ApplyUser(actor, root, raw),
            "attachment" => ApplyAttachment(actor, root, raw),
            "system" => ApplySystem(actor, root, raw),
            _ => false,
        };
    }

    private static string LineKey(JsonElement root, string raw) =>
        root.StrictStr("uuid") is { Length: > 0 } uuid ? uuid : "raw:" + raw.Length + ":" + raw.GetHashCode();

    private bool ApplyAssistant(UsageActor actor, JsonElement root, string raw)
    {
        if (!root.TryGet("message", out var msg) || msg.ValueKind != JsonValueKind.Object) return false;
        var changed = false;
        var model = msg.TextOf("model");
        var synthetic = ModelNames.IsSynthetic(model);
        if (!synthetic && msg.TryGet("usage", out var u) && u.ValueKind == JsonValueKind.Object)
        {
            var key = actor.Key + "|" + (msg.TextOf("id") ?? "u:" + LineKey(root, raw));
            var value = new MessageUsage(actor.Key, model,
                u.Long("input_tokens") + u.Long("cache_creation_input_tokens") + u.Long("output_tokens"), u.Long("cache_read_input_tokens"));
            if (!_messages.TryGetValue(key, out var old) || old != value) { _messages[key] = value; changed = true; }
        }
        if (msg.TryGet("content", out var content) && content.ValueKind == JsonValueKind.Array)
            foreach (var block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object || block.StrictStr("type") != "tool_use" || block.StrictStr("name") != "Read") continue;
                if (block.StrictStr("id") is not { Length: > 0 } id) continue;
                if (!block.TryGet("input", out var input) || input.StrictStr("file_path") is not { Length: > 0 } path) continue;
                _readTargets[id] = path; // nur Merkzettel, ändert den Bericht nicht
            }
        return changed;
    }

    private bool ApplyUser(UsageActor actor, JsonElement root, string raw)
    {
        if (!root.TryGet("message", out var msg) || msg.ValueKind != JsonValueKind.Object || !msg.TryGet("content", out var content)) return false;
        if (content.ValueKind == JsonValueKind.String)
        {
            if (actor.Kind != ActorKind.Main || !root.Bool("isMeta")) return false;
            var text = content.GetStringOrReplacement();
            if (!ContextReport.IsReportText(text) || !_seen.Add("report|" + LineKey(root, raw))) return false;
            if (ContextReport.Parse(text!) is not { } report) return false;
            _lastReport = report;
            _lastReportAt = root.TextOf("timestamp") is { } ts && DateTimeOffset.TryParse(ts, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : null;
            return true;
        }
        if (content.ValueKind != JsonValueKind.Array) return false;
        var changed = false;
        foreach (var block in content.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object || block.StrictStr("type") != "tool_result") continue;
            if (block.StrictStr("tool_use_id") is not { Length: > 0 } id || block.Bool("is_error")) continue;
            var path = _readTargets.GetValueOrDefault(id) ?? FallbackReadPath(root);
            if (path is null || !_seen.Add("read|" + id)) continue;
            Add(_reads, path, actor.Key, new Reason("", null), ResultChars(block));
            changed = true;
        }
        return changed;
    }

    /// <summary>Pfad aus <c>toolUseResult.file.filePath</c>, falls das tool_use nicht bekannt ist (nur bei Read vorhanden).</summary>
    private static string? FallbackReadPath(JsonElement root) =>
        root.TryGet("toolUseResult", out var r) && r.TryGet("file", out var f) && f.StrictStr("filePath") is { Length: > 0 } p ? p : null;

    /// <summary>Volle Länge des Ergebnistextes (Zeichenkette oder Textblöcke), nie gekürzt.</summary>
    private static long ResultChars(JsonElement block)
    {
        if (!block.TryGet("content", out var c)) return 0;
        if (c.ValueKind == JsonValueKind.String) return c.GetStringOrReplacement()?.Length ?? 0;
        if (c.ValueKind != JsonValueKind.Array) return 0;
        long sum = 0;
        foreach (var part in c.EnumerateArray())
            if (part.ValueKind == JsonValueKind.Object && part.StrictStr("type") == "text") sum += part.Str("text")?.Length ?? 0;
        return sum;
    }

    private bool ApplySystem(UsageActor actor, JsonElement root, string raw)
    {
        if (root.StrictStr("subtype") != "compact_boundary" || !_seen.Add("compact|" + actor.Key + "|" + LineKey(root, raw))) return false;
        _compactPending.Add(actor.Key);
        return true;
    }

    private bool ApplyAttachment(UsageActor actor, JsonElement root, string raw)
    {
        if (!root.TryGet("attachment", out var att) || att.ValueKind != JsonValueKind.Object) return false;
        var line = LineKey(root, raw);
        switch (att.StrictStr("type"))
        {
            case "instructions":
                return ApplyInstructions(actor, att, line);
            case "nested_memory":
                return ApplyNested(actor, att, line);
            case "skill_listing" when actor.Kind == ActorKind.Main:
                return _seen.Add("skills|" + line) && AddNames(_skillNames, att, "names");
            case "mcp_instructions_delta" when actor.Kind == ActorKind.Main:
                return _seen.Add("mcp|" + line) && AddNames(_mcpNames, att, "addedNames");
            default:
                return false;
        }
    }

    private bool ApplyInstructions(UsageActor actor, JsonElement att, string line)
    {
        if (!att.TryGet("files", out var files) || files.ValueKind != JsonValueKind.Array) return false;
        // Der Grund gilt für die ganze Zeile; nach /compact nur für die erste instructions-Zeile danach.
        var reason = actor.Kind != ActorKind.Main ? new Reason("", actor.Key)   // „Agent ‹Gruppe›“, Gruppe erst beim Bericht
            : _compactPending.Contains(actor.Key) ? CodedReason("compact") : CodedReason("start");
        var any = false;
        foreach (var file in files.EnumerateArray())
        {
            if (file.ValueKind != JsonValueKind.Object || file.Str("path") is not { Length: > 0 } path) continue;
            if (!_seen.Add("instr|" + actor.Key + "|" + line + "|" + path)) continue;
            Add(_instructions, path, actor.Key, reason, file.Str("content")?.Length ?? 0, file.Str("type"));   // Art roh
            any = true;
        }
        if (any) { _attachmentLoads = true; _compactPending.Remove(actor.Key); }
        return any;
    }

    private bool ApplyNested(UsageActor actor, JsonElement att, string line)
    {
        if (!att.TryGet("content", out var c) || c.ValueKind != JsonValueKind.Object) return false;
        var path = c.Str("path") is { Length: > 0 } p ? p : att.Str("path");
        if (string.IsNullOrEmpty(path) || !_seen.Add("nested|" + actor.Key + "|" + line + "|" + path)) return false;
        Add(_instructions, path, actor.Key, CodedReason(c.Bool("isRule") ? "rule" : "subfolder"), c.Str("content")?.Length ?? 0,
            c.Str("type"));   // Art roh
        _attachmentLoads = true;
        return true;
    }

    private static bool AddNames(List<string> target, JsonElement att, string field)
    {
        if (!att.TryGet(field, out var names) || names.ValueKind != JsonValueKind.Array) return false;
        var changed = false;
        foreach (var n in names.EnumerateArray())
            if (n.GetStringOrReplacement() is { Length: > 0 } s && !target.Contains(s)) { target.Add(s); changed = true; }
        return changed;
    }

    private static FileAcc Add(Dictionary<string, FileAcc> into, string path, string actorKey, Reason reason, long chars, string? kind = null)
    {
        var key = PathKey(path);
        if (!into.TryGetValue(key, out var acc)) into[key] = acc = new FileAcc { Path = path };
        acc.Add(actorKey, reason, chars);
        acc.Note(kind, null);
        return acc;
    }

    // --- Bericht ---

    public UsageReport Report()
    {
        lock (_gate)
        {
            var useHooks = !_attachmentLoads && _hookLoads.Count > 0;
            var loads = useHooks ? _hookLoads : _instructions;

            // Eichung: Zeichen aus dem Protokoll gegen Token aus Claudes Tabelle, nur für Dateien in beiden.
            var exact = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (_lastReport is { } rep)
                foreach (var m in rep.MemoryFiles) exact[m.Name.Replace('/', '\\')] = m.Tokens;
            long calChars = 0, calTokens = 0;
            foreach (var (key, acc) in loads)
                if (acc.LastChars > 0 && exact.TryGetValue(key, out var t) && t > 0) { calChars += acc.LastChars; calTokens += t; }
            var calibrated = calTokens > 0;
            var cpt = calibrated ? (double)calChars / calTokens : _defaultCharsPerToken;

            // Zeilen aus dem Protokoll bekommen Art und Auslöser der passenden Hooks (Pfad und Akteur); der Rückfall trägt sie selbst.
            var instructions = loads.Select(kv => ToRow(kv.Value, cpt, exact.TryGetValue(kv.Key, out var t) ? t : null,
                    useHooks ? null : _hookDetails.GetValueOrDefault(kv.Key)))
                .OrderByDescending(Total).ThenBy(r => r.Path, StringComparer.Ordinal).ToList();
            var reads = _reads.Values.Select(a => ToRow(a, cpt, null, null)).OrderByDescending(Total).ThenBy(r => r.Path, StringComparer.Ordinal).ToList();

            var top = new List<TopItem>();
            top.AddRange(instructions.Select(r => ToTop("instruction", r)));
            top.AddRange(reads.Select(r => ToTop("read", r)));
            if (_lastReport is { } last)
            {
                // MCP-Server nicht: Ihre Spalte heißt „Tokens if all were loaded“, die Werkzeuge sind deferred und
                // liegen nicht im Kontext (gemessen: „Tokens“ im Kopf = Summe ohne diese Zeilen). Sie bleiben im
                // Kontext-Teil (ContextSection.Last) und stehen dort als „wenn alle geladen“.
                top.AddRange(Items("skill", last.Skills));
                top.AddRange(Items("agent-definition", last.CustomAgents));
            }
            var topList = top.OrderByDescending(t => t.TotalTokens).ThenBy(t => t.Name, StringComparer.Ordinal).Take(TopCount).ToList();

            return new UsageReport(topList, AgentRows(), instructions, reads,
                new ContextSection(_lastReport, _lastReportAt, _skillNames.ToList(), _mcpNames.ToList()),
                cpt, calibrated, useHooks);
        }
    }

    private static long Total(FileRow r) => r.TokensPerLoad * r.Count;

    /// <summary>Zeile einer Dateiliste; „von wem“ und „Agent ‹Gruppe›“ nach dem aktuellen Akteur je Schlüssel, in der
    /// Reihenfolge des ersten Auftretens. <paramref name="hooks"/>: Hooks mit demselben Pfad – nur die eines Akteurs dieser
    /// Zeile ergänzen Art und Auslöser, gezählt wird nichts.</summary>
    private FileRow ToRow(FileAcc a, double cpt, long? exactTokens, List<HookDetail>? hooks)
    {
        var tokens = exactTokens ?? (a.LastChars > 0 ? (long)Math.Round(a.LastChars / cpt, MidpointRounding.AwayFromZero) : 0);
        var by = a.By.GroupBy(b => ActorOf(b.ActorKey).Group, StringComparer.Ordinal)
            .Select(g => new CountBy(g.Key, g.Sum(b => b.Count), ActorOf(g.First().ActorKey).Kind)).ToList();
        var reasons = a.Reasons.Select(r => r.AgentKey is { } agent ? "Agent " + ActorOf(agent).Group : r.Text)
            .Where(r => r.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        // Dieselben Gründe als Bedeutung: Agent-Gründe mit Gruppe und Art, damit die Seite den Text in ihrer Sprache baut.
        var items = new List<ReasonItem>();
        foreach (var r in a.Reasons)
        {
            var item = r.AgentKey is { } key ? new ReasonItem(null, ActorOf(key).Group, ActorOf(key).Kind) : new ReasonItem(r.Text, null, ActorKind.Subagent, r.Code);
            if (item.Text is { Length: 0 } || items.Contains(item)) continue;
            items.Add(item);
        }
        var kinds = new List<string>(a.Kinds);
        var triggers = new List<string>(a.Triggers);
        if (hooks is not null)
            foreach (var hook in hooks)
            {
                if (!a.By.Exists(b => b.ActorKey == hook.ActorKey)) continue;
                AddKind(kinds, hook.Kind);
                AddTrigger(triggers, hook.Trigger);
            }
        return new FileRow(a.Path, a.Count, by, reasons, tokens, exactTokens is null, tokens > BigThreshold, kinds, triggers, items);
    }

    private static TopItem ToTop(string kind, FileRow r) =>
        new(kind, LastSegment(r.Path), r.Path, r.TokensPerLoad * r.Count, r.TokensPerLoad, r.Count, r.Big, r.Approx);

    /// <summary>Posten aus der Markdown-Fassung; Sammelzeilen („and ‹n› more“, Feld More) sind keine einzelnen Posten.</summary>
    private static IEnumerable<TopItem> Items(string kind, IReadOnlyList<NamedTokens> list) =>
        list.Where(n => !n.IsCollapsed)
            .Select(n => new TopItem(kind, n.Name, null, n.Tokens, n.Tokens, 1, n.Tokens > BigThreshold, n.Approx));

    private static string LastSegment(string path)
    {
        var t = path.TrimEnd('\\', '/');
        var i = t.LastIndexOfAny(['\\', '/']);
        return i >= 0 ? t[(i + 1)..] : t;
    }

    private List<AgentRow> AgentRows()
    {
        var groups = new Dictionary<(ActorKind, string), (HashSet<string> Actors, List<string> Models, long New, long Cached)>();
        foreach (var m in _messages.Values)
        {
            var actor = ActorOf(m.ActorKey);   // Gruppe und Art des aktuellen Akteurs
            var key = (actor.Kind, actor.Group);
            if (!groups.TryGetValue(key, out var g)) groups[key] = g = ([], [], 0, 0);
            g.Actors.Add(m.ActorKey);
            if (m.Model is { } model && !g.Models.Contains(model)) g.Models.Add(model);
            groups[key] = (g.Actors, g.Models, g.New + m.New, g.Cached + m.Cached);
        }
        var total = groups.Values.Sum(g => g.New);
        return groups.Select(kv => new AgentRow(kv.Key.Item2, kv.Key.Item1, kv.Value.Actors.Count, kv.Value.Models, kv.Value.New, kv.Value.Cached,
                total > 0 ? (double)kv.Value.New / total : 0))
            .OrderBy(r => r.Kind == ActorKind.Main ? 0 : 1).ThenByDescending(r => r.New).ThenBy(r => r.Group, StringComparer.Ordinal).ToList();
    }
}
