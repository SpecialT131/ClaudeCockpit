// UpdateHelperStatusReader.cs – Statusdateien der Cockpits für das Hilfsprogramm lesen, ohne Reflection
// Stand: 2026-12-17
using System.Text.Json;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Update;

/// <summary>Ein lebendes Fenster aus einer Statusdatei: Nummer, Startzeit (ms), Fensterhandle (0 = keins), Art Zentrale?</summary>
public readonly record struct UpdateHelperWindow(int Pid, long Started, long Hwnd, bool Central);

public static class UpdateHelperStatusReader
{
    /// <summary>Alle lebenden, wohlgeformten Einträge im Ordner; wirft nie.</summary>
    public static IReadOnlyList<UpdateHelperWindow> ReadLiving(string folder, Func<int, long, bool> isAlive)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(isAlive);
        var result = new List<UpdateHelperWindow>();
        string[] files;
        try
        {
            files = Directory.GetFiles(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return result;
        }
        foreach (var path in files)
        {
            try
            {
                if (!CockpitStatusPaths.TryParseFileName(Path.GetFileName(path), out var pid, out var started)) continue;
                if (!isAlive(pid, started)) continue;
                if (CockpitStatusStore.ReadSmallFile(path) is not { } raw) continue;
                if (Parse(raw, pid, started) is { } w) result.Add(w);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // eine Datei, die nicht zu lesen ist, zählt nicht
            }
        }
        result.Sort(static (a, b) => a.Started != b.Started ? a.Started.CompareTo(b.Started) : a.Pid.CompareTo(b.Pid));
        return result;
    }

    private static UpdateHelperWindow? Parse(byte[] raw, int pid, long started)
    {
        try
        {
            using var doc = JsonDocument.Parse(CockpitStatusStore.WithoutBom(raw).ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String) return null;
            if (!root.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.String) return null;
            if (!root.TryGetProperty("pid", out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out var filePid)
                || filePid != pid) return null;
            if (!root.TryGetProperty("started", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt64(out var fileStarted)
                || fileStarted != started) return null;
            long hwnd = 0;
            if (root.TryGetProperty("hwnd", out var h))
            {
                if (h.ValueKind != JsonValueKind.Number || !h.TryGetInt64(out hwnd)) return null;
                if (hwnd < 0) hwnd = 0;
            }
            return new UpdateHelperWindow(pid, started, hwnd, kind.ValueEquals(CockpitStatusKinds.Central));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            return null;
        }
    }
}
