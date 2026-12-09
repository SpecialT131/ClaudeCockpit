// StatsMcpContext.cs – Umgebung der Werkzeuge von „cockpit-statistik“: Datei, Ordner der Sitzung, Uhr, Zone, Stand, Bericht, Protokoll
// Stand: 2026-12-02
using ClaudeCockpit.Core.Stats;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Umgebung der Werkzeuge des Statistik-Servers (Regeln im Kopf der Datei).</summary>
public sealed record StatsMcpContext(
    string DatabasePath,
    string SessionFolder,
    TimeProvider Clock,
    TimeZoneInfo Zone,
    Func<CancellationToken, Task<StatsFreshness>> EnsureFresh,
    Func<StatsStand?> ReadStand,
    Func<StatsHintReport?> ReadReport,
    Action<string> Log);
