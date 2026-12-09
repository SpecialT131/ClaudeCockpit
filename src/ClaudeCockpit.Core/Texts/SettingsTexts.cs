// SettingsTexts.cs – Meldungen des Menüs ⚙, wenn das Speichern einer Einstellung scheitert, je Sprache eine Klasse
// Stand: 2026-12-05
namespace ClaudeCockpit.Core.Texts;

/// <summary>Meldungen des Menüs ⚙ in der aktuellen Sprache.</summary>
public abstract class SettingsTexts
{
    private static readonly SettingsTexts De = new SettingsTextsDe();
    private static readonly SettingsTexts En = new SettingsTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static SettingsTexts Current => UiText.Pick(De, En);

    /// <summary>Farbschema nicht gespeichert.</summary>
    public abstract string ThemeNotSaved(string reason);

    /// <summary>Aussehen des Terminals (Farben, Fokus-Ansicht, Hinweis) nicht gespeichert.</summary>
    public abstract string TerminalLookNotSaved(string reason);

    /// <summary>„Artefakte im Cockpit anzeigen“ nicht gespeichert.</summary>
    public abstract string ArtifactsInAppNotSaved(string reason);

    /// <summary>„Aufgaben für Claude freigeben“ nicht gespeichert.</summary>
    public abstract string TasksMcpNotSaved(string reason);

    /// <summary>„Statistik für Claude freigeben“ nicht gespeichert.</summary>
    public abstract string StatsMcpNotSaved(string reason);

    /// <summary>„Hinweise zur Anleitung“ nicht gespeichert.</summary>
    public abstract string GuideNotSaved(string reason);

    /// <summary>Modus des Diktat-Knopfs nicht gespeichert.</summary>
    public abstract string VoiceButtonModeNotSaved(string reason);

    /// <summary>„Artefakte: Ganzes Projekt“ (Sortierung, Auf- und Zuklappen) nicht gespeichert.</summary>
    public abstract string ArtifactsProjectNotSaved(string reason);

    /// <summary>Wahl des Editors nicht gespeichert.</summary>
    public abstract string EditorChoiceNotSaved(string reason);

    /// <summary>Einstellungsdatei nicht angelegt.</summary>
    public abstract string ConfigNotCreated(string reason);
}
