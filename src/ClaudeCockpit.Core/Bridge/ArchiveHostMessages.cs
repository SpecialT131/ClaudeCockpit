// ArchiveHostMessages.cs – Host → Archivseite: Antworten auf die Anfragen des Archivfensters
// Stand: 2026-12-07
using System.Text.Json;
using ClaudeCockpit.Core.Archive;

namespace ClaudeCockpit.Core.Bridge;

public static partial class HostMessages
{
    /// <summary><c>archive-results</c> (Antwort auf <c>archive-search</c>).</summary>
    public static string ArchiveResults(ArchiveSearchRequest r, IReadOnlyList<AgentHit> hits, int standardOnlyAgents, string? next,
        string? error)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(hits);
        return Serialize(new
        {
            type = "archive-results",
            query = r.Query,
            project = r.Project,
            from = r.From,
            to = r.To,
            cursor = r.Cursor,
            standard = r.Standard,
            hits = hits.Select(h => new
            {
                key = h.AgentKey,
                events = h.Events,
                kinds = HitKinds(h.Kinds),
                newest = h.Newest,
                name = h.Name,
                description = h.Description,
                project = h.Project,
                olderVersion = h.OlderVersion,
                workflowName = h.WorkflowName,   // Trefferzeile „Workflow ‹Name›“
            }).ToList(),
            standardOnlyAgents,
            next,
            error,
        });
    }

    /// <summary><c>archive-sessions-list</c> (Antwort auf <c>archive-sessions</c>); <paramref name="projects"/> nur auf der
    /// ersten Seite, sonst null.</summary>
    public static string ArchiveSessionsList(ArchiveSessionsRequest r, IReadOnlyList<SessionRow> rows, string? next,
        IReadOnlyList<ArchiveProjectEntry>? projects, string? error)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(rows);
        return Serialize(new
        {
            type = "archive-sessions-list",
            project = r.Project,
            from = r.From,
            to = r.To,
            cursor = r.Cursor,
            rows = rows.Select(s => new
            {
                sessionId = s.SessionId,
                key = s.SessionId + "/" + ArchiveCatalog.MainId,
                project = s.Project,
                started = s.Started,
                last = s.Last,
                title = s.Title,
                agents = s.Agents,
            }).ToList(),
            next,
            projects = projects?.Select(p => new { name = p.Dir, path = p.Project, last = p.Last }).ToList(),
            error,
        });
    }

    /// <summary><c>archive-agent-view</c> (Antwort auf <c>archive-agent</c>); ohne Ansicht <c>agent</c> null und
    /// <paramref name="error"/> gesetzt.</summary>
    public static string ArchiveAgentView(string key, string? query, AgentView? view, IReadOnlyList<ArchiveOccurrence> occurrences,
        string? error)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(occurrences);
        return Serialize(new
        {
            type = "archive-agent-view",
            key,
            query,
            agent = view is null ? null : HeadDto(view),
            path = view?.Path.Select(AgentDto).ToList(),
            children = view?.Children.Select(AgentDto).ToList(),
            items = view?.Items.Select(i => new
            {
                id = i.Id,
                kind = Camel(i.Kind.ToString()),
                time = i.Time,
                title = i.Title,
                ownTitle = i.OwnTitle,
                text = i.Text,
                detail = i.Detail,
                output = i.Output,
                isError = i.IsError,
                path = i.Path,
                line = i.Line,
                diff = i.Diff?.Select(d => new { op = d.Op, text = d.Text }).ToList(),
                counterpart = i.Counterpart,
                counterpartKey = i.CounterpartKey,
                added = i.Added,
                removed = i.Removed,
                run = RunDto(view.Runs?.GetValueOrDefault(i.Id)),   // nur beim Eintrag „▶ Workflow“, sonst null
            }).ToList(),
            files = view?.Files.Select(f => new
            {
                path = f.Path,
                added = f.Added,
                removed = f.Removed,
                changeItems = f.ChangeItems,
                onlyRead = f.OnlyRead,
            }).ToList(),
            occurrences = occurrences.Select(o => new
            {
                item = o.Item,
                part = o.Part,
                start = o.Start,
                length = o.Length,
                field = o.Field,
                at = o.At,
            }).ToList(),
            error,
        });
    }

    /// <summary><c>archive-counts-result</c> (Antwort auf <c>archive-counts</c>).</summary>
    public static string ArchiveCounts(string query, IReadOnlyList<ArchiveCount> items, string? error)
    {
        ArgumentNullException.ThrowIfNull(items);
        return Serialize(new
        {
            type = "archive-counts-result",
            query,
            items = items.Select(i => new { key = i.Key, count = i.Count, snippet = i.Snippet }).ToList(),
            error,
        });
    }

    /// <summary><c>archive-raw-result</c>.</summary>
    public static string ArchiveRaw(string key, int item, IReadOnlyList<string> lines, string? error) =>
        Serialize(new { type = "archive-raw-result", key, item, lines, error });

    /// <summary><c>archive-pack-preview-result</c> (Antwort auf <c>archive-pack-preview</c>): Zahl der Sitzungen, Bytes,
    /// geschätzte Größe des Zips, Begründung einer Verweigerung (oder null).</summary>
    public static string ArchivePackPreview(PackPreview p) => ArchivePackPreview(p, p?.Refusal?.Text);

    /// <summary>Wie <see cref="ArchivePackPreview(PackPreview)"/>, mit einem Text statt des Codes (Ersatztext einer
    /// gescheiterten Anfrage, die keine eigene Verweigerung ist).</summary>
    public static string ArchivePackPreview(PackPreview p, string? refusal)
    {
        ArgumentNullException.ThrowIfNull(p);
        return Serialize(new
        {
            type = "archive-pack-preview-result",
            from = p.From,
            to = p.To,
            sessions = p.Sessions.Count,
            bytes = p.Bytes,
            estimatedZipBytes = p.EstimatedZipBytes,
            refusal,
        });
    }

    /// <summary><c>archive-packed</c>: Zip-Dateien der Orte, geöffnetes gepacktes Archiv (<c>current</c>, sonst null),
    /// Ergebnis eines Packens (<c>result</c>, sonst null). <paramref name="archives"/> null = Liste nicht geholt; <paramref name="error"/> = die Liste ließ sich nicht holen.</summary>
    public static string ArchivePacked(IReadOnlyList<ArchivePackedFile>? archives, PackedArchive? current, ArchivePackOutcome? result,
        string? error = null)
    {
        return Serialize(new
        {
            type = "archive-packed",
            archives = archives?.Select(a => new
            {
                path = a.Path,
                name = a.Name,
                folder = a.Folder,
                from = a.From,
                to = a.To,
                bytes = a.Bytes,
            }).ToList(),
            current = current is null ? null : new { name = current.Name, from = current.From, to = current.To, path = current.ZipPath },
            result = result is null ? null : new
            {
                zips = result.Zips,
                sessions = result.Sessions,
                zipBytes = result.ZipBytes,
                cancelled = result.Cancelled,
                leftovers = result.Leftovers,
                error = result.Error,
            },
            error,
        });
    }

    /// <summary><c>archive-locations-list</c> (Antwort auf <c>archive-locations</c> und nach jeder Änderung der Orte). Seit
    /// Archiv-Standardort: <c>folder</c> = Zeile des Standardorts (immer, außer bei einem Fehler), <c>auto</c> =
    /// ohne <c>archive.folder</c>, <c>room</c> = <c>{ drive, freeBytes, neededBytes }</c> oder null; je
    /// Zeile dazu <c>sessions</c> und <c>state</c>; das Feld <c>suggested</c> entfällt.</summary>
    public static string ArchiveLocationsList(bool enabled, ArchiveLocationRow? folder, bool auto, ArchiveRoom? room,
        IReadOnlyList<ArchiveLocationRow> projects, IReadOnlyList<ArchiveLocationRow> former, string? error = null)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(former);
        return Serialize(new
        {
            type = "archive-locations-list",
            enabled,
            folder = folder is null ? null : LocationDto(folder),
            auto,
            room = room is null ? null : new { drive = room.Drive, freeBytes = room.FreeBytes, neededBytes = room.NeededBytes },
            projects = projects.Select(LocationDto).ToList(),
            former = former.Select(LocationDto).ToList(),
            error,
        });
    }

    /// <summary><c>archive-folder-ask</c>: die Frage nach der Ordnerwahl, ob das Archiv am
    /// bisherigen Ort mitgenommen wird. <c>id</c> = Kennung der offenen Frage (<see cref="ArchiveFolderPending"/>; die Seite
    /// antwortet mit <c>archive-folder-answer</c>), <c>canMove</c> = ob „Ja“ geht (<see cref="ArchiveMoveRules.CanMove"/>).</summary>
    public static string ArchiveFolderAsk(ArchiveFolderQuestion q)
    {
        ArgumentNullException.ThrowIfNull(q);
        return Serialize(new
        {
            type = "archive-folder-ask",
            id = q.Id,
            target = q.Target,
            project = q.Project,
            from = q.From,
            to = q.To,
            bytes = q.Bytes,
            freeBytes = q.FreeBytes,
            drive = q.Drive,
            canMove = q.CanMove,
        });
    }

    /// <summary><c>archive-alert</c>: Grund des Warnsymbols am Knopf „Archiv“ der Hauptseite –
    /// <c>room</c>, <c>space</c> (<see cref="ArchiveSchedule.Alert"/>) oder null (kein Symbol); jeder andere Wert ist ein
    /// Programmierfehler (<see cref="ArgumentOutOfRangeException"/>).</summary>
    public static string ArchiveAlert(string? reason) => reason switch
    {
        null or ArchiveSchedule.RoomBannerKey or ArchiveSchedule.SpaceBannerKey => Serialize(new { type = "archive-alert", reason }),
        _ => throw new ArgumentOutOfRangeException(nameof(reason), "Erlaubt sind nur „room“, „space“ und null."),
    };

    /// <summary>Workflow-Lauf eines Eintrags: <c>{name, runId, phases: [{title, agents: [{key,
    /// name}]}]}</c>, ohne Lauf null.</summary>
    private static object? RunDto(ArchiveWorkflowRun? run) => run is null ? null : new
    {
        name = run.Name,
        runId = run.RunId,
        phases = run.Phases.Select(p => new
        {
            title = p.Title,
            agents = p.Agents.Select(a => new { key = a.Key, name = a.Name }).ToList(),
        }).ToList(),
    };

    private static object LocationDto(ArchiveLocationRow l) => new
    {
        project = l.Project,
        folder = l.Folder,
        hasArchive = l.HasArchive,
        bytes = l.Bytes,
        sessions = l.Sessions,
        freeBytes = l.FreeBytes,
        drive = l.Drive,
        state = l.State,
    };

    /// <summary>Kopf des geöffneten Agenten: wie AgentDto, dazu am Ende project und branch.</summary>
    private static object HeadDto(AgentView v) => new
    {
        key = v.Agent.Key,
        sessionId = v.Agent.SessionId,
        role = Camel(v.Agent.Role.ToString()),
        name = v.Agent.Name,
        agentType = v.Agent.AgentType,
        description = v.Agent.Description,
        callerKey = v.Agent.CallerKey,
        callerHint = v.Agent.CallerHint,
        teamName = v.Agent.TeamName,
        runId = v.Agent.RunId,
        workflowName = v.Agent.WorkflowName,
        phase = v.Agent.Phase,
        model = v.Agent.Model,
        started = v.Agent.Started,
        ended = v.Agent.Ended,
        state = Camel(v.Agent.State.ToString()),
        olderVersion = v.Agent.OlderVersion,
        project = v.Project,
        branch = v.Branch,
    };

    private static object AgentDto(CatalogAgent a) => new
    {
        key = a.Key,
        sessionId = a.SessionId,
        role = Camel(a.Role.ToString()),
        name = a.Name,
        agentType = a.AgentType,
        description = a.Description,
        callerKey = a.CallerKey,
        callerHint = a.CallerHint,
        teamName = a.TeamName,
        runId = a.RunId,
        workflowName = a.WorkflowName,
        phase = a.Phase,
        model = a.Model,
        started = a.Started,
        ended = a.Ended,
        state = Camel(a.State.ToString()),
        olderVersion = a.OlderVersion,
    };

    private static List<string> HitKinds(ArchiveHitKinds kinds) =>
        Enum.GetValues<ArchiveHitKinds>().Where(k => k != ArchiveHitKinds.None && kinds.HasFlag(k)).Select(k => Camel(k.ToString())).ToList();

    private static string Camel(string name) => JsonNamingPolicy.CamelCase.ConvertName(name);
}
