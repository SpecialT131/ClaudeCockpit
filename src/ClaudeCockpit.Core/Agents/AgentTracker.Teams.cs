// AgentTracker.Teams.cs – Teams im AgentTracker
// Stand: 2026-10-28
using System.Text.Json;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Teams;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Agents;

public sealed partial class AgentTracker
{
    /// <summary>Team- und Aufgabendateien liest <see cref="Poll"/> höchstens so oft, außer nach einem passenden Hook.</summary>
    private static readonly TimeSpan TeamReadInterval = TimeSpan.FromSeconds(1);
    /// <summary>So viele Generationen hält der Tracker höchstens; darüber fällt die älteste beendete weg (ihre Agenten
    /// behalten den Schlüssel, die Seite zeichnet den Rahmen dann ohne <see cref="TeamDto"/>).</summary>
    private const int MaxTeamGenerations = 20;
    /// <summary>Name eines Mitglieds bzw. eines Teams im DTO höchstens so lang.</summary>
    private const int MaxTeamNameChars = 100;
    /// <summary>Ordnername unter der Wurzel, der das Hauptprotokoll enthält (<c>‹wurzel›\projects\‹projekt›\‹sitzung›.jsonl</c>).</summary>
    private const string ProjectsFolder = "projects";
    /// <summary>So lange gilt nach einem Wechsel der Hauptsitzung über <c>/clear</c> höchstens die bisherige Aufgabenliste
    /// als Rückfall vor <c>session-‹8›</c> der neuen Sitzung, bis deren Zeiger <c>.session-list</c> eine Liste nennt. Uhr des Trackers.</summary>
    private static readonly TimeSpan ClearListHold = TimeSpan.FromSeconds(2);

    private static readonly string EmptyTeamsJson = JsonSerializer.Serialize(new TeamSnapshotDto([], null, 0), Json.Web);

    private readonly ITeamFiles _teamFiles;
    /// <summary>Prozessnummer des eigenen <c>claude.exe</c> (<see cref="SetLeadProcess"/>); null, solange unbekannt.</summary>
    private int? _leadPid;
    /// <summary>Ein passender Hook kam: die nächste <see cref="PollTeams"/> liest sofort.</summary>
    private bool _teamsDue;
    private DateTimeOffset? _lastTeamRead;
    /// <summary>Generationen in der Reihenfolge ihres Entstehens (höchstens <see cref="MaxTeamGenerations"/>).</summary>
    private readonly List<TeamGeneration> _teams = [];
    /// <summary>Ordner → Zahl seiner bisherigen Generationen (nie kleiner, auch wenn alte wegfallen: Schlüssel bleiben
    /// eindeutig).</summary>
    private readonly Dictionary<string, int> _teamGenerationCount = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Ordner, deren fremde Config schon eine Protokollzeile bekam.</summary>
    private readonly HashSet<string> _foreignTeamFolders = new(StringComparer.OrdinalIgnoreCase);
    private string _teamJson = EmptyTeamsJson;
    private long _teamVersion;

    /// <summary>Hält die gelesene Aufgabenliste über das Löschen hinaus.</summary>
    private readonly TaskListHolder _taskHolder = new();
    /// <summary>Letzter Stand des Holders (<see cref="TaskListHolder.Update"/>); null = kein Block.</summary>
    private TaskListDto? _taskList;
    /// <summary>Name der zuletzt gelesenen Liste (Ordner unter <c>tasks\</c>); ein anderer Name beginnt von vorn.</summary>
    private string? _taskListName;
    /// <summary>Aufgabendateien der Liste: Name → Länge und Schreibzeit beim letzten erfolgreichen Lesen und dessen
    /// Inhalt.</summary>
    private readonly Dictionary<string, TaskFileState> _taskFiles = new(StringComparer.OrdinalIgnoreCase);
    /// <summary><c>TaskCreated</c>/<c>TaskCompleted</c> kam: die nächste Lesung öffnet alle Aufgabendateien.</summary>
    private bool _tasksFullRead;
    /// <summary>Der Holder vergaß seinen Stand (Ende des Teams, neue Liste): die nächste Lesung baut ihn neu, auch ohne
    /// geänderte Datei.</summary>
    private bool _tasksDirty;
    /// <summary>Besitzer → Farbe beim letzten <see cref="TaskListHolder.Update"/> (eine neue Farbe baut die Liste neu).</summary>
    private Dictionary<string, string?> _taskOwnerColors = new(StringComparer.Ordinal);
    /// <summary>Sitzung, zu der <see cref="_sessionListName"/> gehört.</summary>
    private string? _sessionListFor;
    /// <summary>Zuletzt gelesener Zeiger <c>.session-list</c> der Hauptsitzung (bleibt, solange die Datei nicht lesbar
    /// ist).</summary>
    private string? _sessionListName;
    /// <summary>Bisherige Liste nach einem Wechsel der Hauptsitzung über <c>/clear</c> (<see cref="HoldTaskList"/>): Rückfall
    /// in <see cref="TaskListName"/>, bis der Zeiger der neuen Sitzung eine Liste nennt oder <see cref="ClearListHold"/> um ist;
    /// null = kein Rückfall.</summary>
    private string? _clearHeldList;
    /// <summary>Zeitpunkt des Wechsels, ab dem <see cref="ClearListHold"/> zählt.</summary>
    private DateTimeOffset _clearHeldSince;

    /// <summary>Version der Teams (<see cref="TeamSnapshotDto.Version"/>): steigt genau dann, wenn sich Teams, Mitglieder
    /// oder Aufgaben ändern (JSON-Text von <see cref="BuildTeams"/>); streng steigend, beginnt bei 0 (keine Teams).</summary>
    public long TeamVersion { get { lock (_gate) return _teamVersion; } }

    /// <summary>Teams und Aufgaben der Sitzung, <c>Version</c> = <see cref="TeamVersion"/>.</summary>
    public TeamSnapshotDto GetTeams()
    {
        lock (_gate) return BuildTeams() with { Version = _teamVersion };
    }

    /// <summary>Die App meldet den Start von <c>claude.exe</c> mit seiner Prozessnummer: Eine Team-Config gehört
    /// zum Cockpit nur, wenn ihre <c>leadProcess.pid</c> diese ist. Ein neuer Wert lässt die nächste Lesung sofort
    /// laufen; Werte ≤ 0 zählen nicht. Thread-sicher.</summary>
    public void SetLeadProcess(int pid)
    {
        lock (_gate)
        {
            if (pid <= 0 || _leadPid == pid) return;
            _leadPid = pid;
            _teamsDue = true;
        }
    }

    /// <summary>Hooks, nach denen sich Team- oder Aufgabendateien geändert haben können:
    /// <see cref="Apply"/> setzt dann <see cref="_teamsDue"/> (nur für eigene Ereignisse, <see cref="NoteTeamTrigger"/>);
    /// gelesen wird erst im <see cref="Poll"/>.</summary>
    private static bool IsTeamTrigger(HookEvent e) =>
        e.EventName is "TaskCreated" or "TaskCompleted" or "TeammateIdle" or "SubagentStart" or "SubagentStop"
            or "SessionStart" or "SessionEnd"
        || (e.EventName == "PostToolUse" && (IsAgentTool(e.ToolName) || e.ToolName == "SendMessage"));

    /// <summary>Aus <see cref="Apply"/> für eigene Ereignisse: Ein passender Hook macht die nächste Lesung fällig;
    /// <c>TaskCreated</c>/<c>TaskCompleted</c> zusätzlich die ganze Aufgabenliste ohne Vergleich von Länge und Zeit. Liest
    /// nichts.</summary>
    private void NoteTeamTrigger(HookEvent e)
    {
        if (!IsTeamTrigger(e)) return;
        _teamsDue = true;
        if (e.EventName is "TaskCreated" or "TaskCompleted") _tasksFullRead = true;
    }

    // ------------------------------------------------------------------ Lesen (Poll)

    /// <summary>
    /// Aus <see cref="Poll"/> nach <c>StopMissingBackgroundAgents</c>: liest die Team-Config der Kandidaten, wenn ein
    /// passender Hook kam oder <see cref="TeamReadInterval"/> um ist – nicht ohne Wurzel, ohne Hauptsitzung oder nach
    /// ihrem Ende –, und ordnet danach in jedem Takt die Mitglieder laufender Teams ihren Agenten zu. true, wenn sich ein
    /// Agent änderte.
    /// </summary>
    private bool PollTeams(DateTimeOffset now)
    {
        var changed = false;
        if (_mainSessionId is not null && !_sessionClosed &&
            (_teamsDue || _lastTeamRead is not { } last || now - last >= TeamReadInterval) &&
            TeamRoot() is { } root)
        {
            _teamsDue = false;
            _lastTeamRead = now;
            changed |= ReadTeams(root, now);
        }
        foreach (var g in _teams.Where(g => !g.Ended)) changed |= AssignMembers(g);
        return changed;
    }

    /// <summary>Wurzel von Claudes Ordnern (<c>.claude</c>) aus dem geprüften Hauptprotokoll:
    /// <c>‹wurzel›\projects\‹projekt›\‹sitzung›.jsonl</c>, nur wenn der Großelternordner „projects“ heißt (ohne Groß-/
    /// Kleinschreibung); nach der Pfadregel, sonst null.</summary>
    private string? TeamRoot()
    {
        if (_mainMonitor?.Path is not { } main) return null;
        var projects = Path.GetDirectoryName(Path.GetDirectoryName(main));
        if (projects is null || !string.Equals(Path.GetFileName(projects), ProjectsFolder, StringComparison.OrdinalIgnoreCase))
            return null;
        return CheckedPath(Path.GetDirectoryName(projects), "Teams");
    }

    /// <summary>Eine Lesung: den Zeiger <c>.session-list</c> der Hauptsitzung, dann die Config jedes Kandidaten
    /// (<see cref="TeamCandidates"/>, eigene übernehmen), zuletzt die Aufgaben der Liste (<see cref="ReadTasks"/>; der Name
    /// wird nach den Configs neu bestimmt, damit ein eben beendetes Team ihn nicht mehr stellt). true, wenn sich ein Agent
    /// änderte (Aufgaben ändern keinen Agenten).</summary>
    private bool ReadTeams(string root, DateTimeOffset now)
    {
        if (_clearHeldList is not null && now - _clearHeldSince >= ClearListHold) _clearHeldList = null;   // höchstens 2 s
        var pointer = ReadSessionList(root);
        var changed = false;
        foreach (var folder in TeamCandidates(TaskListName(pointer)))
        {
            if (CheckedPath(Path.Combine(root, "teams", folder, "config.json"), $"Team {folder}") is not { } path) continue;
            if (_teamFiles.ReadSmall(path) is not { } text || TeamReader.ParseConfig(text) is not { } config) continue;   // letzter Stand bleibt
            if (!IsOwnConfig(config))
            {
                if (_foreignTeamFolders.Add(folder)) _log($"Team einer anderen Sitzung ignoriert: {folder}");
                continue;
            }
            changed |= ApplyConfig(folder, config, now);
        }
        ReadTasks(root, TaskListName(pointer));
        return changed;
    }

    /// <summary>Ordner, deren Config gelesen wird – nie ein anderer: der Ordner der Aufgabenliste
    /// (<paramref name="listName"/>), der der aktuellen Hauptsitzung und die Ordner laufender Teams. Ohne Doppelte, ohne Groß-/Kleinschreibung.</summary>
    private List<string> TeamCandidates(string? listName)
    {
        var folders = new List<string>();
        void Add(string? folder)
        {
            if (folder is not null && !folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) folders.Add(folder);
        }
        Add(listName);
        Add(SessionTag(_mainSessionId));
        foreach (var g in _teams.Where(g => !g.Ended)) Add(g.Folder);
        return folders;
    }

    /// <summary>Name der Aufgabenliste der Sitzung mit Rückfall: der Zeiger <c>.session-list</c> der Hauptsitzung
    /// (<paramref name="pointer"/>, nach <c>/clear</c>), sonst der Ordner des jüngsten laufenden Teams – Claude schreibt den
    /// Zeiger erst 0,2–0,4 s nach dem <c>SessionStart</c>, ohne diesen Rückfall wechselte die Liste kurz und das
    /// gehaltene „✓ alle ‹n› erledigt“ ginge verloren –, sonst nach einem Wechsel über <c>/clear</c> die bisherige Liste,
    /// bis der Zeiger der neuen Sitzung eine Liste nennt, höchstens <see cref="ClearListHold"/>, sonst der Ordner der Hauptsitzung (<see cref="SessionTag"/>). Laufende Teams sind immer
    /// eigene, die bisherige Liste war die eigene.</summary>
    private string? TaskListName(string? pointer) =>
        pointer ?? _teams.LastOrDefault(g => !g.Ended)?.Folder ?? _clearHeldList ?? SessionTag(_mainSessionId);

    /// <summary>Aus <see cref="SetMainSession"/> bei jedem Wechsel der Hauptsitzung: über <c>/clear</c>
    /// (<paramref name="viaClear"/>) bleibt die bisherige Liste Rückfall in <see cref="TaskListName"/>, bis der Zeiger der
    /// neuen Sitzung eine Liste nennt, höchstens <see cref="ClearListHold"/> ab <paramref name="now"/>; schreibt Claude keinen
    /// Zeiger, wechselt die Liste danach (echter Wechsel). Jeder andere Wechsel beendet den Rückfall.</summary>
    private void HoldTaskList(bool viaClear, DateTimeOffset now)
    {
        _clearHeldList = viaClear ? _taskListName : null;
        _clearHeldSince = now;
    }

    /// <summary>„session-‹die ersten 8 Zeichen›“ einer Sitzung; nur mit
    /// sicherer Kennung (<see cref="IsSafeId"/>), sonst null.</summary>
    private static string? SessionTag(string? sessionId) =>
        sessionId is { } id && IsSafeId(id) ? "session-" + id[..Math.Min(8, id.Length)] : null;

    /// <summary>Eigene Config: sind ihre <c>leadProcess.pid</c> und die des eigenen <c>claude.exe</c> bekannt, zählt
    /// nur deren Gleichheit; sonst gehört sie dazu, wenn ihre
    /// <c>leadSessionId</c> eine bisherige Hauptsitzung ist.</summary>
    private bool IsOwnConfig(TeamConfig config)
    {
        if (config.LeadPid is { } pid && _leadPid is { } own) return pid == own;
        return config.LeadSessionId is { } session && _mainSessions.Contains(session);
    }

    private bool ApplyConfig(string folder, TeamConfig config, DateTimeOffset now)
    {
        var members = config.Members.Where(m => !m.IsLead).ToList();
        var team = _teams.LastOrDefault(g => !g.Ended && string.Equals(g.Folder, folder, StringComparison.OrdinalIgnoreCase));
        if (team is null)
        {
            if (members.Count == 0) return false;
            team = NewGeneration(folder);
        }
        team.Name = config.Name.Length > 0 ? config.Name : folder;   // Claudes Name kann leer sein
        if (config.Members.FirstOrDefault(m => m.IsLead) is { Color: not null } lead)
        {
            team.LeadName = lead.Name;
            team.LeadColor = lead.Color;
        }

        foreach (var m in members)
        {
            var member = team.Members.FirstOrDefault(x => string.Equals(x.Name, m.Name, StringComparison.Ordinal));
            if (member is null)
            {
                member = new TeamMember(m.Name, m.Joined ?? now, team.Members.Count);
                team.Members.Add(member);
            }
            member.Present = true;
            member.ConfigAgentId ??= m.AgentId;
            if (m.Color is not null) member.Color = m.Color;
        }
        var changed = AssignMembers(team);

        foreach (var member in team.Members.Where(x => x.Present && !members.Any(m => string.Equals(m.Name, x.Name, StringComparison.Ordinal))))
        {
            member.Present = false;   // Übergang „in members“ → „fehlt“
            if (member.AgentId is { } id && _byId.TryGetValue(id, out var agent) && !agent.IsFinal)
            {
                FinishAgent(agent, AgentState.Ended, now, reason: null);
                _log($"Teammate beendet: {agent.Id} (nicht mehr im Team)");
                changed = true;
            }
        }

        if (members.Count == 0) EndTeam(team, _mainSessionId);
        return changed;
    }

    /// <summary>Neue Generation des Ordners mit Schlüssel „‹ordner›#‹n›“; über
    /// <see cref="MaxTeamGenerations"/> fällt die älteste beendete weg.</summary>
    private TeamGeneration NewGeneration(string folder)
    {
        var n = _teamGenerationCount.GetValueOrDefault(folder) + 1;
        _teamGenerationCount[folder] = n;
        var team = new TeamGeneration(folder, $"{folder}#{n}");
        _teams.Add(team);
        if (_teams.Count > MaxTeamGenerations && _teams.FirstOrDefault(g => g.Ended) is { } oldest) _teams.Remove(oldest);
        _log($"Team erkannt: {team.Key}");
        return team;
    }

    /// <summary>Mitglieder einer laufenden Generation ihren Agenten zuordnen: je Mitglied der jüngste eigene
    /// Teammate gleichen Namens, dessen <c>team_name</c> fehlt oder der Ordner ist; ein beendeter nur, wenn er noch keinem
    /// oder schon diesem Team gehört (ein Agent eines früheren Teams wandert nicht). Setzt <c>AgentModel.TeamKey</c>, nie
    /// zurück auf null. true, wenn ein Agent einen neuen Schlüssel bekam.</summary>
    private bool AssignMembers(TeamGeneration team)
    {
        var changed = false;
        foreach (var member in team.Members)
        {
            var agent = _agents.LastOrDefault(a =>
                a.Kind == AgentKind.Teammate && IsOwnAgent(a) &&
                string.Equals(a.Name, member.Name, StringComparison.Ordinal) &&
                (a.TeamName is null || string.Equals(a.TeamName, team.Folder, StringComparison.OrdinalIgnoreCase)) &&
                (!a.IsFinal || a.TeamKey is null || a.TeamKey == team.Key));
            if (agent is null) continue;
            member.AgentId = agent.Id;
            if (agent.TeamKey == team.Key) continue;
            agent.TeamKey = team.Key;
            changed = true;
        }
        return changed;
    }

    // ------------------------------------------------------------------ Aufgaben

    /// <summary>Zeiger <c>.session-list</c> im Ordner der Hauptsitzung unter <c>tasks\</c>, bei jeder Lesung neu gelesen; null, wenn es keinen gibt oder er kein sicherer
    /// Ordnername ist (<see cref="TeamReader.ParseSessionList"/>). Ist die Datei nicht lesbar (fehlt oder gesperrt), bleibt
    /// der zuletzt gelesene Zeiger derselben Hauptsitzung. Nennt sie eine Liste, endet der
    /// Rückfall auf die Liste vor <c>/clear</c>; eine leere oder ungültige Datei beendet
    /// ihn nicht (sie könnte halb geschrieben sein), das tut dann die Frist.</summary>
    private string? ReadSessionList(string root)
    {
        if (!string.Equals(_sessionListFor, _mainSessionId, StringComparison.Ordinal))
        {
            _sessionListFor = _mainSessionId;
            _sessionListName = null;
        }
        if (SessionTag(_mainSessionId) is { } own &&
            CheckedPath(Path.Combine(root, "tasks", own, ".session-list"), $"Aufgaben {own}") is { } path &&
            _teamFiles.ReadSmall(path) is { } text)
        {
            _sessionListName = TeamReader.ParseSessionList(text);
            if (_sessionListName is not null) _clearHeldList = null;
        }
        return _sessionListName;
    }

    /// <summary>
    /// Aufgaben der Liste <paramref name="listName"/> (<c>‹wurzel›\tasks\‹liste›</c>) lesen und den Holder nachführen:
    /// Ein neuer Name vergisst Stand und Dateien. Geöffnet werden nur Aufgabendateien
    /// (<see cref="TeamReader.IsTaskFileName"/>) mit geänderter Länge oder Schreibzeit, nach
    /// <c>TaskCreated</c>/<c>TaskCompleted</c> alle. Eine nicht lesbare oder halbe Datei behält ihre letzte gute
    /// Fassung und wird bei der nächsten Lesung wieder versucht; eine verschwundene fällt weg. Scheitert das Auflisten, bleibt alles, wie es ist – nie <c>Update([])</c>; ein leerer oder fehlender Ordner ist eine gelöschte
    /// Liste (der Holder hält dann „✓ alle ‹n› erledigt“). <see cref="TaskListHolder.Update"/> bekommt alle guten Fassungen
    /// (er sortiert und kürzt auf 500) – nur, wenn sich eine Datei, die Farbe eines Besitzers oder der Stand des Holders
    /// geändert hat. Kein Protokoll.
    /// </summary>
    private void ReadTasks(string root, string? listName)
    {
        if (!string.Equals(listName, _taskListName, StringComparison.OrdinalIgnoreCase))
        {
            _taskListName = listName;   // neue Liste: Stand und letzte gute Fassungen vergessen
            _taskFiles.Clear();
            ResetTasks();
        }
        var full = _tasksFullRead;   // erst nach einer erfolgreichen Auflistung verbraucht

        var changed = false;
        if (listName is not null &&
            CheckedPath(Path.Combine(root, "tasks", listName), $"Aufgaben {listName}") is { } dir &&
            _teamFiles.ListEntries(dir) is { } entries)
        {
            _tasksFullRead = false;
            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                if (!TeamReader.IsTaskFileName(entry.Name)) continue;   // nicht .lock, .highwatermark, .session-list, *.tmp.*
                present.Add(entry.Name);
                var known = _taskFiles.GetValueOrDefault(entry.Name);
                if (!full && known is not null && known.Length == entry.Length && known.LastWriteUtc == entry.LastWriteUtc)
                    continue;
                if (CheckedPath(Path.Combine(dir, entry.Name), $"Aufgaben {listName}") is not { } path ||
                    _teamFiles.ReadSmall(path) is not { } text ||
                    TeamReader.ParseTask(text) is not { } task)
                {
                    continue;   // gesperrt, halb geschrieben oder unbekannt: letzte gute Fassung bleibt, nächste Lesung neu
                }
                _taskFiles[entry.Name] = new TaskFileState(entry.Length, entry.LastWriteUtc, task);
                changed = true;
            }
            foreach (var gone in _taskFiles.Keys.Where(name => !present.Contains(name)).ToList())
            {
                _taskFiles.Remove(gone);
                changed = true;
            }
        }
        UpdateTasks(changed);
    }

    /// <summary>Den Holder mit allen guten Fassungen nachführen, wenn sich Dateien änderten, sein Stand vergessen wurde
    /// oder ein Besitzer eine andere Farbe hat (etwa sobald ein Teammate oder sein Team bekannt ist).</summary>
    private void UpdateTasks(bool filesChanged)
    {
        var tasks = _taskFiles.Values.Select(f => f.Task).ToList();
        var colors = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var task in tasks)
            if (task.Owner is { } owner && !colors.ContainsKey(owner)) colors[owner] = OwnerColor(owner);
        var colorsChanged = colors.Count != _taskOwnerColors.Count ||
                            colors.Any(c => !_taskOwnerColors.TryGetValue(c.Key, out var old) || old != c.Value);
        if (!filesChanged && !_tasksDirty && !colorsChanged) return;

        _taskList = _taskHolder.Update(tasks, owner => owner is not null && colors.TryGetValue(owner, out var c) ? c : null);
        _taskOwnerColors = colors;
        _tasksDirty = false;
    }

    /// <summary>Der Holder vergisst seinen Stand (neue Liste, Ende des Teams oder der Sitzung); die letzten guten
    /// Fassungen der Dateien bleiben, die nächste Lesung baut daraus neu.</summary>
    private void ResetTasks()
    {
        _taskHolder.Reset();
        _taskList = null;
        _tasksDirty = true;
        _taskOwnerColors.Clear();
    }

    /// <summary>Team, an dem die Aufgabenliste hängt: das laufende Team im Ordner der Liste, sonst das jüngste laufende; null = keins.</summary>
    private TeamGeneration? TaskListTeam() =>
        _teams.LastOrDefault(g => !g.Ended && string.Equals(g.Folder, _taskListName, StringComparison.OrdinalIgnoreCase))
        ?? _teams.LastOrDefault(g => !g.Ended);

    private string? OwnerColor(string owner)
    {
        var listTeam = TaskListTeam();
        if (listTeam is { LeadColor: { } leadColor, LeadName: { } leadName } && string.Equals(leadName, owner, StringComparison.Ordinal))
            return leadColor;
        if (TaskListTeam()?.Members.FirstOrDefault(m => string.Equals(m.Name, owner, StringComparison.Ordinal)) is { } member &&
            (member.Color ?? (member.AgentId is { } id && _byId.TryGetValue(id, out var a) ? a.Color : null)) is { } color)
        {
            return color;
        }
        return _agents.LastOrDefault(a => a.Kind == AgentKind.Teammate && IsOwnAgent(a) &&
                                          string.Equals(a.Name, owner, StringComparison.Ordinal))?.Color;
    }

    // ------------------------------------------------------------------ Ende

    /// <summary>Ende aller laufenden Teams: <c>SessionEnd</c> außer <c>clear</c>/<c>resume</c> und <see cref="ProcessExited"/>
    /// mit der aktuellen Hauptsitzung (der Rahmen bleibt in ihr), <c>SessionStart</c> <c>startup</c> mit null (das Team
    /// gehörte einer früheren Sitzung). Die Agenten beendet der Aufrufer (<c>EndAllAgents</c>). Die Aufgabenliste vergisst
    /// ihren Stand auch ohne Team, und ein Rückfall auf die Liste vor
    /// <c>/clear</c> endet.</summary>
    private void EndAllTeams(string? endedInSession)
    {
        foreach (var team in _teams.Where(g => !g.Ended)) EndTeam(team, endedInSession);
        ResetTasks();
        _clearHeldList = null;
    }

    /// <summary>Ende einer Generation; hing die Aufgabenliste an ihr, vergisst der Holder seinen Stand – auch ein
    /// gehaltenes „✓ alle ‹n› erledigt“.</summary>
    private void EndTeam(TeamGeneration team, string? endedInSession)
    {
        if (TaskListTeam() == team) ResetTasks();
        team.Ended = true;
        team.EndedInSession = endedInSession;
        _log($"Team beendet: {team.Key}");
    }

    // ------------------------------------------------------------------ Ausgabe

    /// <summary>Nach jedem <see cref="Apply"/>, in jedem <see cref="Poll"/> und nach <see cref="ProcessExited"/>:
    /// <see cref="TeamVersion"/> steigt genau dann, wenn sich der JSON-Text der Teams geändert hat (auch
    /// <c>CurrentSession</c> nach einem Wechsel der Hauptsitzung).</summary>
    private void SyncTeamVersion()
    {
        var json = JsonSerializer.Serialize(BuildTeams(), Json.Web);
        if (string.Equals(json, _teamJson, StringComparison.Ordinal)) return;
        _teamJson = json;
        _teamVersion++;
    }

    /// <summary>Teams ohne Version: je Generation Schlüssel, Name, Mitglieder nach Eintritt (bei Gleichstand nach erster
    /// Sicht), beendet, <c>CurrentSession</c> = läuft oder endete in der aktuellen Hauptsitzung. Die Aufgabenliste steht
    /// am Team, an dem sie hängt (<see cref="TaskListTeam"/>), ohne laufendes Team in <c>SessionTasks</c>;
    /// beendete Teams haben keine.</summary>
    private TeamSnapshotDto BuildTeams()
    {
        var listTeam = TaskListTeam();
        return new(
            [.. _teams.Select(g => new TeamDto(
                Key: g.Key,
                Name: TextUtil.Clip(g.Name, MaxTeamNameChars),
                Members: [.. g.Members.OrderBy(m => m.Joined).ThenBy(m => m.Seq).Select(MemberDto)],
                Tasks: g == listTeam ? _taskList : null,
                Ended: g.Ended,
                CurrentSession: !g.Ended || (g.EndedInSession is not null && g.EndedInSession == _mainSessionId)))],
            SessionTasks: listTeam is null ? _taskList : null,
            Version: 0);
    }

    /// <summary>Mitglied im DTO: Tracker-Kennung, sonst die Kennung der Config; Name einzeilig auf
    /// <see cref="MaxTeamNameChars"/> gekürzt; Farbe der Config, sonst die des Agenten; Eintritt nie null.</summary>
    private TeamMemberDto MemberDto(TeamMember m)
    {
        var name = TextUtil.Clip(m.Name, MaxTeamNameChars);
        var agent = m.AgentId is { } id && _byId.TryGetValue(id, out var a) ? a : null;
        return new TeamMemberDto(m.AgentId ?? m.ConfigAgentId ?? name, name, m.Color ?? agent?.Color, IsoTime.Format(m.Joined));
    }

    /// <summary>Eine Generation eines Team-Ordners (ein Rahmen).</summary>
    private sealed class TeamGeneration(string folder, string key)
    {
        /// <summary>Ordnername unter <c>teams\</c> (session-‹8›); Grundlage von Schlüssel und Vergleichen.</summary>
        public string Folder { get; } = folder;
        public string Key { get; } = key;
        /// <summary>Claudes <c>name</c>, leer → <see cref="Folder"/>.</summary>
        public string Name { get; set; } = folder;
        /// <summary>Alle Mitglieder seit dem Eintritt, auch beendete.</summary>
        public List<TeamMember> Members { get; } = [];
        public bool Ended { get; set; }
        /// <summary>Hauptsitzung beim Ende; null = beendet von einem neuen Prozess (gehört einer früheren Sitzung).</summary>
        public string? EndedInSession { get; set; }
        public string? LeadName { get; set; }
        public string? LeadColor { get; set; }
    }

    /// <summary>Ein Mitglied einer Generation.</summary>
    private sealed class TeamMember(string name, DateTimeOffset joined, int seq)
    {
        /// <summary>Name aus der Config, ungekürzt (Vergleich mit dem Agenten, ordinal).</summary>
        public string Name { get; } = name;
        /// <summary><c>joinedAt</c> der Config, sonst der Zeitpunkt der ersten Sicht.</summary>
        public DateTimeOffset Joined { get; } = joined;
        /// <summary>Reihenfolge der ersten Sicht.</summary>
        public int Seq { get; } = seq;
        /// <summary>Kennung im Team aus der Config (etwa „alpha@session-…“), nicht die Tracker-Kennung.</summary>
        public string? ConfigAgentId { get; set; }
        /// <summary>Tracker-Kennung des zugeordneten Agenten oder null.</summary>
        public string? AgentId { get; set; }
        public string? Color { get; set; }
        /// <summary>Stand in der zuletzt gelesenen Config.</summary>
        public bool Present { get; set; } = true;
    }

    /// <summary>Eine Aufgabendatei: Länge und Schreibzeit aus der Auflistung beim letzten erfolgreichen Lesen und die
    /// dabei gelesene (letzte gute) Fassung.</summary>
    private sealed record TaskFileState(long Length, DateTime LastWriteUtc, TaskFile Task);
}
