// HookPeerRules.cs – Regeln der Absenderprobe ohne Windows: Besitzer einer Hook-Verbindung aus der TCP-Tabelle und
//                    Zugehörigkeit eines Prozesses zum Baum der eigenen ConPTY über die Elternkette
// Stand: 2026-11-10
using System.Net;

namespace ClaudeCockpit.Core.Hooks;

/// <summary>Eine Zeile der TCP-Tabelle (Verbindung mit Besitzer).</summary>
public sealed record TcpRow(IPAddress LocalAddress, int LocalPort, IPAddress RemoteAddress, int RemotePort, int ProcessId);

/// <summary>Knoten eines Prozesses: Eltern und eigene Startzeit (UTC-Ticks; null = unbekannt).</summary>
public sealed record ProcessNode(int ParentId, long? CreatedUtcTicks);

public static class HookPeerRules
{
    /// <summary>Höchstzahl der Schritte die Elternkette hinauf (Kopf der Datei).</summary>
    public const int MaxDepth = 4;

    /// <summary>Route der Eingabe der Statuszeile (<c>POST /statusline</c>).</summary>
    public const string StatusLineRoute = "statusline";

    /// <summary>Höchstzahl der Schritte für <see cref="StatusLineRoute"/>.</summary>
    public const int StatusLineMaxDepth = 6;

    /// <summary>Routen der Hooks, die curl.exe schickt (<see cref="HookSettingsBuilder.CurlEvents"/>): Absender ist dort der
    /// Elternprozess. Seit Nutzung und Kontext auch <c>InstructionsLoaded</c>.</summary>
    public static readonly IReadOnlySet<string> CurlRoutes = new HashSet<string>(StringComparer.Ordinal)
    {
        "SessionStart", "InstructionsLoaded",
    };

    /// <summary>
    /// Ergebnis der Absenderprobe für <paramref name="connection"/> (Regeln im Kopf der Datei, „Resolve“).
    /// <paramref name="rootPid"/> ≤ 0 = keine Wurzel; <paramref name="readParents"/> liefert Nummer → Elternnummer
    /// (höchstens ein Aufruf; leer = Lesen gescheitert), <paramref name="createdUtcTicks"/> die Startzeit eines Prozesses
    /// (null = unbekannt).
    /// </summary>
    public static HookPeer Resolve(IReadOnlyList<TcpRow> rows, HookConnection connection, int rootPid,
                                   Func<IReadOnlyDictionary<int, int>> readParents, Func<int, long?> createdUtcTicks)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(readParents);
        ArgumentNullException.ThrowIfNull(createdUtcTicks);
        if (FindOwner(rows, connection.ClientPort, connection.ServerPort) is not { } owner) return HookPeer.Unknown;
        if (rootPid > 0 && owner == rootPid) return new HookPeer(rootPid, true);

        IReadOnlyDictionary<int, int>? parents = null;
        var sender = owner;
        if (connection.Route is not null && CurlRoutes.Contains(connection.Route))
        {
            parents = readParents();
            if (parents.TryGetValue(owner, out var curlParent) && curlParent > 0 && curlParent != owner &&
                !IsYounger(curlParent, owner, createdUtcTicks))
            {
                sender = curlParent;
            }
        }
        if (rootPid <= 0) return new HookPeer(sender, null);

        parents ??= readParents();
        var depth = connection.Route == StatusLineRoute ? StatusLineMaxDepth : MaxDepth;
        return new HookPeer(sender, IsInTree(owner, rootPid, parents, createdUtcTicks, depth));
    }

    /// <summary>Prozess, dem die Client-Seite der Verbindung <paramref name="clientPort"/> → <paramref name="serverPort"/>
    /// gehört; null = keine passende Zeile.</summary>
    public static int? FindOwner(IReadOnlyList<TcpRow> rows, int clientPort, int serverPort)
    {
        ArgumentNullException.ThrowIfNull(rows);
        foreach (var row in rows)
        {
            if (row.ProcessId > 0 && row.LocalPort == clientPort && row.RemotePort == serverPort &&
                IPAddress.IsLoopback(row.LocalAddress))
            {
                return row.ProcessId;
            }
        }
        return null;
    }

    /// <summary>
    /// <see cref="IsInTree(int, int, Func{int, ProcessNode?}, int)"/> über eine Prozessliste (Nummer → Elternnummer) und
    /// Startzeiten: Start = Wurzel → true; leere Liste (Lesen gescheitert) → null; die Wurzel liefert ihre Startzeit auch,
    /// wenn sie nicht in der Liste steht (Kopf der Datei).
    /// </summary>
    public static bool? IsInTree(int startPid, int rootPid, IReadOnlyDictionary<int, int> parents, Func<int, long?> createdUtcTicks,
                                 int maxDepth = MaxDepth)
    {
        ArgumentNullException.ThrowIfNull(parents);
        ArgumentNullException.ThrowIfNull(createdUtcTicks);
        if (rootPid <= 0) return null;
        if (startPid == rootPid) return true;
        if (parents.Count == 0) return null;
        // Für die Wurzel zählt nur ihre Startzeit (IsInTree fragt nach ihren Eltern nie); ParentId 0 bleibt ungelesen.
        return IsInTree(startPid, rootPid, pid =>
            parents.TryGetValue(pid, out var parent) ? new ProcessNode(parent, createdUtcTicks(pid))
            : pid == rootPid ? new ProcessNode(0, createdUtcTicks(pid))
            : null, maxDepth);
    }

    /// <summary>
    /// Gehört <paramref name="startPid"/> zum Baum von <paramref name="rootPid"/> (die Wurzel selbst eingeschlossen)?
    /// <paramref name="node"/> liefert Eltern und Startzeit eines Prozesses (null = unbekannt). null = keine Wurzel
    /// (<paramref name="rootPid"/> ≤ 0); Regeln im Kopf der Datei.
    /// </summary>
    public static bool? IsInTree(int startPid, int rootPid, Func<int, ProcessNode?> node, int maxDepth = MaxDepth)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (rootPid <= 0) return null;
        var current = startPid;
        for (var step = 0; step < maxDepth; step++)
        {
            if (current == rootPid) return true;
            if (node(current) is not { } n) return false;
            var parent = n.ParentId;
            if (parent <= 0 || parent == current) return false;
            var pn = node(parent);
            // Nummer neu vergeben (auch die der Wurzel): Ein Elternprozess, der nach dem Kind gestartet ist, ist nicht
            // sein Elternprozess – der echte ist schon beendet.
            if (n.CreatedUtcTicks is { } childStart && pn?.CreatedUtcTicks is { } parentStart && parentStart > childStart)
                return false;
            if (parent == rootPid) return true;
            if (pn is null) return false;
            current = parent;
        }
        return false;
    }

    /// <summary>Ist <paramref name="parent"/> nach <paramref name="child"/> gestartet (beide Startzeiten bekannt)?</summary>
    private static bool IsYounger(int parent, int child, Func<int, long?> createdUtcTicks) =>
        createdUtcTicks(parent) is { } parentStart && createdUtcTicks(child) is { } childStart && parentStart > childStart;
}
