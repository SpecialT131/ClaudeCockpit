// McpStopSignal.cs – Signaldatei cockpit-mcp.stop: Setup und Deinstallation beenden laufende Server des Programmordners
// Stand: 2026-11-18
namespace ClaudeCockpit.Core.Mcp;

public static class McpStopSignal
{
    /// <summary>Name der Signaldatei neben cockpit-mcp.exe (auch in installer\ClaudeCockpit.iss).</summary>
    public const string FileName = "cockpit-mcp.stop";

    /// <summary>So lange gilt eine Signaldatei nach dem Schreiben.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);

    /// <summary>Spanne für grobe Zeitstempel: so weit vor dem Start bzw. nach jetzt zählt eine Datei noch.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(1);

    /// <summary>Ob die Signaldatei mit dem Schreibzeitpunkt <paramref name="lastWriteUtc"/> (null = keine Datei) den Server,
    /// der um <paramref name="startedUtc"/> startete, jetzt (<paramref name="nowUtc"/>) beenden soll (Kopf, „Regeln“).</summary>
    public static bool IsRequested(DateTime? lastWriteUtc, DateTime nowUtc, DateTime startedUtc)
    {
        if (lastWriteUtc is not { } written) return false;
        return written >= startedUtc - Slack
               && written <= nowUtc + Slack
               && nowUtc - written <= MaxAge;
    }
}
