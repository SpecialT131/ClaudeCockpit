// CentralGoneSessions.cs – Hintergrund-Sitzungen, die Claude noch als wartend führt, die sich aber nicht mehr öffnen lassen
// Zweck: Fix-Branch „verwaiste Hintergrund-Sitzungen“.
//        claude agents --json listet Hintergrund-Sitzungen mit state working oder blocked auch nach dem Ende ihres Prozesses
//        (dann ohne pid); hat Claude ihr Protokoll aufgeräumt, weigert sich claude, die Zeile zu öffnen (Doku agent-view,
//        https://code.claude.com/docs/en/agent-view). Eine solche Zeile wartet auf niemanden: Die Zentrale zeigt sie als „nicht
//        mehr zu öffnen“, ohne Abzeichen. Mark setzt dafür ClaudeAgentEntry.Gone; alles Weitere regelt CentralSessions.
// Stand: 2026-11-30
using System.Text.Json;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Central;

/// <summary>Erkennt Hintergrund-Sitzungen, die sich nicht mehr öffnen lassen (Regeln im Kopf der Datei).</summary>
public static class CentralGoneSessions
{
    /// <summary>Größte Zustandsdatei, die gelesen wird.</summary>
    public const long MaxStateBytes = 1024 * 1024;

    /// <summary>Höchstens so viele Ordner unter projects; mehr → unbekannt.</summary>
    public const int MaxProjectDirs = 5000;

    private static readonly EnumerationOptions AllDirs = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    /// <summary>Wie <see cref="Mark(IReadOnlyList{ClaudeAgentEntry}, string?)"/> für ein Ergebnis der Abfrage (nur „ok“); ohne
    /// Treffer dasselbe Objekt.</summary>
    public static CentralAgentsResult Mark(CentralAgentsResult result, string? projectsDir)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.State != CentralAgentsStates.Ok || result.Agents is not { } agents) return result;
        var marked = Mark(agents, projectsDir);
        return ReferenceEquals(marked, agents) ? result : result with { Agents = marked };
    }

    /// <summary>Die Einträge mit <see cref="ClaudeAgentEntry.Gone"/> (Regeln im Kopf); ohne Treffer dieselbe Liste.</summary>
    public static IReadOnlyList<ClaudeAgentEntry> Mark(IReadOnlyList<ClaudeAgentEntry> agents, string? projectsDir)
    {
        ArgumentNullException.ThrowIfNull(agents);
        if (!agents.Any(IsCandidate) || UrlPolicy.CheckLocalPath(projectsDir) is not { } projects) return agents;

        List<ClaudeAgentEntry>? marked = null;
        for (var i = 0; i < agents.Count; i++)
        {
            if (!IsCandidate(agents[i]) || !IsGone(agents[i], projects)) continue;
            marked ??= [.. agents];
            marked[i] = agents[i] with { Gone = true };
        }
        return marked is null ? agents : marked.AsReadOnly();
    }

    private static bool IsCandidate(ClaudeAgentEntry? e) =>
        e is { Kind: "background", State: "blocked", Pid: null }
        && HookOrigin.IsValidJobId(e.Id) && HandoffArguments.IsSessionId(e.SessionId);

    private static bool IsGone(ClaudeAgentEntry entry, string projects)
    {
        try
        {
            return SessionIds(entry, projects) is { } ids && HasTranscript(projects, ids) == false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException
                                      or JsonException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return false;   // unbekannt
        }
    }

    /// <summary>Kennungen aus der Zustandsdatei; null, wenn sie fehlt, zu groß oder kaputt ist oder die Kennung der Liste nicht
    /// nennt.</summary>
    private static HashSet<string>? SessionIds(ClaudeAgentEntry entry, string projects)
    {
        var path = Path.Combine(ClaudeHome.RootOf(projects), "jobs", entry.Id!, "state.json");
        if (UrlPolicy.CheckLocalPath(path) is not { } file) return null;
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > MaxStateBytes) return null;
        using var doc = JsonDocument.Parse(stream);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in doc.RootElement.EnumerateObject())
        {
            if (property.Name.EndsWith("sessionId", StringComparison.OrdinalIgnoreCase)
                && property.Value.TryGetString(out var id) && HandoffArguments.IsSessionId(id))
                ids.Add(id);
        }
        return ids.Contains(entry.SessionId!) ? ids : null;
    }

    /// <summary>Ob zu einer der Kennungen ein Protokoll in einem Ordner direkt unter projects liegt; null = unbekannt.</summary>
    private static bool? HasTranscript(string projects, IReadOnlyCollection<string> ids)
    {
        if (!Directory.Exists(projects)) return null;
        var count = 0;
        foreach (var dir in new DirectoryInfo(projects).EnumerateDirectories("*", AllDirs))
        {
            if (++count > MaxProjectDirs || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            foreach (var id in ids)
            {
                if (UrlPolicy.CheckLocalPath(Path.Combine(dir.FullName, id + ".jsonl")) is not { } file) return null;
                if (File.Exists(file)) return true;
            }
        }
        return false;
    }
}
