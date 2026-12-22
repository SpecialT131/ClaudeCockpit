// CentralSessions.cs – Sitzungen der Zentrale aus den Statusdateien der Cockpits, claude agents --json und früheren Protokollen
// Stand: 2026-12-22
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Central;

/// <summary>Woher eine Zeile der Zentrale kommt.</summary>
public enum CentralSource
{
    /// <summary>Läuft in einem Cockpit (Statusdatei).</summary>
    Cockpit,

    /// <summary>Interaktiv außerhalb des Cockpits (Windows Terminal, VS Code …), aus <c>claude agents --json</c>.</summary>
    Terminal,

    /// <summary>Laufende Hintergrund-Sitzung (<c>working</c>, <c>blocked</c>), aus <c>claude agents --json</c>.</summary>
    Background,

    /// <summary>Früher: beendet, aus Archiv-Katalog oder <c>catalog.db</c>; fortsetzbar.</summary>
    Past,
}

/// <summary>Eine frühere Sitzung aus dem Archiv-Katalog oder <c>catalog.db</c>.</summary>
public sealed record PastSession(string SessionId, string? Cwd, string? ProjectDir, string? Title, DateTimeOffset? First,
    DateTimeOffset? Last);

/// <summary>Eine Zeile der Liste der Zentrale (Regeln im Kopf von <see cref="CentralSessions"/>). <paramref name="SessionId"/>
/// ist die Kennung oder <c>pid:‹pid›</c> für ein Cockpit ohne Kennung. <paramref name="Attached"/>: ein lebendes Cockpit,
/// das mit <c>attach ‹id›</c> an einer Hintergrund-Sitzung hängt. <paramref name="EndedCockpit"/>: zur Zeile gehört ein beendetes Cockpit mit noch vorhandener
/// Statusdatei – die Seite zeigt „beendet“ statt „früher“. <paramref name="Frame"/>: Lage
/// des Cockpits der Zeile im Rahmen der Zentrale aus seiner Statusdatei, sonst
/// null. <paramref name="Ultracode"/>: Ultracode ist in der Sitzung eines lebenden Cockpits an; alle anderen Quellen kennen es nicht.</summary>
public sealed record CentralSessionRow(string SessionId, CentralSource Source, string? Cwd, string? ProjectDir, string? Title,
    string State, string? WaitingFor, DateTimeOffset? LastActivity, int? Pid, long? Hwnd, StatusContext? Context,
    string? Model, string? Effort, string? BackgroundId, string? EndHint, bool Attached = false, bool EndedCockpit = false,
    string? Frame = null, bool Ultracode = false);

/// <summary>Ergebnis von <see cref="CentralSessions.CheckOpen"/>.</summary>
public enum OpenKind
{
    /// <summary>Nirgends offen: „Fortsetzen“ darf starten.</summary>
    NotOpen,

    /// <summary>Offen in einem Cockpit: nach vorn holen statt starten.</summary>
    InCockpit,

    /// <summary>Offen außerhalb des Cockpits: nicht starten (Hinweis).</summary>
    Elsewhere,

    /// <summary>Läuft als Hintergrund-Sitzung: „Anhängen“ statt „Fortsetzen“ (X3 (2)).</summary>
    BackgroundRunning,

    /// <summary>Verwaiste Hintergrund-Sitzung (<see cref="CentralGoneSessions"/>): weder fortsetzen noch anhängen.</summary>
    Gone,
}

/// <summary>Ob eine Sitzung offen ist; <paramref name="Pid"/>/<paramref name="Hwnd"/> des Cockpits bei
/// <see cref="OpenKind.InCockpit"/>, <paramref name="BackgroundId"/> bei <see cref="OpenKind.BackgroundRunning"/> und
/// <see cref="OpenKind.Gone"/> (null, wenn die Kurzkennung ungültig ist).</summary>
public sealed record OpenCheck(OpenKind Kind, int? Pid, long? Hwnd, string? BackgroundId);

/// <summary>Führt die Quellen der Zentrale zusammen (Regeln im Kopf der Datei).</summary>
public static class CentralSessions
{
    /// <summary>Vorsatz der Zeile eines Cockpits ohne Kennung: <c>pid:‹pid›</c>.</summary>
    public const string PidKeyPrefix = "pid:";

    private const string InteractiveKind = "interactive";
    private const string BackgroundKind = "background";

    private static readonly OpenCheck NotOpen = new(OpenKind.NotOpen, null, null, null);

    /// <summary>Die Zeilen der Liste: eine je Kennung, dazu je Cockpit ohne Kennung eine Zeile <c>pid:‹pid›</c>.</summary>
    public static IReadOnlyList<CentralSessionRow> Merge(IReadOnlyList<CockpitStatus> cockpits,
        IReadOnlyList<ClaudeAgentEntry>? agents, IReadOnlyList<PastSession> past)
    {
        ArgumentNullException.ThrowIfNull(cockpits);
        ArgumentNullException.ThrowIfNull(past);
        var view = new View(cockpits, agents);
        var byId = new Dictionary<string, Slot>(StringComparer.OrdinalIgnoreCase);
        var order = new List<Slot>();

        Slot SlotFor(string id)
        {
            if (!byId.TryGetValue(id, out var slot))
            {
                byId[id] = slot = new Slot(id);
                order.Add(slot);
            }
            return slot;
        }

        foreach (var (cockpit, id) in view.Cockpits)
        {
            if (id is null)
            {
                order.Add(new Slot(PidKeyPrefix + cockpit.Pid) { WithoutId = cockpit });
                continue;
            }
            var slot = SlotFor(id);
            if (IsLive(cockpit)) slot.Live ??= cockpit;
            else slot.Ended ??= cockpit;
        }

        foreach (var entry in agents ?? [])
        {
            if (entry is null || Blank(entry.SessionId)) continue;
            if (IsBackground(entry))
            {
                var slot = SlotFor(entry.SessionId!);
                if (IsRunning(entry)) slot.Running ??= entry;
                else slot.OtherBackground ??= entry;
            }
            else if (IsInteractiveLike(entry) && view.PidOwner(entry) is null)
            {
                // Über die Kennung gehört ein Eintrag einem lebenden Cockpit schon durch den Vorrang:
                // Hat der Platz ein lebendes Cockpit, bleibt Foreign dort ohne Wirkung.
                SlotFor(entry.SessionId!).Foreign ??= entry;
            }
        }

        foreach (var session in past)
        {
            if (session is null || Blank(session.SessionId)) continue;
            var slot = SlotFor(session.SessionId);
            slot.Past = slot.Past is null ? session : Combine(slot.Past, session);
        }

        var rows = new List<CentralSessionRow>(order.Count);
        foreach (var slot in order) rows.Add(Build(slot));
        return rows.AsReadOnly();
    }

    /// <summary>Ob <paramref name="sessionId"/> schon offen ist. Leere Kennung → nicht offen.</summary>
    public static OpenCheck CheckOpen(string sessionId, IReadOnlyList<CockpitStatus> cockpits, IReadOnlyList<ClaudeAgentEntry>? agents)
    {
        ArgumentNullException.ThrowIfNull(cockpits);
        if (Blank(sessionId)) return NotOpen;
        var view = new View(cockpits, agents);
        if (view.LiveWithId(sessionId) is { } live) return InCockpit(live);
        if (agents is null) return NotOpen;

        var elsewhere = false;
        OpenCheck? background = null;
        OpenCheck? gone = null;
        foreach (var entry in agents)
        {
            if (entry is null || !SameId(entry.SessionId, sessionId)) continue;
            if (IsBackground(entry))
            {
                if (IsRunning(entry)) background ??= new OpenCheck(OpenKind.BackgroundRunning, null, null, ValidJobId(entry.Id));
                else if (entry.Gone) gone ??= new OpenCheck(OpenKind.Gone, null, null, ValidJobId(entry.Id));
            }
            else if (IsInteractiveLike(entry))
            {
                if (view.PidOwner(entry) is not { } owner) elsewhere = true;
                else if (IsLive(owner) && Text(owner.SessionId) is null) return InCockpit(owner);   // Start vor SessionStart
                // Trägt das lebende Cockpit eine eigene (andere) Kennung, ist seine Statusdatei maßgeblich
                // und die Liste veraltet (/clear); gehört er einem beendeten Cockpit, ebenso – der Eintrag zählt nicht.
            }
        }
        if (elsewhere) return new OpenCheck(OpenKind.Elsewhere, null, null, null);
        return background ?? gone ?? NotOpen;
    }

    /// <summary>Das erste lebende Cockpit der Art session, das an der Hintergrund-Sitzung <paramref name="backgroundId"/>
    /// hängt; keine gültige Kurzkennung oder keins → null.</summary>
    public static CockpitStatus? AttachedCockpit(string? backgroundId, IReadOnlyList<CockpitStatus> cockpits)
    {
        ArgumentNullException.ThrowIfNull(cockpits);
        if (!HookOrigin.IsValidJobId(backgroundId)) return null;
        foreach (var c in cockpits)
        {
            if (c is not null && string.Equals(c.Kind, CockpitStatusKinds.Session, StringComparison.Ordinal)
                && AttachedId(c) is { } id && string.Equals(id, backgroundId, StringComparison.OrdinalIgnoreCase))
                return c;
        }
        return null;
    }

    /// <summary>Wie offen die Sitzung einer Zeile ist (Feld <c>open</c> in <c>central-state</c>; Regeln im Kopf): ein
    /// lebendes Cockpit der Zeile → <see cref="OpenKind.InCockpit"/>, sonst <see cref="CheckOpen"/> für die Kennung (eine
    /// beendete Zeile <c>pid:‹pid›</c> damit <see cref="OpenKind.NotOpen"/>).</summary>
    public static OpenKind OpenKindOf(CentralSessionRow row, IReadOnlyList<CockpitStatus> cockpits, IReadOnlyList<ClaudeAgentEntry>? agents)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(cockpits);
        if (row.Source == CentralSource.Cockpit && !string.Equals(row.State, CockpitStates.Ended, StringComparison.Ordinal))
            return OpenKind.InCockpit;
        // Eine beendete Zeile pid:‹pid› ergibt hier NotOpen: Keine Statusdatei und kein Eintrag von claude agents trägt
        // diese Form als Kennung.
        return CheckOpen(row.SessionId, cockpits, agents).Kind;
    }

    // ------------------------------------------------------------------ Zeilen

    /// <summary>Alle Quellen einer Kennung (je die erste) bzw. ein Cockpit ohne Kennung.</summary>
    private sealed class Slot(string id)
    {
        public string Id { get; } = id;
        public CockpitStatus? WithoutId;
        public CockpitStatus? Live;
        public CockpitStatus? Ended;
        public ClaudeAgentEntry? Foreign;
        public ClaudeAgentEntry? Running;
        public ClaudeAgentEntry? OtherBackground;
        public PastSession? Past;
    }

    private static CentralSessionRow Build(Slot s)
    {
        if (s.WithoutId is { } alone)
            return CockpitRow(s.Id, alone, alone.Title, alone.Cwd, alone.ProjectDir, CockpitTime(alone));

        var past = s.Past;
        var pastTime = past?.Last ?? past?.First;
        var ended = s.Ended;
        var endedTime = ended is null ? (DateTimeOffset?)null : CockpitTime(ended);
        var cockpitTitle = Text((s.Live ?? ended)?.Title);

        if (s.Live is { } live)
        {
            // Ein angehängtes Cockpit ist die Hintergrund-Sitzung: ihr Titel nach deren Regel (Kopf „Angehängt“).
            var title = cockpitTitle ?? (AttachedId(live) is null
                ? Text(past?.Title)
                : Text(s.Running?.Name) ?? Text(past?.Title) ?? Text(s.OtherBackground?.Name));
            // nur die Zeit des Cockpits – eine frühere Quelle derselben Kennung (gemerkt mit
            // Last = updated, catalog.db, Archiv) machte sonst aus „Wartet seit 14:40“ „seit 14:52“.
            return CockpitRow(s.Id, live, title, Or(live.Cwd, past?.Cwd), Or(live.ProjectDir, past?.ProjectDir),
                CockpitTime(live));
        }

        var cwdBehind = Or(ended?.Cwd, past?.Cwd);
        var projectBehind = Or(ended?.ProjectDir, past?.ProjectDir);
        if (s.Foreign is { } foreign)
            return new CentralSessionRow(s.Id, CentralSource.Terminal, Or(foreign.Cwd, cwdBehind), projectBehind,
                cockpitTitle ?? Text(past?.Title), TerminalState(foreign.Status), WaitingFor(foreign.WaitingFor),
                Latest(foreign.StartedAt, endedTime, pastTime), null, null, null, null, null, null, null,
                Frame: Text(ended?.Frame));   // Fenster des beendeten Cockpits steht noch im Rahmen

        if (s.Running is { } running)
            return new CentralSessionRow(s.Id, CentralSource.Background, Or(running.Cwd, cwdBehind), projectBehind,
                cockpitTitle ?? Text(running.Name) ?? Text(past?.Title),
                running.State == "blocked" ? CockpitStates.Waiting : CockpitStates.Working, WaitingFor(running.WaitingFor),
                Latest(running.StartedAt, endedTime, pastTime), null, null, null, null, null, ValidJobId(running.Id), null,
                Frame: Text(ended?.Frame));

        var other = s.OtherBackground;
        return new CentralSessionRow(s.Id, CentralSource.Past, Or(cwdBehind, other?.Cwd), projectBehind,
            cockpitTitle ?? Text(past?.Title) ?? Text(other?.Name), CockpitStates.Ended, null,
            Latest(pastTime, endedTime, other?.StartedAt), null, null, null, ended?.Model, ended?.Effort,
            other is { Gone: true } ? ValidJobId(other.Id) : null, ended?.EndHint, EndedCockpit: ended is not null,
            Frame: Text(ended?.Frame));
    }

    private static CentralSessionRow CockpitRow(string id, CockpitStatus c, string? title, string? cwd, string? projectDir,
        DateTimeOffset? last)
    {
        var attachedTo = AttachedId(c);   // nur ein lebendes angehängtes Cockpit
        return new(id, CentralSource.Cockpit, cwd, projectDir, Text(title), c.State, c.WaitingFor, last, c.Pid, Window(c.Hwnd),
            c.Context, c.Model, c.Effort, attachedTo, c.EndHint, Attached: attachedTo is not null,
            EndedCockpit: !IsLive(c), Frame: Text(c.Frame), Ultracode: IsLive(c) && c.Ultracode == true);
    }

    private static OpenCheck InCockpit(CockpitStatus c) => new(OpenKind.InCockpit, c.Pid, Window(c.Hwnd), null);

    /// <summary>Frühere Sitzungen derselben Kennung: je Feld der erste Wert, First das Früheste, Last das Späteste.</summary>
    private static PastSession Combine(PastSession a, PastSession b) => a with
    {
        Cwd = Or(a.Cwd, b.Cwd),
        ProjectDir = Or(a.ProjectDir, b.ProjectDir),
        Title = Or(a.Title, b.Title),
        First = a.First is null ? b.First : b.First is null ? a.First : (a.First <= b.First ? a.First : b.First),
        Last = Latest(a.Last, b.Last),
    };

    /// <summary>Zustand einer interaktiven Sitzung aus <c>status</c> (Doku agent-view: busy, waiting, idle).</summary>
    private static string TerminalState(string? status) => status switch
    {
        null or "" or "idle" => CockpitStates.Idle,
        "busy" => CockpitStates.Working,
        "waiting" => CockpitStates.Waiting,
        _ => status,   // unbekannt: Rohtext (Merkregel „Werte der CLI ändern sich“)
    };

    /// <summary>waitingFor aus claude agents in den Werten der Cockpits: zwei Werte übersetzt, jeder andere roh.</summary>
    private static string? WaitingFor(string? raw) => raw switch
    {
        "permission prompt" => "permission",
        "input needed" => "question",
        _ => raw,
    };

    // ------------------------------------------------------------------ Cockpits und ihr eigenes Claude

    /// <summary>Die Cockpits der Art session mit ihrer Kennung (Regeln im Kopf) und die Zuordnung der Einträge.</summary>
    private sealed class View
    {
        public View(IReadOnlyList<CockpitStatus> cockpits, IReadOnlyList<ClaudeAgentEntry>? agents)
        {
            var list = new List<(CockpitStatus Status, string? Id)>();
            foreach (var c in cockpits)
            {
                if (c is null || !string.Equals(c.Kind, CockpitStatusKinds.Session, StringComparison.Ordinal)) continue;
                list.Add((c, Text(c.SessionId) ?? IdFromOwnClaude(c, agents) ?? IdFromAttached(c, agents)));
            }
            Cockpits = list;
        }

        public IReadOnlyList<(CockpitStatus Status, string? Id)> Cockpits { get; }

        /// <summary>Das erste lebende Cockpit mit dieser Kennung.</summary>
        public CockpitStatus? LiveWithId(string? id)
        {
            if (Blank(id)) return null;
            foreach (var (c, cid) in Cockpits)
                if (IsLive(c) && SameId(cid, id)) return c;
            return null;
        }

        /// <summary>Das Cockpit, dessen ClaudePid die pid des Eintrags ist: ein lebendes; ein beendetes nur, wenn der Eintrag
        /// auch seine Kennung trägt.</summary>
        public CockpitStatus? PidOwner(ClaudeAgentEntry entry)
        {
            if (entry.Pid is not { } pid) return null;
            CockpitStatus? ended = null;
            foreach (var (c, id) in Cockpits)
            {
                if (c.ClaudePid != pid) continue;
                if (IsLive(c)) return c;
                if (ended is null && SameId(id, entry.SessionId)) ended = c;
            }
            return ended;
        }

        /// <summary>Kennung eines lebenden Cockpits ohne eigene aus dem interaktiven Eintrag seines claude.exe.</summary>
        private static string? IdFromOwnClaude(CockpitStatus c, IReadOnlyList<ClaudeAgentEntry>? agents)
        {
            if (agents is null || c.ClaudePid is not { } pid || !IsLive(c)) return null;
            foreach (var e in agents)
                if (e is not null && e.Pid == pid && IsInteractiveLike(e) && Text(e.SessionId) is { } id) return id;
            return null;
        }

        /// <summary>Kennung eines lebenden angehängten Cockpits ohne eigene: die sessionId des Hintergrund-Eintrags mit seiner
        /// Kurzkennung.</summary>
        private static string? IdFromAttached(CockpitStatus c, IReadOnlyList<ClaudeAgentEntry>? agents)
        {
            if (agents is null || AttachedId(c) is not { } jobId) return null;
            foreach (var e in agents)
                if (e is not null && IsBackground(e) && string.Equals(e.Id, jobId, StringComparison.OrdinalIgnoreCase)
                    && Text(e.SessionId) is { } id)
                    return id;
            return null;
        }
    }

    // ------------------------------------------------------------------ Hilfen

    /// <summary>Ob ein Eintrag von <c>claude agents</c> für sich genommen offen ist: interaktiv bzw. wie interaktiv, oder eine laufende Hintergrund-Sitzung.</summary>
    internal static bool IsOpenEntry(ClaudeAgentEntry e) => IsBackground(e) ? IsRunning(e) : IsInteractiveLike(e);

    private static bool IsLive(CockpitStatus c) => !string.Equals(c.State, CockpitStates.Ended, StringComparison.Ordinal);

    private static bool IsBackground(ClaudeAgentEntry e) => string.Equals(e.Kind, BackgroundKind, StringComparison.Ordinal);

    /// <summary>Interaktiv, oder eine andere bzw. fehlende Art mit Prozess (vorsichtig gegen doppelt offen).</summary>
    private static bool IsInteractiveLike(ClaudeAgentEntry e) =>
        string.Equals(e.Kind, InteractiveKind, StringComparison.Ordinal) || (!IsBackground(e) && e.Pid is not null);

    /// <summary>Hintergrund-Sitzung, die läuft (state working oder blocked, Doku agent-view; nie eine verwaiste).</summary>
    private static bool IsRunning(ClaudeAgentEntry e) => !e.Gone && e.State is "working" or "blocked";

    private static string? ValidJobId(string? id) => HookOrigin.IsValidJobId(id) ? id : null;

    /// <summary>Kurzkennung, an der ein lebendes Cockpit hängt (AttachedTo nach HookOrigin.IsValidJobId); sonst null.</summary>
    private static string? AttachedId(CockpitStatus c) => IsLive(c) ? ValidJobId(c.AttachedTo) : null;

    private static long? Window(long hwnd) => hwnd == 0 ? null : hwnd;

    /// <summary>Zeit der letzten Aktivität eines Cockpits: Since, sonst seine Startzeit.</summary>
    private static DateTimeOffset? CockpitTime(CockpitStatus c)
    {
        if (c.Since is { } since) return since;
        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(c.Started);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static DateTimeOffset? Latest(DateTimeOffset? a, DateTimeOffset? b, DateTimeOffset? c = null)
    {
        var best = a;
        if (b is { } vb && (best is null || vb > best)) best = vb;
        if (c is { } vc && (best is null || vc > best)) best = vc;
        return best;
    }

    private static bool SameId(string? a, string? b) =>
        !Blank(a) && !Blank(b) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool Blank(string? s) => string.IsNullOrWhiteSpace(s);

    private static string? Text(string? s) => Blank(s) ? null : s;

    private static string? Or(string? a, string? b) => Text(a) ?? Text(b);
}
