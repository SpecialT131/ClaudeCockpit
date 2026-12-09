// ArchiveProject.cs – ein Eintrag von archive.projects: Projektordner und sein eigener Ablageort
// Zweck: Das Agenten-Archiv kopiert Claudes Protokolle eines Projekts (Path) in einen selbst gewählten Ordner (Folder).
//        Hier steht nur die Form; ob die Pfade gültig sind, prüft erst ArchiveLocations.
// Stand: 2026-11-05
namespace ClaudeCockpit.Core.Config;

/// <summary>Projektordner (<see cref="Path"/>) und sein Ablageort (<see cref="Folder"/>), beide nicht leer.</summary>
public sealed record ArchiveProject(string Path, string Folder);
