// GitSnapshots.cs – unveränderliche Daten der Git-Anzeige
// Stand: 2026-10-25
namespace ClaudeCockpit.Core.Git;

/// <summary>Eine geänderte Datei aus <c>git status</c>.</summary>
public sealed record GitChange(
    string Path,               // absolut (Repo-Wurzel + Pfad aus porcelain)
    string RelPath,            // Anzeigepfad wie die Workfiles: relativ zum Arbeitsordner, außerhalb der volle Pfad; ohne Arbeitsordner relativ zur Repo-Wurzel
    string Kind,               // "modified" | "added" | "deleted" | "renamed" | "copied" | "typechange" | "untracked" | "conflict"
    string? OrigPath,          // bei renamed/copied; Anzeigepfad nach derselben Regel wie RelPath
    bool Staged, bool Unstaged,
    IReadOnlyList<string> Agents);           // Anzeigenamen aus den Workfiles; leer = „ohne Zuordnung“

public sealed record GitCommit(string Hash, string Subject);

/// <summary>Zustand des Repositorys im Arbeitsordner (Nachricht <c>git</c>).</summary>
public sealed record GitSnapshot(
    string State,              // "ok" | "off" (git.enabled false) | "no-git" | "too-old" | "no-repo" | "error"
    string? Hint,              // deutscher Satz bei too-old („git ≥ 2.45 nötig“), no-git, error; sonst null
    string? Branch,            // null bei abgetrenntem HEAD
    string? Head,              // kurzer Hash (7 Zeichen) aus branch.oid; null bei „(initial)“
    string? Upstream, int Ahead, int Behind,
    IReadOnlyList<GitChange> Changed,
    int ChangedTotal,          // Zahl aller geänderten Dateien; Changed hat höchstens GitStatusReader.MaxChanges
    IReadOnlyList<GitCommit> Commits,        // höchstens 3
    int Version,
    DateTimeOffset At);
