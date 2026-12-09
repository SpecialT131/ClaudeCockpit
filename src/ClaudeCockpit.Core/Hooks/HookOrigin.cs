// HookOrigin.cs – Absender eines Hook-Ereignisses: Hauptsitzung des Cockpits (eigen) oder Hintergrund-Sitzung (fremd)
// Zweck: Seit Claude Code 2.1.31x erben Hintergrund-Sitzungen (Claudes Agentenansicht, /bg) die Sitzungsdatei des
//        Cockpits und schicken ihre Hooks an denselben HookServer. Jeder Hook bekommt deshalb einen Absender aus zwei
//        Merkmalen:
//        - Kopfzeile X-Cockpit-Job: Claude setzt ${CLAUDE_JOB_DIR} ein, in
//          einer Hintergrund-Sitzung der Pfad ~\.claude\jobs\<kurzkennung>, in der Hauptsitzung leer (gemessen, (b)).
//        - Prozess der TCP-Verbindung: die eingehängte Probe des HookServers; InOwnTree
//          true = Nachkomme des Claude-Prozesses der eigenen ConPTY, false = fremd, null = unbekannt.
// Stand: 2026-11-08
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Hooks;

/// <summary>Art des Absenders: <see cref="Own"/> = Hauptsitzung in der eigenen ConPTY, <see cref="Foreign"/> =
/// Hintergrund-Sitzung (oder eine andere Quelle mit dem Token).</summary>
public enum HookOriginKind
{
    Own,
    Foreign,
}

/// <summary>Ergebnis der Absenderprobe: Prozess der Verbindung (bei <c>SessionStart</c> der Elternprozess von curl) und ob
/// er zum Baum der eigenen ConPTY gehört; null = unbekannt.</summary>
public sealed record HookPeer(int? ProcessId, bool? InOwnTree)
{
    /// <summary>Probe fehlt, scheiterte oder fand die Verbindung nicht.</summary>
    public static HookPeer Unknown { get; } = new(null, null);
}

/// <summary>Was die Absenderprobe von einer Verbindung bekommt: Quellport des Clients, Port des HookServers und die Route
/// (Ereignisname aus dem Pfad, z. B. „SessionStart“).</summary>
public readonly record struct HookConnection(int ClientPort, int ServerPort, string Route);

/// <summary>Antwort der Absenderprobe: der Absender und selten eine Warnung fürs Protokoll (Dauer, Typ einer Ausnahme).
/// Die Probe schreibt sie nicht selbst: Der HookServer gibt sie erst nach der 200 an sein Ziel für Warnungen – zwischen
/// gelesenem Body und Antwort kommt nichts in eine Datei.</summary>
/// <param name="Peer">Ergebnis der Probe; null gilt als <see cref="HookPeer.Unknown"/>.</param>
/// <param name="Warning">Fertige Protokollzeile ohne Pfade und ohne Meldungstexte; null = keine.</param>
public readonly record struct HookProbeResult(HookPeer Peer, string? Warning = null);

/// <summary>Absender eines Hook-Ereignisses nach der Absenderregel (Kopf der Datei).</summary>
/// <param name="Kind">Eigen oder fremd.</param>
/// <param name="JobId">Kurzkennung der Hintergrund-Sitzung aus der Kopfzeile; null = keine oder ungültig.</param>
/// <param name="ProcessId">Prozess der Verbindung aus der Probe; null = unbekannt.</param>
/// <param name="Conflict">Kopfzeile und Prozess widersprechen sich (gilt als fremd; die App schreibt eine Warnung).</param>
public sealed partial record HookOrigin(HookOriginKind Kind, string? JobId, int? ProcessId, bool Conflict)
{
    /// <summary>Eigen ohne weitere Angaben: alte Form ohne Kopfzeile und ohne Probe.</summary>
    public static HookOrigin Own { get; } = new(HookOriginKind.Own, null, null, false);

    /// <summary>Hintergrund-Sitzung bzw. fremde Quelle.</summary>
    public bool IsForeign => Kind == HookOriginKind.Foreign;

    /// <summary>
    /// Absender aus der Kopfzeile <c>X-Cockpit-Job</c> (<paramref name="jobHeader"/> null = fehlt ganz, "" = leer) und
    /// dem Ergebnis der Probe; Tabelle im Kopf der Datei. <see cref="ProcessId"/> ist immer die des Peers.
    /// </summary>
    public static HookOrigin From(string? jobHeader, HookPeer peer)
    {
        ArgumentNullException.ThrowIfNull(peer);
        var pid = peer.ProcessId;
        if (jobHeader is null) return new HookOrigin(HookOriginKind.Own, null, pid, false);
        if (IsEmptyOrPlaceholder(jobHeader))
        {
            return peer.InOwnTree == false
                ? new HookOrigin(HookOriginKind.Foreign, null, pid, true)
                : new HookOrigin(HookOriginKind.Own, null, pid, false);
        }
        return new HookOrigin(HookOriginKind.Foreign, JobIdOf(jobHeader), pid, peer.InOwnTree == true);
    }

    /// <summary>Kurzkennung aus <c>CLAUDE_JOB_DIR</c>: letzter Teil des Pfads (Trenner „\“ und „/“, Trenner am Ende
    /// zählen nicht); null, wenn leer oder nicht nach <see cref="IsValidJobId"/>.</summary>
    public static string? JobIdOf(string? jobDir)
    {
        if (string.IsNullOrEmpty(jobDir)) return null;
        var trimmed = jobDir.TrimEnd('\\', '/');
        var last = trimmed[(trimmed.LastIndexOfAny(['\\', '/']) + 1)..];
        return IsValidJobId(last) ? last : null;
    }

    /// <summary>Gültige Kurzkennung: <c>^[0-9A-Za-z][0-9A-Za-z_-]{0,63}\z</c> (nur ASCII, beginnt nie mit „-“).</summary>
    public static bool IsValidJobId(string? id) => id is not null && JobIdPattern().IsMatch(id);

    /// <summary>Leer, nur Leerraum oder ein nicht eingesetzter Platzhalter: Wert beginnt mit <c>$</c> oder <c>{{</c>
    /// (ein „{{“ oder „$“ mitten im Pfad gehört zu einem echten Ordnernamen).</summary>
    private static bool IsEmptyOrPlaceholder(string value)
    {
        var v = value.Trim();
        return v.Length == 0 || v.StartsWith('$') || v.StartsWith("{{", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"^[0-9A-Za-z][0-9A-Za-z_-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex JobIdPattern();
}
