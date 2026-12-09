// StatsFilter.cs – Filter der Statistik für Claude (MCP) und die Matrix Bereich × Filter
// Zweck: StatsWho/StatsArea, StatsFilterInput (rohe Eingaben), StatsKnown, StatsFilter.Resolve
//        (Projekt nach Ordner oder Name, „.“ = Ordner der Sitzung; Sitzung ab 8 Zeichen; Modell nach Kennung oder Name; who),
//        FolderKey/FolderName (dieselben Regeln wie folderKey/folderName in central-format.js) und StatsMatrix (welcher Bereich
//        welchen Filter kennt). Effort und Agententyp gelten als Rohtext (Werte der CLI ändern sich, nicht prüfen). Rein.
//        Folder im Ergebnis ist der FolderKey; SessionId und Model sind die vollen Kennungen aus StatsKnown.
// Stand: 2026-12-02
namespace ClaudeCockpit.Core.Stats;

public enum StatsWho { All, Main, Agents }

public enum StatsArea { Summary, Projects, Sessions, Models, Efforts, ModelEffort, Agents, Tools, Mcp, Skills, Files, Context }

public sealed record StatsFilterInput(string? Project, string? Session, string? Model, string? Effort, string? AgentType, string? Who);

/// <summary>Was die Statistik kennt: Projekte (Ordner, Name), Kennungen der Sitzungen, Modelle (Kennung, Name).</summary>
public sealed record StatsKnown(
    IReadOnlyList<(string Folder, string Name)> Projects,
    IReadOnlyList<string> SessionIds,
    IReadOnlyList<(string Id, string Name)> Models);

public sealed record StatsFilter(string? Folder, string? SessionId, string? Model, string? Effort, string? AgentType, StatsWho Who)
{
    public const int MinSessionChars = 8;

    /// <summary>Löst die Eingaben auf; bei Fehler <c>null</c> und die Meldung in <paramref name="error"/>.</summary>
    public static StatsFilter? Resolve(StatsFilterInput input, StatsKnown known, string? sessionFolder, out string? error)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(known);
        error = null;

        string? folder = null;
        var project = Norm(input.Project);
        if (project is not null)
        {
            if (project == ".")
            {
                folder = FolderKey(sessionFolder);
                if (folder is null) { error = StatsTexts.DotWithoutSession; return null; }
            }
            else if (!ResolveProject(project, known, out folder, out error)) return null;
        }

        string? session = null;
        var sess = Norm(input.Session);
        if (sess is not null && !ResolveSession(sess, known, out session, out error)) return null;

        string? model = null;
        var mod = Norm(input.Model);
        if (mod is not null && !ResolveModel(mod, known, out model, out error)) return null;

        var who = StatsWho.All;
        var w = Norm(input.Who);
        if (w is not null)
        {
            switch (w.ToLowerInvariant())
            {
                case "all": break;
                case "main": who = StatsWho.Main; break;
                case "agents": who = StatsWho.Agents; break;
                default: error = StatsTexts.UnknownWho(w); return null;
            }
        }

        return new StatsFilter(folder, session, model, Norm(input.Effort), Norm(input.AgentType), who);
    }

    private static bool ResolveProject(string value, StatsKnown known, out string? folder, out string? error)
    {
        folder = null;
        error = null;
        var key = FolderKey(value);
        foreach (var (f, _) in known.Projects)
        {
            if (key is not null && FolderKey(f) == key) { folder = key; return true; }
        }
        var hits = new List<string>();
        foreach (var (f, name) in known.Projects)
        {
            var k = FolderKey(f);
            if (k is null || hits.Contains(k)) continue;
            if (string.Equals(name, value, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(FolderName(f), value, StringComparison.OrdinalIgnoreCase)) hits.Add(k);
        }
        if (hits.Count == 1) { folder = hits[0]; return true; }
        if (hits.Count > 1) { error = StatsTexts.AmbiguousProject(value, hits); return false; }
        var names = known.Projects.Select(p => p.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        error = StatsTexts.UnknownProject(value, names);
        return false;
    }

    private static bool ResolveSession(string value, StatsKnown known, out string? id, out string? error)
    {
        id = null;
        error = null;
        if (value.Length < MinSessionChars) { error = StatsTexts.SessionTooShort(value); return false; }
        foreach (var s in known.SessionIds)
        {
            if (string.Equals(s, value, StringComparison.OrdinalIgnoreCase)) { id = s; return true; }
        }
        var hits = known.SessionIds.Where(s => s.StartsWith(value, StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
        if (hits.Count == 1) { id = hits[0]; return true; }
        error = hits.Count == 0 ? StatsTexts.UnknownSession(value) : StatsTexts.AmbiguousSession(value, hits);
        return false;
    }

    private static bool ResolveModel(string value, StatsKnown known, out string? id, out string? error)
    {
        id = null;
        error = null;
        foreach (var (mid, _) in known.Models)
        {
            if (string.Equals(mid, value, StringComparison.OrdinalIgnoreCase)) { id = mid; return true; }
        }
        var byName = known.Models.Where(m => string.Equals(m.Name, value, StringComparison.OrdinalIgnoreCase)).Select(m => m.Id).Distinct().ToList();
        if (byName.Count == 1) { id = byName[0]; return true; }
        if (byName.Count > 1) { error = StatsTexts.AmbiguousModel(value, byName); return false; }
        error = StatsTexts.UnknownModel(value, known.Models.Select(m => string.IsNullOrEmpty(m.Name) ? m.Id : m.Name).ToList());
        return false;
    }

    /// <summary>Schlüssel eines Ordners zum Vergleich wie <c>folderKey</c> in central-format.js: „/“ wird „\“, „\“ am Ende fällt
    /// weg (außer „C:\“ und „\\“), Kleinschreibung; leer → <c>null</c>.</summary>
    public static string? FolderKey(string? path)
    {
        if (path is null || path.Trim().Length == 0) return null;
        var p = path.Replace('/', '\\');
        while (p.Length > 1 && p.EndsWith('\\') && !IsDriveRoot(p) && p != @"\\") p = p[..^1];
        return p.ToLowerInvariant();
    }

    /// <summary>Letzter Teil des Pfads wie <c>folderName</c> in central-format.js („C:\“ bleibt „C:\“, „C:“ wird „C:\“); leer → "".</summary>
    public static string FolderName(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        var trimmed = path.TrimEnd('\\', '/');
        if (trimmed.Length == 0) return path;
        if (trimmed.Length == 2 && trimmed[1] == ':' && char.IsAsciiLetter(trimmed[0])) return trimmed + "\\";
        var at = Math.Max(trimmed.LastIndexOf('\\'), trimmed.LastIndexOf('/'));
        return trimmed[(at + 1)..];
    }

    private static bool IsDriveRoot(string p) => p.Length == 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] == '\\';

    private static string? Norm(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>Matrix Bereich × Filter: welcher Bereich kennt welchen Filter.</summary>
public static class StatsMatrix
{
    /// <summary>Meldung, wenn der Bereich einen gesetzten Filter nicht kennt (Werkzeuge: Modell, Effort, Agententyp); sonst <c>null</c>.</summary>
    public static string? Check(StatsArea area, StatsFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (area is not (StatsArea.Tools or StatsArea.Mcp or StatsArea.Skills or StatsArea.Files)) return null;
        var names = new List<string>();
        if (filter.Model is not null) names.Add("Modell");
        if (filter.Effort is not null) names.Add("Effort");
        if (filter.AgentType is not null) names.Add("Agententyp");
        return names.Count == 0 ? null : StatsTexts.NoToolFilter(names);
    }

    /// <summary>Wahr, wenn ein Teil des Bereichs mit Hinweis fehlt: bei <c>Agents</c> die Spalte „Läufe“ (Modell, Effort),
    /// bei <c>Context</c> der ganze Teil (Modell, Effort, Agententyp, who = agents).</summary>
    public static bool Partial(StatsArea area, StatsFilter filter) => PartialNote(area, filter) is not null;

    /// <summary>Der Hinweis zu <see cref="Partial"/> oder <c>null</c>.</summary>
    public static string? PartialNote(StatsArea area, StatsFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var names = new List<string>();
        switch (area)
        {
            case StatsArea.Agents:
                if (filter.Model is not null) names.Add("Modell");
                if (filter.Effort is not null) names.Add("Effort");
                return names.Count == 0 ? null : StatsTexts.RunsColumnMissing(names);
            case StatsArea.Context:
                if (filter.Model is not null) names.Add("Modell");
                if (filter.Effort is not null) names.Add("Effort");
                if (filter.AgentType is not null) names.Add("Agententyp");
                if (filter.Who == StatsWho.Agents) names.Add("who = agents");
                return names.Count == 0 ? null : StatsTexts.ContextMissing(names);
            default:
                return null;
        }
    }
}
