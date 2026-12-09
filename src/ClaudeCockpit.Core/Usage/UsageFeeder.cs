// UsageFeeder.cs – füttert den UsageLedger mit Claudes Protokollen der Hauptsitzung: nachlesen, dann weiterlesen
// Zweck: Der Reiter „Nutzung“ zeigt die ganze laufende Hauptsitzung, auch den
//        Teil vor einem Fortsetzen. SetSession legt das
//        Hauptprotokoll fest (andere Sitzung oder anderer Pfad → UsageLedger.Reset, alle Dateien neu), AddAgent nimmt die
//        Agenten, die der Tracker meldet. Jede Datei liest ein JsonlTailer von Byte 0 an und danach weiter
//        (FileShare.ReadWrite|Delete, Claude schreibt weiter). Pump gibt höchstens maxLines Zeilen je Aufruf an den Ledger –
//        Hauptprotokoll zuerst, dann die Agenten in der Reihenfolge des Hinzufügens – und liest je Datei höchstens 1 MiB auf
//        einmal. Ein Abbruch über das
//        Token beendet Pump und DiscoverEarlierAgents ohne Ausnahme; gelesen wird beim nächsten Aufruf, wo es stand.
// Stand: 2026-11-10
using System.Collections.Concurrent;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Usage;

public sealed class UsageFeeder : IDisposable
{
    /// <summary>Höchstens so viele Zeilen gibt <see cref="Pump"/> je Aufruf an den Ledger.</summary>
    public const int DefaultMaxLines = 2000;

    /// <summary>Höchstens so viele Bytes liest ein Aufruf des Tailers je Datei auf einmal.</summary>
    internal const int ChunkBytes = 1024 * 1024;

    /// <summary>Höchstens so viele Hook-Ladungen warten (die ältesten fallen weg).</summary>
    internal const int MaxHookLoads = 1000;

    private const string InstructionsLoaded = "InstructionsLoaded";

    /// <summary>Platzhalter des Trackers für einen noch unbekannten Agententyp (AgentTracker: Aufruf ohne Typ).</summary>
    private const string TrackerTypePlaceholder = "agent";

    private const string FallbackSubagent = "Agent";
    private const string FallbackTeammate = "Teammate";
    private const string FallbackWorkflow = "Workflow";

    /// <summary>Die Hauptsitzung im Ledger.</summary>
    public static readonly UsageActor MainActor = new("main", ActorKind.Main, "Hauptsitzung");

    private sealed class Feed(UsageActor actor, JsonlTailer tailer)
    {
        public UsageActor Actor { get; set; } = actor;
        public JsonlTailer Tailer { get; } = tailer;
        public Queue<string> Pending { get; } = new();
    }

    private sealed record HookLoad(string? SessionId, string? AgentId, string FilePath, string? MemoryType, string? LoadReason,
        string? TriggerFilePath);

    private readonly List<Feed> _feeds = [];
    private readonly Dictionary<string, Feed> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AgentTranscriptInfo> _tracked = new(StringComparer.OrdinalIgnoreCase);   // Pfad des Trackers → letzter Stand
    private readonly Dictionary<string, UsageActor> _actors = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<HookLoad> _incoming = new();
    private readonly List<HookLoad> _hookLoads = [];
    private int _incomingCount;
    private string? _sessionId;
    private string? _mainPath;
    private bool _discovered;
    private bool _atEnd;

    public UsageFeeder(UsageLedger ledger) => Ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));

    public UsageLedger Ledger { get; }

    /// <summary>Gesetzte Hauptsitzung (<see cref="SetSession"/>); null = keine.</summary>
    public string? SessionId => _sessionId;

    /// <summary>Die früheren Agenten der gesetzten Sitzung sind gesucht (<see cref="DiscoverEarlierAgents"/> lief bis zum
    /// Ende); gilt bis zur nächsten Sitzung.</summary>
    public bool Discovered => _discovered;

    /// <summary>Alles nachgelesen: ohne Sitzung immer; sonst, wenn die früheren Agenten gefunden sind und der letzte
    /// <see cref="Pump"/> jede bekannte Datei bis zu ihrem Ende las.</summary>
    public bool CaughtUp => _sessionId is null || (_discovered && _atEnd);

    /// <summary>Zahl der Pfadprüfungen (UrlPolicy.CheckLocalPath) beim Hinzufügen; für den Test, dass ein unveränderter Stand
    /// des Trackers nichts kostet.</summary>
    internal int PathChecks { get; private set; }

    // --- Akteure ---

    /// <summary>Akteur eines Protokolls nach der einen Regel (Kopf): Schlüssel aus dem Dateinamen, Gruppe nach der Art.</summary>
    public static UsageActor ActorFor(string transcriptPath, ActorKind kind, string? agentType, string? name, string? workflowName)
    {
        if (kind == ActorKind.Main) return MainActor;
        var group = kind switch
        {
            ActorKind.Teammate => NonEmpty(name) ?? NonEmpty(agentType) ?? FallbackTeammate,
            ActorKind.WorkflowAgent => NonEmpty(workflowName) ?? FallbackWorkflow,
            _ => NonEmpty(agentType) ?? FallbackSubagent,
        };
        return new UsageActor(AgentKey(transcriptPath), kind, group);
    }

    /// <summary>Akteur eines Agenten, den der Tracker meldet (dieselbe Regel; sein Platzhalter „agent“ = Typ unbekannt).</summary>
    public static UsageActor ActorFor(AgentTranscriptInfo agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        var kind = agent.Kind switch
        {
            AgentKind.Teammate => ActorKind.Teammate,
            AgentKind.WorkflowAgent => ActorKind.WorkflowAgent,
            _ => ActorKind.Subagent,
        };
        var type = agent.AgentType == TrackerTypePlaceholder ? null : agent.AgentType;
        var name = agent.Name == TrackerTypePlaceholder ? null : agent.Name;
        return ActorFor(agent.TranscriptPath, kind, type, name, agent.WorkflowName);
    }

    /// <summary>Kennung aus dem Dateinamen: <c>agent-&lt;id&gt;.jsonl</c> → <c>&lt;id&gt;</c>, sonst der Name ohne Endung.</summary>
    private static string AgentKey(string transcriptPath)
    {
        var stem = Path.GetFileNameWithoutExtension(transcriptPath ?? string.Empty);
        return AgentTracker.NormalizeAgentId(stem) ?? stem;
    }

    /// <summary>Nur die Ersatzgruppe ihrer Art – Typ, Name bzw. Workflow waren unbekannt.</summary>
    private static bool IsVague(UsageActor actor)
    {
        var fallback = actor.Kind switch
        {
            ActorKind.Teammate => FallbackTeammate,
            ActorKind.WorkflowAgent => FallbackWorkflow,
            ActorKind.Subagent => FallbackSubagent,
            _ => null,
        };
        return actor.Group == fallback;
    }

    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    // --- Dateien ---

    /// <summary>Hauptsitzung festlegen. Dieselbe Sitzung mit demselben Pfad oder ein gesperrter Pfad: nichts. Sonst
    /// <see cref="UsageLedger.Reset"/>, alle Dateien zu und neu ab Byte 0, die früheren Agenten sind neu zu suchen.</summary>
    public void SetSession(string mainTranscriptPath, string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainTranscriptPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        if (UrlPolicy.CheckLocalPath(mainTranscriptPath) is not { } path) return;
        if (sessionId == _sessionId && string.Equals(path, _mainPath, StringComparison.OrdinalIgnoreCase)) return;
        CloseFiles();
        _feeds.Clear();
        _byPath.Clear();
        _tracked.Clear();
        _actors.Clear();
        _sessionId = sessionId;
        _mainPath = path;
        _discovered = false;
        _atEnd = false;
        Ledger.Reset();
        Track(MainActor, path);
    }

    /// <summary>Agent, den der Tracker meldet (je Takt): ein unveränderter Stand kostet nur einen Vergleich; eine neue Datei
    /// wird ab Byte 0 gelesen, eine bekannte bekommt eine genauere Angabe (Kopf, „Genauere Angaben“).</summary>
    public void AddAgent(AgentTranscriptInfo agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (_sessionId is null) return;
        if (_tracked.TryGetValue(agent.TranscriptPath, out var seen) && seen == agent) return;
        _tracked[agent.TranscriptPath] = agent;
        Add(ActorFor(agent), agent.TranscriptPath, fromTracker: true);
    }

    /// <summary>Protokoll eines Agenten lesen (ab Byte 0). Ohne Sitzung, mit gesperrtem Pfad und für das Hauptprotokoll
    /// nichts; für eine bekannte Datei nur eine genauere Angabe (wie vom Tracker).</summary>
    public void AddAgent(UsageActor actor, string transcriptPath)
    {
        ArgumentNullException.ThrowIfNull(actor);
        Add(actor, transcriptPath, fromTracker: true);
    }

    private void Add(UsageActor actor, string? transcriptPath, bool fromTracker)
    {
        if (_sessionId is null || string.IsNullOrWhiteSpace(transcriptPath)) return;
        // Schon bekannt (der Tracker liefert normalisierte Pfade): ohne Pfadprüfung.
        if (!_byPath.TryGetValue(transcriptPath, out var feed))
        {
            PathChecks++;
            if (UrlPolicy.CheckLocalPath(transcriptPath) is not { } path) return;
            if (string.Equals(path, _mainPath, StringComparison.OrdinalIgnoreCase)) return;
            if (!_byPath.TryGetValue(path, out feed))
            {
                Track(actor, path);
                return;
            }
            _byPath[transcriptPath] = feed;   // andere Schreibweise derselben Datei
        }
        if (feed.Actor.Kind == ActorKind.Main || feed.Actor == actor || IsVague(actor)) return;   // das Hauptprotokoll bleibt die Hauptsitzung
        if (!fromTracker && !IsVague(feed.Actor)) return;   // der Katalog ersetzt nur eine ungenaue Angabe
        feed.Actor = actor;
        _actors[actor.Key] = actor;
        Ledger.UpdateActor(actor);
    }

    private void Track(UsageActor actor, string path)
    {
        var feed = new Feed(actor, new JsonlTailer(path));
        _feeds.Add(feed);
        _byPath[path] = feed;
        _actors.TryAdd(actor.Key, actor);
        _atEnd = false;
    }

    /// <summary>Agenten der gesetzten Sitzung aus <c>&lt;sitzung&gt;\subagents</c> (Katalog des Archivs ohne das
    /// Hauptprotokoll, nur lesend); einmal je Sitzung. <see cref="Pump"/> ruft es selbst, sobald alles bekannte gelesen ist.
    /// Abbruch über <paramref name="ct"/> ohne Ausnahme (dann beim nächsten Aufruf neu); ein Lesefehler gilt als „nichts
    /// gefunden“.</summary>
    public void DiscoverEarlierAgents(CancellationToken ct)
    {
        if (_mainPath is not { } main || _discovered || ct.IsCancellationRequested) return;
        try
        {
            var dir = Path.GetDirectoryName(main);
            if (string.IsNullOrEmpty(dir))
            {
                _discovered = true;
                return;
            }
            var mainRel = Path.GetFileName(main);
            var session = ArchiveCatalog.ReadSession(new WithoutMain(new DirectorySource(dir), mainRel), mainRel, ct);
            foreach (var agent in session.Agents)
            {
                if (agent.Role == AgentRole.Main || agent.OlderVersion) continue;
                var kind = agent.Role switch
                {
                    AgentRole.Teammate => ActorKind.Teammate,
                    AgentRole.WorkflowAgent => ActorKind.WorkflowAgent,
                    _ => ActorKind.Subagent,
                };
                var path = Path.Combine(dir, agent.FileRel);
                Add(ActorFor(path, kind, agent.AgentType, agent.Name, agent.WorkflowName), path, fromTracker: false);
            }
            _discovered = true;
        }
        catch (OperationCanceledException)
        {
            // beim nächsten Mal neu (nur die Agentendateien)
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _discovered = true;   // Ordner nicht lesbar: nichts gefunden, nicht bei jedem Takt neu versuchen
        }
    }

    /// <summary>Höchstens <paramref name="maxLines"/> neue Zeilen an den Ledger (Hauptprotokoll zuerst); vorher die
    /// wartenden Hook-Ladungen. Ist danach alles bekannte gelesen und sind die früheren Agenten noch nicht gesucht, sucht er
    /// sie (<see cref="DiscoverEarlierAgents"/>; gefundene liest der nächste Aufruf). Liefert die Zahl der angewandten
    /// Zeilen; abgebrochen → was bis dahin angewandt war (0, wenn das Token schon abgebrochen ist), ohne Ausnahme.</summary>
    public int Pump(CancellationToken ct, int maxLines = DefaultMaxLines)
    {
        if (ct.IsCancellationRequested || maxLines <= 0) return 0;
        ApplyHookLoads();
        var applied = 0;
        var now = DateTimeOffset.Now;
        foreach (var feed in _feeds)
        {
            while (true)
            {
                if (ct.IsCancellationRequested || applied >= maxLines)
                {
                    _atEnd = false;
                    return applied;
                }
                if (feed.Pending.Count == 0 && !Refill(feed, now, ct)) break;
                Ledger.ApplyLine(feed.Actor, feed.Pending.Dequeue());
                applied++;
            }
        }
        _atEnd = !ct.IsCancellationRequested;   // abgebrochen mitten in einer langen Zeile der letzten Datei: nicht am Ende
        if (_atEnd && !_discovered)
        {
            var known = _feeds.Count;
            DiscoverEarlierAgents(ct);
            _atEnd = _feeds.Count == known;   // gefundene Agenten sind noch nicht gelesen
        }
        return applied;
    }

    /// <summary>Nächste Zeilen der Datei in ihre Warteschlange; false = am Ende (oder abgebrochen).</summary>
    private static bool Refill(Feed feed, DateTimeOffset now, CancellationToken ct)
    {
        do
        {
            var lines = feed.Tailer.ReadNewLines(now, ChunkBytes);
            foreach (var line in lines) feed.Pending.Enqueue(line);
            if (lines.Count > 0) return true;
        } while (feed.Tailer.HasMore && !ct.IsCancellationRequested);   // eine Zeile länger als ein Stück
        return false;
    }

    /// <summary>Alle Dateigriffe schließen (der Reiter ist zu); Stelle und gelesene Zeilen bleiben, der nächste
    /// <see cref="Pump"/> öffnet wieder.</summary>
    public void CloseFiles()
    {
        foreach (var feed in _feeds) feed.Tailer.Dispose();
    }

    public void Dispose() => CloseFiles();

    // --- Hook InstructionsLoaded ---

    /// <summary>Hook <c>InstructionsLoaded</c> der eigenen Sitzung merken (threadsicher, ohne Sperre); andere Ereignisse,
    /// Hintergrund-Sitzungen und Meldungen ohne <c>file_path</c> → false.</summary>
    public bool OfferHook(HookEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.EventName != InstructionsLoaded || e.Origin.IsForeign) return false;
        if (e.Payload.Str("file_path") is not { Length: > 0 } path) return false;
        _incoming.Enqueue(new HookLoad(e.SessionId, AgentTracker.NormalizeAgentId(e.AgentId), path,
            e.Payload.Str("memory_type"), e.Payload.Str("load_reason"), e.Payload.Str("trigger_file_path")));
        if (Interlocked.Increment(ref _incomingCount) > MaxHookLoads && _incoming.TryDequeue(out _))
            Interlocked.Decrement(ref _incomingCount);
        return true;
    }

    private void ApplyHookLoads()
    {
        while (_incoming.TryDequeue(out var load))
        {
            Interlocked.Decrement(ref _incomingCount);
            _hookLoads.Add(load);
        }
        if (_hookLoads.Count > MaxHookLoads) _hookLoads.RemoveRange(0, _hookLoads.Count - MaxHookLoads);
        if (_sessionId is null) return;
        for (var i = 0; i < _hookLoads.Count;)
        {
            var load = _hookLoads[i];
            var actor = load.SessionId is { Length: > 0 } session && session != _sessionId ? null
                : load.AgentId is { } agentId ? _actors.GetValueOrDefault(agentId)
                : MainActor;
            if (actor is null)
            {
                i++;   // andere Sitzung oder Agent noch unbekannt: wartet
                continue;
            }
            Ledger.ApplyInstructionsLoaded(actor, load.FilePath, load.MemoryType, load.LoadReason, load.TriggerFilePath);
            _hookLoads.RemoveAt(i);
        }
    }

    /// <summary>Quelle für den Katalog ohne das Hauptprotokoll: Das liest nur der Feeder.</summary>
    internal sealed class WithoutMain(IArchiveSource inner, string mainRel) : IArchiveSource
    {
        public string Name => inner.Name;

        public IEnumerable<string> Files(string prefix) => inner.Files(prefix).Where(rel => !IsMain(rel));

        public bool Exists(string rel) => !IsMain(rel) && inner.Exists(rel);

        public long Length(string rel) => IsMain(rel) ? -1 : inner.Length(rel);

        public Stream Open(string rel) => IsMain(rel) ? throw new FileNotFoundException("Hauptprotokoll ausgeblendet.") : inner.Open(rel);

        private bool IsMain(string rel) =>
            string.Equals(rel.Replace('/', '\\').TrimStart('\\'), mainRel, StringComparison.OrdinalIgnoreCase);
    }
}
