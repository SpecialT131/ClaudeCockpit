// SettingsTexts.De.cs – deutsche Meldungen des Menüs ⚙ (wörtlich aus HostTexts)
// Stand: 2026-12-05
namespace ClaudeCockpit.Core.Texts;

internal sealed class SettingsTextsDe : SettingsTexts
{
    public override string ThemeNotSaved(string reason) => $"Das Farbschema wurde nicht gespeichert ({reason}).";

    public override string TerminalLookNotSaved(string reason) => $"Das Aussehen des Terminals ließ sich nicht speichern ({reason}).";

    public override string ArtifactsInAppNotSaved(string reason) =>
        $"Die Einstellung „Artefakte im Cockpit anzeigen“ wurde nicht gespeichert ({reason}).";

    public override string TasksMcpNotSaved(string reason) =>
        $"Die Einstellung „Aufgaben für Claude freigeben“ wurde nicht gespeichert ({reason}).";

    public override string StatsMcpNotSaved(string reason) =>
        $"Die Einstellung „Statistik für Claude freigeben“ wurde nicht gespeichert ({reason}).";

    public override string GuideNotSaved(string reason) =>
        $"Die Einstellung „Hinweise zur Anleitung“ wurde nicht gespeichert ({reason}).";

    public override string VoiceButtonModeNotSaved(string reason) => $"Der Modus des Diktat-Knopfs ließ sich nicht speichern ({reason}).";

    public override string ArtifactsProjectNotSaved(string reason) =>
        $"Die Einstellung „Artefakte: Ganzes Projekt“ wurde nicht gespeichert ({reason}).";

    public override string EditorChoiceNotSaved(string reason) => $"Die Wahl des Editors wurde nicht gespeichert ({reason}).";

    public override string ConfigNotCreated(string reason) => $"Die Einstellungsdatei wurde nicht angelegt ({reason}).";
}
