// SessionSwitchConfigEdit.cs – Werte für config.json beim Ändern der Schalter je Projekt (Unendlich-Sitzung)
// Zweck: Das Popup schaltet „Automatik“, „Eigene Routine lädt den Bericht“ und „Übergabe-Routine des Cockpits“ je
//        Arbeitsordner. SetProject liefert die Schlüssel für ConfigStore.SaveJsonValues (rein, ohne Datei; Schreiben auf dem
//        Thread-Pool), Apply die so geänderte Konfiguration (für Tests und die Sicht bis zum Neuladen).
// Stand: 2026-12-22
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Handover;
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.SessionSwitch;

public static class SessionSwitchConfigEdit
{
    public const string ProjectsKey = "sessionSwitch.projects";

    /// <summary>Schlüssel und Werte für <c>ConfigStore.SaveJsonValues</c>; <c>null</c>, wenn die Liste in der Datei ungültig ist.
    /// <paramref name="routine"/> <c>null</c> behält den Wert des Eintrags (neuer Eintrag: aus).</summary>
    public static IReadOnlyList<KeyValuePair<string, JsonNode?>>? SetProject(CockpitConfig c, string projectPath, bool auto, bool ownRoutine, bool? routine = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(projectPath);
        if (!c.SessionSwitchProjectsValid) return null;
        var projects = Changed(c, projectPath, auto, ownRoutine, routine);
        var array = new JsonArray(projects.Select(p => (JsonNode?)ToObject(p)).ToArray());
        return [new KeyValuePair<string, JsonNode?>(ProjectsKey, array)];
    }

    /// <summary>Die Konfiguration mit dem geänderten Eintrag; bei ungültiger Liste unverändert.</summary>
    public static CockpitConfig Apply(CockpitConfig c, string projectPath, bool auto, bool ownRoutine, bool? routine = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(projectPath);
        return c.SessionSwitchProjectsValid ? c with { SessionSwitchProjects = Changed(c, projectPath, auto, ownRoutine, routine) } : c;
    }

    private static List<SessionSwitchProject> Changed(CockpitConfig c, string projectPath, bool auto, bool ownRoutine, bool? routine)
    {
        var projects = c.SessionSwitchProjects.ToList();
        var at = projects.FindIndex(p => RecentFolders.SamePath(p.Path, projectPath));
        var entry = at >= 0
            ? projects[at] with { Auto = auto, OwnRoutine = ownRoutine, Routine = routine ?? projects[at].Routine }
            : new SessionSwitchProject(RecentFolders.NormalizePath(projectPath), auto, routine ?? false, ownRoutine, null);
        if (entry.Routine && entry.Folder is null && !entry.OwnRoutine) entry = entry with { Folder = HandoverDefaults.CockpitFolder };
        // Nur die eigene Routine an: Der Ordner der Cockpit-Routine fällt weg, Schicht A sucht wieder im Standardordner, wo die
        // eigene Routine schreibt.
        if (!entry.Routine && entry.OwnRoutine && string.Equals(entry.Folder, HandoverDefaults.CockpitFolder, StringComparison.Ordinal))
            entry = entry with { Folder = null };
        if (at >= 0) projects[at] = entry;
        else projects.Add(entry);
        return projects;
    }

    private static JsonObject ToObject(SessionSwitchProject p)
    {
        var o = new JsonObject { ["path"] = p.Path, ["auto"] = p.Auto, ["routine"] = p.Routine, ["ownRoutine"] = p.OwnRoutine };
        if (p.Folder is not null) o["folder"] = p.Folder;
        return o;
    }
}
