// ArtifactTranscriptReader.cs – liest Artefakt-Aufrufe aus Claudes Protokollen nach
// Zweck: Nach --continue/--resume erscheinen die Artefakte des Gesprächs aus der Zeit vor dem Start des Cockpits. Liest das
//        Hauptprotokoll und <Ordner der Hauptdatei>\<sitzung>\subagents\**\*.jsonl (nur lesend, FileShare.ReadWrite | Delete).
//        Jede Datei liest ArtifactFileScan.Scan ab 0.
//        Agentenkennung aus dem Dateinamen agent-<id>.jsonl. Abbruch über das Token liefert ein leeres Ergebnis, nie eine
//        Ausnahme. Läuft auf einem Hintergrund-Thread (ArtifactBackfillService); nichts hier schreibt ins Protokoll des Cockpits.
// Stand: 2026-12-03
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Ergebnis des Nachlesens: Aufrufe (ältere zuerst je Datei), Typen aus <c>quickstart</c> und Zahl der gelesenen Dateien.</summary>
public sealed record ArtifactReadResult(IReadOnlyList<BackfilledArtifactCall> Calls, IReadOnlyList<ArtifactTypeInfo> Types, int Files);

public static class ArtifactTranscriptReader
{
    private const string AgentPrefix = "agent-";

    private static readonly ArtifactReadResult Empty = new([], [], 0);

    // wie AgentTracker.IsSafeId: nur Buchstaben, Ziffern, „_“ und „-“ gehen in einen abgeleiteten Pfad
    private static readonly System.Text.RegularExpressions.Regex SafeSession =
        new(@"^[A-Za-z0-9_-]{1,128}\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Liest das Hauptprotokoll und die Agentenprotokolle seiner Sitzung. Wirft nie (Abbruch → leeres Ergebnis).</summary>
    public static ArtifactReadResult Read(string mainTranscriptPath, CancellationToken ct)
    {
        try
        {
            var calls = new List<BackfilledArtifactCall>();
            var types = new List<ArtifactTypeInfo>();
            var files = 0;
            if (ReadFile(mainTranscriptPath, false, null, calls, types, ct)) files++;
            if (ct.IsCancellationRequested) return Empty;
            foreach (var file in AgentFiles(mainTranscriptPath))
            {
                if (ct.IsCancellationRequested) return Empty;
                if (ReadFile(file, true, AgentIdOf(file), calls, types, ct)) files++;
            }
            return ct.IsCancellationRequested ? Empty : new ArtifactReadResult(calls, types, files);
        }
        catch
        {
            return Empty;
        }
    }

    private static IEnumerable<string> AgentFiles(string main)
    {
        try
        {
            var dir = Path.GetDirectoryName(main);
            var session = Path.GetFileNameWithoutExtension(main);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(session) || !SafeSession.IsMatch(session)) return [];
            // Pfadregel: abgeleitete Pfade aus Claudes Daten vor jedem Dateizugriff prüfen, Gesperrtes überspringen.
            if (UrlPolicy.CheckLocalPath(Path.Combine(dir, session, "subagents")) is not { } subagents) return [];
            if (!Directory.Exists(subagents)) return [];
            return Directory.EnumerateFiles(subagents, "*.jsonl", SearchOption.AllDirectories)
                .Select(f => UrlPolicy.CheckLocalPath(f))
                .OfType<string>()
                .Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch
        {
            return [];
        }
    }

    private static string? AgentIdOf(string file)
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        return stem.StartsWith(AgentPrefix, StringComparison.Ordinal) && stem.Length > AgentPrefix.Length ? stem[AgentPrefix.Length..] : stem;
    }

    /// <summary>true, wenn die Datei gelesen werden konnte.</summary>
    private static bool ReadFile(string path, bool isAgentTranscript, string? agentId, List<BackfilledArtifactCall> calls,
        List<ArtifactTypeInfo> types, CancellationToken ct)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
        }
        catch
        {
            return false;
        }
        using (stream)
        {
            var result = ArtifactFileScan.Scan(stream, 0, isAgentTranscript, agentId, ct);
            foreach (var r in result.Refs) calls.Add(new BackfilledArtifactCall(r.Call, r.At, r.SessionId, r.AgentId));
            types.AddRange(result.Types);
        }
        return true;
    }
}
