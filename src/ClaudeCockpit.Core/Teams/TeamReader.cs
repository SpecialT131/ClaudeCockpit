// TeamReader.cs – Zerleger für Claudes Team-Config (teams\session-‹8›\config.json), Aufgabendateien
//                 (tasks\‹liste›\‹n›.json) und den Zeiger tasks\session-‹8›\.session-list
// Zweck: Der Tracker liest die Dateien über ITeamFiles und gibt ihren Text hierher. Formen gemessen mit Claude
//        Code 2.1.311: config.json in Abschnitt 2, Aufgabendateien in Abschnitt 5 (id, subject, status, owner, blocks, blockedBy;
//        daneben .lock, .highwatermark und Zwischendateien *.tmp.*, Abschnitt 2), .session-list nach /clear in den
//        Abschnitten 5 und 7 (Text „session-bfd0ed3e“ ohne Zeilenumbruch). Format undokumentiert: unbekannte Felder stören
//        nicht.
// Stand: 2026-10-28
using System.Buffers;
using System.Globalization;
using System.Text.Json;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Teams;

public sealed record TeamConfig(string Name, int? LeadPid, string? LeadSessionId, IReadOnlyList<TeamConfigMember> Members);

public sealed record TeamConfigMember(string Name, string? AgentId, string? Color, DateTimeOffset? Joined, bool IsLead);

public sealed record TaskFile(string Id, string Subject, string Status, string? Owner,
    IReadOnlyList<string> Blocks, IReadOnlyList<string> BlockedBy);

/// <summary>Zerleger für Team-Config, Aufgabendateien und <c>.session-list</c>; rein, wirft nie.</summary>
public static class TeamReader
{
    public const string LeadName = "team-lead";

    /// <summary>Zustand „offen“ einer Aufgabe.</summary>
    public const string StatusPending = "pending";
    /// <summary>Zustand „in Arbeit“ einer Aufgabe.</summary>
    public const string StatusInProgress = "in_progress";
    /// <summary>Zustand „erledigt“ einer Aufgabe.</summary>
    public const string StatusCompleted = "completed";

    /// <summary>Höchste Länge des Betreffs einer Aufgabe.</summary>
    public const int MaxSubjectChars = 200;

    /// <summary>Höchste Länge des Namens aus <c>.session-list</c>.</summary>
    public const int MaxListNameChars = 100;

    /// <summary>So viele Zeichen des Betreffs werden höchstens geglättet. Ein Betreff erst hinter so viel Leerraum fällt weg.</summary>
    private const int MaxSubjectInputChars = 4096;

    private const int MaxTaskNumberDigits = 9;
    private const string TaskFileExtension = ".json";
    private const long MinUnixMilliseconds = -62_135_596_800_000;   // DateTimeOffset.MinValue
    private const long MaxUnixMilliseconds = 253_402_300_799_999;   // DateTimeOffset.MaxValue

    private static readonly SearchValues<char> ListNameChars =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._-");

    /// <summary>Inhalt einer <c>config.json</c>; null bei leerem, halbem oder kaputtem JSON und wenn die Wurzel kein
    /// Objekt ist. Wirft nie.</summary>
    public static TeamConfig? ParseConfig(string json)
    {
        if (ParseObject(json) is not { } doc) return null;
        using (doc)
        {
            var root = doc.RootElement;
            var leadAgentId = Exact(root, "leadAgentId");
            return new TeamConfig(
                Name: root.TextOf("name") ?? "",
                LeadPid: LeadPid(root),
                LeadSessionId: Exact(root, "leadSessionId"),
                Members: Members(root, leadAgentId));
        }
    }

    /// <summary>Inhalt einer Aufgabendatei; null bei leerem, halbem oder kaputtem JSON, wenn die Wurzel kein Objekt ist,
    /// <c>id</c> fehlt oder ungültig ist oder <c>status</c> keiner der drei bekannten Zustände ist. Wirft nie.</summary>
    public static TaskFile? ParseTask(string json)
    {
        if (ParseObject(json) is not { } doc) return null;
        using (doc)
        {
            var root = doc.RootElement;
            if (!root.TryGet("id", out var idValue) || IdText(idValue) is not { } id) return null;
            if (Exact(root, "status") is not ({ } status and (StatusPending or StatusInProgress or StatusCompleted))) return null;
            return new TaskFile(
                Id: id,
                Subject: TextUtil.Clip(TextUtil.Truncate(root.TextOf("subject"), MaxSubjectInputChars, marker: ""),
                                       MaxSubjectChars),
                Status: status,
                Owner: Exact(root, "owner"),
                Blocks: IdList(root, "blocks"),
                BlockedBy: IdList(root, "blockedBy"));
        }
    }

    /// <summary>true für den Namen einer Aufgabendatei „‹n›.json“ (1–9 Ziffern 0–9, Endung ohne Groß-/Kleinschreibung);
    /// false für <c>.lock</c>, <c>.highwatermark</c>, <c>.session-list</c>, Zwischendateien <c>*.tmp.*</c> und alles
    /// andere.</summary>
    public static bool IsTaskFileName(string fileName)
    {
        if (string.IsNullOrEmpty(fileName) || !fileName.EndsWith(TaskFileExtension, StringComparison.OrdinalIgnoreCase))
            return false;
        var digits = fileName.AsSpan(0, fileName.Length - TaskFileExtension.Length);
        return digits.Length is >= 1 and <= MaxTaskNumberDigits && !digits.ContainsAnyExceptInRange('0', '9');
    }

    /// <summary>Name der Aufgabenliste, auf die eine Sitzung nach <c>/clear</c> zeigt (<c>.session-list</c>): die erste
    /// nicht leere Zeile ohne BOM, getrimmt; null, wenn sie fehlt oder kein sicherer Ordnername ist.</summary>
    public static string? ParseSessionList(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var name = TextUtil.FirstLine(text.TrimStart('\uFEFF'));
        return name.Length is >= 1 and <= MaxListNameChars
               && !name.EndsWith('.')   // auch „.“ und „..“; Windows schneidet Punkte am Ende ab
               && !name.AsSpan().ContainsAnyExcept(ListNameChars)
            ? name
            : null;
    }

    private static JsonDocument? ParseObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        JsonDocument? doc = null;
        try
        {
            doc = JsonDocument.Parse(json.TrimStart('\uFEFF'));
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc;
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            // ArgumentException: rohes einsames Ersatzzeichen im Text (kein Escape)
        }
        doc?.Dispose();
        return null;
    }

    private static int? LeadPid(JsonElement root) =>
        root.TryGet("leadProcess", out var process) && process.TryGet("pid", out var pid)
        && pid.ValueKind == JsonValueKind.Number && pid.TryGetInt32(out var value) && value > 0
            ? value
            : null;

    private static List<TeamConfigMember> Members(JsonElement root, string? leadAgentId)
    {
        var members = new List<TeamConfigMember>();
        if (!root.TryGet("members", out var list) || list.ValueKind != JsonValueKind.Array) return members;
        foreach (var m in list.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Object || m.TextOf("name") is not { } name) continue;
            var agentId = Exact(m, "agentId");
            var isLead = name == LeadName || Exact(m, "agentType") == LeadName || (agentId is not null && agentId == leadAgentId);
            members.Add(new TeamConfigMember(name, agentId, m.TextOf("color"), Joined(m), isLead));
        }
        return members;
    }

    private static DateTimeOffset? Joined(JsonElement member) =>
        member.TryGet("joinedAt", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var ms)
        && ms is >= MinUnixMilliseconds and <= MaxUnixMilliseconds
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
            : null;

    /// <summary>Nummer einer Aufgabe: Text (streng, nicht leer) oder ganze JSON-Zahl als Text; sonst null.</summary>
    private static string? IdText(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.TryGetString(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null,
        JsonValueKind.Number => v.TryGetInt64(out var n) ? n.ToString(CultureInfo.InvariantCulture) : null,
        _ => null,
    };

    private static List<string> IdList(JsonElement root, string name)
    {
        var ids = new List<string>();
        if (!root.TryGet(name, out var list) || list.ValueKind != JsonValueKind.Array) return ids;
        foreach (var v in list.EnumerateArray())
        {
            if (IdText(v) is { } id) ids.Add(id);
        }
        return ids;
    }

    /// <summary>Kennung oder Vergleichswert: nur gültiger, nicht leerer JSON-Text.</summary>
    private static string? Exact(JsonElement e, string name) =>
        e.TryGet(name, out var v) && v.TryGetString(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
