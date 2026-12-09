// TeamSnapshots.cs – unveränderliche Daten der Teams und Aufgaben für die Oberfläche
// Stand: 2026-10-27
namespace ClaudeCockpit.Core.Teams;

public sealed record TaskItemDto(
    string Id,
    string Subject,
    string Status,
    string? Owner,
    string? OwnerColor,
    IReadOnlyList<string> BlockedBy);

/// <summary>Eine Aufgabenliste (eines Teams oder der Sitzung ohne Team).</summary>
/// <param name="Items">Aufgaben (höchstens 500).</param>
/// <param name="AllDone">true = gehaltene Liste: Claude hat sie nach der letzten Erledigung gelöscht, das Cockpit zeigt
/// „✓ alle ‹n› erledigt“, bis neue Aufgaben entstehen.</param>
/// <param name="Total">Zahl aller Aufgaben der Liste (auch über die Grenze von <paramref name="Items"/> hinaus).</param>
public sealed record TaskListDto(IReadOnlyList<TaskItemDto> Items, bool AllDone, int Total);

/// <summary>Ein Mitglied eines Teams.</summary>
/// <param name="AgentId">Tracker-Kennung des Agenten (wie <c>AgentSummary.Id</c>), wenn ein Agent über den Namen passt,
/// sonst die <c>agentId</c> aus Claudes Team-Config.</param>
/// <param name="Name">Name des Teammates, etwa „alpha“.</param>
/// <param name="Color">Claudes Farbname (etwa „blue“) oder null.</param>
/// <param name="Joined">Eintritt nach <c>IsoTime.Format</c>, nie null.</param>
public sealed record TeamMemberDto(string AgentId, string Name, string? Color, string Joined);

/// <summary>Ein Team als Rahmen im Reiter „Agenten“.</summary>
/// <param name="Key">Schlüssel des Rahmens „session-‹8›#‹n›“; ‹n› ist die Generation.</param>
/// <param name="Name">Claudes Teamname „session-‹8›“ (die Seite zeigt ihn höchstens als Tooltip).</param>
/// <param name="Members">alle Mitglieder seit dem Eintritt, auch beendete, bis zum Ende des Teams.</param>
/// <param name="Tasks">Aufgabenliste des Teams oder null (ohne Aufgaben).</param>
/// <param name="Ended">true, wenn das Team beendet ist.</param>
/// <param name="CurrentSession">false = Team einer früheren Sitzung.</param>
public sealed record TeamDto(
    string Key,
    string Name,
    IReadOnlyList<TeamMemberDto> Members,
    TaskListDto? Tasks,
    bool Ended,
    bool CurrentSession);

/// <summary>Teams und Aufgaben der Sitzung (<c>team</c>).</summary>
/// <param name="Teams">Teams des Cockpit-Laufs.</param>
/// <param name="SessionTasks">Aufgabenliste der Sitzung ohne Team oder null.</param>
/// <param name="Version">steigt bei jeder Änderung; der Host schiebt nur neue
/// Versionen.</param>
public sealed record TeamSnapshotDto(IReadOnlyList<TeamDto> Teams, TaskListDto? SessionTasks, long Version);
