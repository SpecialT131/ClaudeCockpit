// ProbeContext.cs – Arbeitsordner, Lauf-Schalter und Mutex des Ersatzes tmux.exe
// Stand: 2026-11-15
using System.Security.Cryptography;
using System.Text;

namespace TmuxProbe;

/// <summary>Verhalten des Ersatzes je Lauf (Kopf der Datei).</summary>
internal enum ProbeMode
{
    LogOnly,
    Start,
    NotReady,
}

internal sealed class ProbeContext
{
    private ProbeContext(string root, string binDir)
    {
        Root = root;
        BinDir = binDir;
    }

    /// <summary>Wurzel der Messung (Ordner über bin), ohne abschließenden Backslash.</summary>
    internal string Root { get; }

    /// <summary>Ordner von tmux.exe.</summary>
    internal string BinDir { get; }

    internal string StatePath => Path.Combine(Root, "state.json");
    internal string ModePath => Path.Combine(Root, "mode.txt");
    internal string LogDir => Path.Combine(Root, "log");
    internal string CallLogPath => Path.Combine(LogDir, "aufrufe.jsonl");

    internal string MutexName
        => @"Local\ClaudeCockpit-E1-TmuxProbe-" +
           Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Root.ToUpperInvariant())))[..16];

    /// <summary>Kontext aus dem Ort von tmux.exe; null mit <paramref name="reason"/>, wenn er nicht im Prüfordner liegt.</summary>
    internal static ProbeContext? TryCreate(out string reason)
    {
        reason = "";
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
        {
            reason = "Ort der exe unbekannt.";
            return null;
        }
        var bin = Path.GetDirectoryName(Path.GetFullPath(exe));
        if (bin is null || !string.Equals(Path.GetFileName(bin), "bin", StringComparison.OrdinalIgnoreCase))
        {
            reason = "läuft nur als ‹wurzel›\\bin\\tmux.exe unter %TEMP%\\Cockpit Prüfung\\e1.";
            return null;
        }
        var root = Path.GetFullPath(Path.Combine(bin, "..")).TrimEnd('\\');
        if (!IsUnder(root, ScratchRoots(Path.Combine("Cockpit Prüfung", "e1"))))
        {
            reason = "läuft nur unter %TEMP%\\Cockpit Prüfung\\e1 (Prüfordner der Messung).";
            return null;
        }
        return new ProbeContext(root, bin.TrimEnd('\\'));
    }

    /// <summary>Lauf-Schalter aus mode.txt; <paramref name="raw"/> = Inhalt der ersten nicht leeren Zeile oder
    /// „(keine Datei)“.</summary>
    internal ProbeMode ReadMode(out string raw)
    {
        raw = "(keine Datei)";
        try
        {
            if (!File.Exists(ModePath)) return ProbeMode.LogOnly;
            raw = File.ReadLines(ModePath).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "(leer)";
        }
        catch (IOException)
        {
            raw = "(nicht lesbar)";
            return ProbeMode.LogOnly;
        }
        return raw.ToUpperInvariant() switch
        {
            "B" => ProbeMode.Start,
            "C1" => ProbeMode.NotReady,
            _ => ProbeMode.LogOnly,
        };
    }

    /// <summary>Kurzname des Laufs für das Protokoll.</summary>
    internal static string ModeName(ProbeMode mode) => mode switch
    {
        ProbeMode.Start => "B",
        ProbeMode.NotReady => "C1",
        _ => "A",
    };

    /// <summary>Kandidaten für ‹temp›\‹sub›, vollständig und ohne abschließenden Backslash.</summary>
    internal static IReadOnlyList<string> ScratchRoots(string sub)
    {
        var temps = new List<string?>
        {
            Path.GetTempPath(),
            Environment.GetEnvironmentVariable("TEMP"),
            Environment.GetEnvironmentVariable("TMP"),
        };
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (!string.IsNullOrEmpty(local)) temps.Add(Path.Combine(local, "Temp"));
        var roots = new List<string>();
        foreach (var t in temps)
        {
            if (string.IsNullOrWhiteSpace(t) || !Path.IsPathFullyQualified(t)) continue;
            var full = Path.GetFullPath(Path.Combine(t, sub)).TrimEnd('\\');
            if (!roots.Contains(full, StringComparer.OrdinalIgnoreCase)) roots.Add(full);
        }
        return roots;
    }

    /// <summary>Ist <paramref name="path"/> gleich einer der <paramref name="roots"/> oder liegt darunter?</summary>
    internal static bool IsUnder(string path, IReadOnlyList<string> roots)
    {
        var full = Path.GetFullPath(path).TrimEnd('\\');
        return roots.Any(r => full.Equals(r, StringComparison.OrdinalIgnoreCase) ||
                              full.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase));
    }
}
