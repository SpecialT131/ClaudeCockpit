// SessionSwitchConfigEdit.cs – Werte für config.json beim Ändern der Schalter je Projekt (Unendlich-Sitzung)
// Zweck: Das Popup schaltet „Automatik“ und „Eigene Routine lädt den Bericht“ je Arbeitsordner. SetProject liefert die
//        Schlüssel für ConfigStore.SaveJsonValues (rein, ohne Datei; Schreiben auf dem Thread-Pool), Apply die so
//        geänderte Konfiguration (für Tests und die Sicht bis zum Neuladen).
// Stand: 2026-12-10
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.SessionSwitch;

public static class SessionSwitchConfigEdit
{
    public const string ProjectsKey = "sessionSwitch.projects";

    /// <summary>Schlüssel und Werte für <c>ConfigStore.SaveJsonValues</c>; <c>null</c>, wenn die Liste in der Datei ungültig ist.</summary>
    public static IReadOnlyList<KeyValuePair<string, JsonNode?>>? SetProject(CockpitConfig c, string projectPath, bool auto, bool ownRoutine)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(projectPath);
        if (!c.SessionSwitchProjectsValid) return null;
        var projects = Changed(c, projectPath, auto, ownRoutine);
        var array = new JsonArray(projects.Select(p => (JsonNode?)ToObject(p)).ToArray());
        return [new KeyValuePair<string, JsonNode?>(ProjectsKey, array)];
    }

    /// <summary>Die Konfiguration mit dem geänderten Eintrag; bei ungültiger Liste unverändert.</summary>
    public static CockpitConfig Apply(CockpitConfig c, string projectPath, bool auto, bool ownRoutine)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(projectPath);
        return c.SessionSwitchProjectsValid ? c with { SessionSwitchProjects = Changed(c, projectPath, auto, ownRoutine) } : c;
    }

    private static List<SessionSwitchProject> Changed(CockpitConfig c, string projectPath, bool auto, bool ownRoutine)
    {
        var projects = c.SessionSwitchProjects.ToList();
        var at = projects.FindIndex(p => RecentFolders.SamePath(p.Path, projectPath));
        if (at >= 0) projects[at] = projects[at] with { Auto = auto, OwnRoutine = ownRoutine };
        else projects.Add(new SessionSwitchProject(RecentFolders.NormalizePath(projectPath), auto, false, ownRoutine, null));
        return projects;
    }

    private static JsonObject ToObject(SessionSwitchProject p)
    {
        var o = new JsonObject { ["path"] = p.Path, ["auto"] = p.Auto, ["routine"] = p.Routine, ["ownRoutine"] = p.OwnRoutine };
        if (p.Folder is not null) o["folder"] = p.Folder;
        return o;
    }
}
