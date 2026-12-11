// SessionSwitchTexts.cs – Texte des Sitzungswechsels (Hinweise, Pausen, Titel, Standard-Prompt), je Sprache eine Klasse
// Stand: 2026-12-10
namespace ClaudeCockpit.Core.Texts;

/// <summary>Texte des Sitzungswechsels in der aktuellen Sprache.</summary>
public abstract class SessionSwitchTexts
{
    private static readonly SessionSwitchTexts De = new SessionSwitchTextsDe();
    private static readonly SessionSwitchTexts En = new SessionSwitchTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static SessionSwitchTexts Current => UiText.Pick(De, En);

    /// <summary>Folge-Prompt, wenn der Nutzer keinen eigenen eingestellt hat.</summary>
    public abstract string DefaultPrompt { get; }

    /// <summary>Titel des Sitzungswechsels (Hinweis, Toast).</summary>
    public abstract string Title { get; }

    /// <summary>Hinweis nach einem automatischen Wechsel.</summary>
    public abstract string Switched(int count, int max);

    /// <summary>Hinweis nach „Jetzt wechseln“ (ohne Zähler).</summary>
    public abstract string SwitchedNow { get; }

    /// <summary>Pause: Höchstzahl der Wechsel in Folge erreicht.</summary>
    public abstract string PausedMaxInRow(int count);

    /// <summary>Pause: die neue Sitzung ist schon wieder weit gefüllt (möglicher Kreislauf).</summary>
    public abstract string PausedLoop(int percent);

    /// <summary>Pause: ein Schritt blieb ohne Ergebnis.</summary>
    public abstract string PausedFailed(int step);

    /// <summary>Pause: der Nutzer hat den Wechsel abgebrochen.</summary>
    public abstract string PausedCancelled { get; }

    /// <summary>Pause: Eingabe des Nutzers im Terminal.</summary>
    public abstract string PausedInput { get; }
}
