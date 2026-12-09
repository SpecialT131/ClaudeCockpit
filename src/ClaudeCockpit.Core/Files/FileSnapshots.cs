// FileSnapshots.cs – unveränderliche Daten der Workfiles, der Änderungen je Datei, der Ordnersuche und der Vorschau
// Stand: 2026-10-25
using ClaudeCockpit.Core.Agents;

namespace ClaudeCockpit.Core.Files;

/// <summary>Zugriffe eines Agenten (oder der Hauptsitzung) auf eine Datei.</summary>
public sealed record WorkFileTouch(
    string AgentId,            // "main" = Hauptsitzung, sonst Hook-agent_id ohne "agent-"
    string Name,               // Anzeigename beim Snapshot ("Hauptsitzung" bzw. AgentSummary.Name)
    string Kind,               // "created" | "modified" | "staged" | "read"
    DateTimeOffset First,
    DateTimeOffset Last,
    int Count,                 // Zugriffe dieses Agenten (je tool_use_id einmal)
    int Added, int Removed,    // Summe aus den Patches dieses Agenten; read: 0
    int Line,                  // Zeile zum Öffnen, 1-basiert: created → 1; modified/staged → erste geänderte Zeile des ersten Abschnitts
                               // des letzten Patches; read → offset bzw. 1
    string? SessionId,
    bool CurrentSession);

/// <summary>Eine Datei der Workfiles mit allen Zugriffen.</summary>
public sealed record WorkFileEntry(
    string Path,               // nach UrlPolicy.CheckLocalPath normalisiert; Schlüssel nach SessionPaths.PathComparer (nur A–Z gefaltet)
    string? RelPath,           // relativ zum Arbeitsordner (SessionPaths.Relative), sonst null → Anzeige voller Pfad
    string Kind,               // stärkste Art über alle Touches: created > modified > staged > read
    DateTimeOffset First,
    DateTimeOffset Last,
    DateTimeOffset? LastChanged,   // letzte Änderung (nicht read) – Reihenfolge „Zuletzt geändert“
    int Count, int Added, int Removed,
    int Line,                  // Line des letzten ändernden Touches, sonst des letzten read
    bool HasChanges,           // es gibt gespeicherte Patches → „Änderungen“ verfügbar
    bool CurrentSession,       // ein Touch in der aktuellen Hauptsitzung (sonst „Frühere Sitzung“)
    IReadOnlyList<WorkFileTouch> Touches);   // je Agent, nach Last absteigend

/// <summary>Workfiles der Sitzung.</summary>
public sealed record WorkFileSnapshot(
    string? Root,              // Arbeitsordner der Sitzung
    IReadOnlyList<WorkFileEntry> Files,      // nach (LastChanged ?? Last) absteigend; ohne read bei workfiles.trackReads = false
    int Version,
    DateTimeOffset At);

/// <summary>Ein Patch einer Datei.</summary>
public sealed record FileChange(
    string AgentId, string Name,
    string Kind,               // "created" | "modified" | "staged"
    DateTimeOffset At,
    int Added, int Removed, int Line,
    IReadOnlyList<DiffLine> Diff);           // DiffBuilder.FromPatch; Write create ohne Patch: FromContent; Grenzen von DiffBuilder

/// <summary>Alle gespeicherten Patches einer Datei aus der Sitzung, neueste zuerst.</summary>
public sealed record FileChanges(string Path, IReadOnlyList<FileChange> Changes, bool Truncated);

/// <summary>Treffer in einer Zeile; Snippet ≤ TextSearch.MaxSnippetChars, MatchStart im Snippet.</summary>
public sealed record LineHit(int Line, string Snippet, int MatchStart, int MatchLength);

/// <summary>Treffer der Ordnersuche in einer Datei. Namenstreffer: Hits leer, NameRank 1 oder 2;
/// Inhaltstreffer: NameRank 0.</summary>
public sealed record SearchFileHit(string Path, string RelPath, bool InSession, int NameRank, int HitCount, IReadOnlyList<LineHit> Hits);

/// <summary>Teilergebnis der Ordnersuche (Nachricht <c>search-results</c>, flach).</summary>
public sealed record SearchBatch(
    int Id,                    // Kennung der Anfrage (search.id)
    IReadOnlyList<SearchFileHit> Names,      // neue Namenstreffer seit dem letzten Batch
    IReadOnlyList<SearchFileHit> Content,    // neue Inhaltstreffer seit dem letzten Batch
    bool Done, bool Truncated,               // Truncated: Grenze erreicht → „weitere …“
    int Scanned,                             // durchsuchte Dateien bisher
    string? Error);                          // deutscher Satz, z. B. „Arbeitsordner nicht lesbar.“

/// <summary>Inhalt einer Vorschau (Nachricht <c>preview</c>).</summary>
public sealed record PreviewText(
    string? Text,              // null bei Binary oder Fehler
    bool Binary,
    bool Truncated,            // nur der letzte Teil (über PreviewFile.MaxBytes)
    long TotalBytes,
    int FirstLine,             // Zeilennummer der ersten gezeigten Zeile (1 ohne Kürzung)
    string? Encoding);         // "utf-8" | "utf-8-bom" | "utf-16le" | "utf-16be"
