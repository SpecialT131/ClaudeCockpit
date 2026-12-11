// SessionSwitchProject.cs – ein Eintrag von sessionSwitch.projects: Einstellungen der Wechsel-Automatik je Arbeitsordner
// Zweck: Form eines Eintrags. Path ist der Arbeitsordner des Cockpits; Auto schaltet die
//        Automatik ein, Routine die Übergabe-Routine des Cockpits (wirkt ab dem nächsten Start), OwnRoutine meldet eine
//        eigene Routine des Nutzers, die den Bericht nach /clear lädt; Folder ist der Berichtsordner oder null (Standard).
//        Ob der Pfad gültig ist, prüft erst die Nutzung; der Lader prüft nur die Form (ConfigStore).
// Stand: 2026-12-10
namespace ClaudeCockpit.Core.Config;

/// <summary>Ein Projekt der Wechsel-Automatik (<c>sessionSwitch.projects</c>); <see cref="Folder"/> = <c>null</c>: Standardordner.</summary>
public sealed record SessionSwitchProject(string Path, bool Auto, bool Routine, bool OwnRoutine, string? Folder);
