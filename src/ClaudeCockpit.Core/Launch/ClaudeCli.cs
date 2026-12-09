// ClaudeCli.cs – feste Aufrufe des Claude-CLI beim Schließen (claude agents --json, claude stop) und das Lesen der Liste
// Stand: 2026-11-30
using System.Globalization;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Launch;

/// <summary>Die festen Argumentlisten und Grenzen der Aufrufe des Claude-CLI (Kopf).</summary>
public static class ClaudeCliArgs
{
    /// <summary><c>claude agents --json</c>: laufende Sitzungen als JSON-Array.</summary>
    public static IReadOnlyList<string> AgentsJson { get; } = ["agents", "--json"];

    /// <summary>Zeitlimit von <see cref="AgentsJson"/> bei der Rückfrage beim Schließen.</summary>
    public static readonly TimeSpan AgentsTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Zeitlimit von <see cref="AgentsJson"/> in der Zentrale.</summary>
    public static readonly TimeSpan CentralAgentsTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Zeitlimit je <c>claude stop</c>.</summary>
    public static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Höchstens so viel stdout (Bytes); darüber beendet der Läufer den Prozessbaum.</summary>
    public const int MaxOutputBytes = 1024 * 1024;

    /// <summary><c>claude --version</c> für die Voraussetzungen der Startseite.</summary>
    public static IReadOnlyList<string> Version { get; } = Array.AsReadOnly<string>(["--version"]);

    /// <summary>Zeitlimit von <see cref="Version"/>.</summary>
    public static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Höchstlänge der Zeile aus <see cref="VersionLine"/> (mit „…“).</summary>
    public const int MaxVersionLine = 80;

    /// <summary>Die erste nicht leere Zeile der Ausgabe von <c>claude --version</c> (z. B. „2.1.319 (Claude Code)“), ohne
    /// Byte-Order-Mark und Steuerzeichen, Leerraum geglättet, auf <see cref="MaxVersionLine"/> gekürzt; keine → null.
    /// Wirft nie.</summary>
    public static string? VersionLine(string? stdout)
    {
        if (string.IsNullOrEmpty(stdout)) return null;
        foreach (var raw in stdout.Split('\n'))
        {
            var line = TextUtil.CleanLine(raw.TrimStart((char)0xFEFF), MaxVersionLine);
            if (line.Length > 0) return line;
        }
        return null;
    }

    /// <summary><c>claude stop ‹jobId›</c>; wirft <see cref="ArgumentException"/>, wenn <paramref name="jobId"/> keine gültige
    /// Kurzkennung ist (<see cref="HookOrigin.IsValidJobId"/>; sonst könnte ein Wert mit „-“ als Option gelten).</summary>
    public static IReadOnlyList<string> Stop(string jobId)
    {
        if (!HookOrigin.IsValidJobId(jobId))
            throw new ArgumentException("Keine gültige Kurzkennung einer Hintergrund-Sitzung.", nameof(jobId));
        return ["stop", jobId];
    }
}

/// <summary>Ein Eintrag aus <c>claude agents --json</c>: <c>Id</c> = Kurzkennung (nur Hintergrund-Sitzungen), <c>Kind</c>
/// <c>interactive</c> oder <c>background</c>, <c>State</c> bei Hintergrund-Sitzungen (<c>working</c>, <c>blocked</c>,
/// <c>done</c>, <c>failed</c>, <c>stopped</c>), <c>Pid</c>, solange der Prozess lebt. Seit der Zentrale dazu
/// <c>Cwd</c> (Arbeitsordner), <c>Status</c> (<c>busy</c>, <c>waiting</c>, <c>idle</c>, solange der Prozess lebt),
/// <c>WaitingFor</c> (bei <c>waiting</c>, etwa <c>permission prompt</c>, <c>input needed</c>), <c>StartedAt</c> und
/// <c>Name</c> (Doku agent-view). Fehlt ein Feld, ist es null; unbekannte Werte bleiben stehen. <c>Gone</c>: lässt sich nicht
/// mehr öffnen (setzt nur <see cref="ClaudeCockpit.Core.Central.CentralGoneSessions"/>, nie der Parser).</summary>
public sealed record ClaudeAgentEntry(string? Id, string? SessionId, string? Kind, string? State, int? Pid,
    string? Cwd = null, string? Status = null, string? WaitingFor = null, DateTimeOffset? StartedAt = null, string? Name = null,
    bool Gone = false);

/// <summary>Zerlegt die Ausgabe von <c>claude agents --json</c> (Kopf).</summary>
public static class ClaudeAgentsList
{
    /// <summary>Die Einträge in der Reihenfolge der Ausgabe; null, wenn die Ausgabe kein JSON-Array von Objekten ist oder
    /// mehr als <see cref="ClaudeCliArgs.MaxOutputBytes"/> hat. Wirft nie.</summary>
    public static IReadOnlyList<ClaudeAgentEntry>? Parse(string? stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout)) return null;
        if (stdout.Length > ClaudeCliArgs.MaxOutputBytes || Encoding.UTF8.GetByteCount(stdout) > ClaudeCliArgs.MaxOutputBytes)
            return null;
        var text = stdout[0] == '﻿' ? stdout[1..] : stdout;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array) return null;
            var entries = new List<ClaudeAgentEntry>(root.GetArrayLength());
            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) return null;
                entries.Add(new ClaudeAgentEntry(Text(item, "id"), Text(item, "sessionId"), Text(item, "kind"),
                                                 Text(item, "state"), Pid(item), Cwd: Text(item, "cwd"),
                                                 Status: Text(item, "status"), WaitingFor: Text(item, "waitingFor"),
                                                 StartedAt: StartedAt(item), Name: DisplayText(item, "name")));
            }
            return entries.AsReadOnly();
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Text eines Feldes streng (kein einsames Ersatzzeichen), nicht leer; sonst null.</summary>
    private static string? Text(JsonElement item, string name) =>
        item.TryGet(name, out var v) && v.TryGetString(out var s) && s.Length > 0 ? s : null;

    /// <summary><c>pid</c> als ganze JSON-Zahl von 1 bis <see cref="int.MaxValue"/>; sonst null.</summary>
    private static int? Pid(JsonElement item) =>
        item.TryGet("pid", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var pid) && pid >= 1 ? pid : null;

    /// <summary>Anzeigetext eines Feldes (ersetzend: einsame Ersatzzeichen → U+FFFD); kein Text oder nur Leerraum → null.</summary>
    private static string? DisplayText(JsonElement item, string name) =>
        item.TryGet(name, out var v) && v.GetStringOrReplacement() is { } s && !string.IsNullOrWhiteSpace(s) ? s : null;

    // Größter Wert für DateTimeOffset.FromUnixTimeMilliseconds (9999-12-31T23:59:59.999Z).
    private const long MaxUnixMs = 253_402_300_799_999;

    /// <summary><c>startedAt</c>: ganze Zahl in Unix-Millisekunden (Doku agent-view; ≥ 1) oder ein Datum als Text (ISO 8601,
    /// ohne Versatz UTC; Annahme); sonst null.</summary>
    private static DateTimeOffset? StartedAt(JsonElement item)
    {
        if (!item.TryGet("startedAt", out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number)
            return v.TryGetInt64(out var ms) && ms >= 1 && ms <= MaxUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
        return v.TryGetString(out var text)
               && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                                          DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces, out var at)
            ? at
            : null;
    }
}
