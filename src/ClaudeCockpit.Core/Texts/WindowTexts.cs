// WindowTexts.cs – die Wörter der Fenstertitel und des Zählers „wartet“, je Sprache eine Klasse
// Stand: 2026-12-05
namespace ClaudeCockpit.Core.Texts;

/// <summary>Wörter der Fenstertitel in der aktuellen Sprache.</summary>
public abstract class WindowTexts
{
    private static readonly WindowTexts De = new WindowTextsDe();
    private static readonly WindowTexts En = new WindowTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static WindowTexts Current => UiText.Pick(De, En);

    /// <summary>Art des Agentenfensters.</summary>
    public abstract string Agents { get; }

    /// <summary>Art des Vorschaufensters.</summary>
    public abstract string Preview { get; }

    /// <summary>Art des Nutzungsfensters.</summary>
    public abstract string Usage { get; }

    /// <summary>Art des Archivfensters.</summary>
    public abstract string Archive { get; }

    /// <summary>Art des Fensters „Aufgaben“.</summary>
    public abstract string Tasks { get; }

    /// <summary>Name der Zentrale im Fenstertitel.</summary>
    public abstract string Hub { get; }

    /// <summary>Zähler der Wartenden im Titel des Cockpits („1 wartet“, „2 warten“ bzw. „1 waiting“, „2 waiting“).</summary>
    public abstract string WaitingCount(int count);

    /// <summary>Ersatztitel eines Reiters der Anzeige claude.ai ohne Titel („Artefakt ‹id›“).</summary>
    public abstract string ArtifactTab(string shortId);
}
