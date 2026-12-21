// RoutineFile.cs
// Zweck: Die Datei liegt im Sitzungsordner und trägt alles, was das Programm ohne Rückfrage braucht: Cockpit
//        (Pid, Startzeit), Sprache, Schalter, Projekt, aufgelöster Berichtsordner und Vorlage, Stufen, Tage, Sitzungskontext, Protokollordner.
//        Nur Utf8JsonReader/Utf8JsonWriter/JsonDocument (Native AOT, nie JsonSerializer). RoutineRequest ist der Auftrag mit
//        der Ordner-Einstellung; Resolve löst Ordner und Vorlage auf (Zeichenkettenarbeit, nur fileExists greift auf die Platte zu).
// Stand: 2026-12-21
using System.Text.Encodings.Web;
using System.Text.Json;
using ClaudeCockpit.Core.SessionSwitch;

namespace ClaudeCockpit.Core.Handover;

/// <summary>Stufen in Prozent; <see cref="Switch"/> wird elementweise verglichen.</summary>
public sealed record RoutineLevels(int Report, int Remind, IReadOnlyList<int> Switch)
{
    public bool Equals(RoutineLevels? other) =>
        other is not null && Report == other.Report && Remind == other.Remind && Switch.SequenceEqual(other.Switch);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(Report);
        h.Add(Remind);
        foreach (var s in Switch) h.Add(s);
        return h.ToHashCode();
    }
}

/// <summary>Sitzung und zuletzt bekannter Füllstand in Prozent.</summary>
public sealed record RoutineContext(string Session, int Percent);

/// <summary>Auftrag; <see cref="Path"/> ist das Ziel der Datei (steht nicht in der Datei).</summary>
public sealed record RoutineRequest(string Path, int CockpitPid, long CockpitStartedMs, string Language, bool Routine, bool Auto,
    string ProjectRoot, string FolderSetting, RoutineLevels Levels, int OpenReportDays, RoutineContext? Context, string LogFolder);

public sealed record RoutineFile(int Version, int CockpitPid, long CockpitStartedMs, string Language, bool Routine, bool Auto,
    string ProjectRoot, string? Folder, string? Template, RoutineLevels Levels, int OpenReportDays, RoutineContext? Context, string LogFolder)
{
    public const int CurrentVersion = 1;

    public byte[] ToJson()
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteNumber("version", Version);
            w.WriteStartObject("cockpit");
            w.WriteNumber("pid", CockpitPid);
            w.WriteNumber("started", CockpitStartedMs);
            w.WriteEndObject();
            w.WriteString("language", Language);
            w.WriteBoolean("routine", Routine);
            w.WriteBoolean("auto", Auto);
            w.WriteString("projectRoot", ProjectRoot);
            w.WriteString("folder", Folder);
            w.WriteString("template", Template);
            w.WriteStartObject("levels");
            w.WriteNumber("report", Levels.Report);
            w.WriteNumber("remind", Levels.Remind);
            w.WriteStartArray("switch");
            foreach (var s in Levels.Switch) w.WriteNumberValue(s);
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteNumber("openReportDays", OpenReportDays);
            if (Context is null) w.WriteNull("context");
            else
            {
                w.WriteStartObject("context");
                w.WriteString("session", Context.Session);
                w.WriteNumber("percent", Context.Percent);
                w.WriteEndObject();
            }
            w.WriteString("logFolder", LogFolder);
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    /// <summary><c>null</c> bei kaputtem JSON, <c>version</c> ≠ 1, fehlendem Pflichtfeld, falschem Typ oder <c>switch</c> nicht 1–5 streng aufsteigend.</summary>
    public static RoutineFile? TryParse(ReadOnlySpan<byte> json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!Int(root, "version", out var version) || version != CurrentVersion) return null;
            if (!Obj(root, "cockpit", out var cockpit) || !Int(cockpit, "pid", out var pid) || !Long(cockpit, "started", out var started)) return null;
            if (!Str(root, "language", out var language) || !Bool(root, "routine", out var routine) || !Bool(root, "auto", out var auto)) return null;
            if (!Str(root, "projectRoot", out var projectRoot) || !OptStr(root, "folder", out var folder) || !OptStr(root, "template", out var template)) return null;
            if (!Obj(root, "levels", out var levels) || !Int(levels, "report", out var report) || !Int(levels, "remind", out var remind)) return null;
            if (!levels.TryGetProperty("switch", out var sw) || sw.ValueKind != JsonValueKind.Array) return null;
            var list = new List<int>();
            foreach (var item in sw.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var n)) return null;
                list.Add(n);
            }
            if (list.Count is < 1 or > 5) return null;
            for (var i = 0; i < list.Count; i++)
                if (i > 0 && list[i] <= list[i - 1]) return null;
            if (!Int(root, "openReportDays", out var days) || !Str(root, "logFolder", out var logFolder)) return null;
            RoutineContext? context = null;
            if (root.TryGetProperty("context", out var c) && c.ValueKind != JsonValueKind.Null)
            {
                if (c.ValueKind != JsonValueKind.Object || !Str(c, "session", out var session) || !Int(c, "percent", out var percent)) return null;
                context = new RoutineContext(session, percent);
            }
            return new RoutineFile(version, pid, started, language, routine, auto, projectRoot, folder, template,
                new RoutineLevels(report, remind, list), days, context, logFolder);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Löst Ordner (relativ zum Projekt oder absolut, nie UNC oder Netzlaufwerk) und Vorlage auf.</summary>
    public static RoutineFile Resolve(RoutineRequest r, Func<string, bool> isNetworkDrive, Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(fileExists);
        var folder = HandoverFolderScan.Resolve(r.ProjectRoot, r.FolderSetting, isNetworkDrive);
        string? template = null;
        if (folder is not null)
        {
            var candidate = Path.Combine(folder, HandoverDefaults.TemplateName);
            if (fileExists(candidate)) template = candidate;
        }
        return new RoutineFile(CurrentVersion, r.CockpitPid, r.CockpitStartedMs, r.Language, r.Routine, r.Auto, r.ProjectRoot,
            folder, template, r.Levels, r.OpenReportDays, r.Context, r.LogFolder);
    }

    private static bool Obj(JsonElement e, string name, out JsonElement value) =>
        e.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;

    private static bool Int(JsonElement e, string name, out int value)
    {
        value = 0;
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out value);
    }

    private static bool Long(JsonElement e, string name, out long value)
    {
        value = 0;
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out value);
    }

    private static bool Bool(JsonElement e, string name, out bool value)
    {
        value = false;
        if (!e.TryGetProperty(name, out var v) || v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
        value = v.GetBoolean();
        return true;
    }

    private static bool Str(JsonElement e, string name, out string value)
    {
        value = "";
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return false;
        value = v.GetString() ?? "";
        return true;
    }

    private static bool OptStr(JsonElement e, string name, out string? value)
    {
        value = null;
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (v.ValueKind != JsonValueKind.String) return false;
        value = v.GetString();
        return true;
    }
}
