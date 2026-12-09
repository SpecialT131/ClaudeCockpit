// BadgeTexts.cs – Texte des Abzeichens der Taskleiste (Bildschirmleser), je Sprache eine Klasse
// Stand: 2026-12-07
namespace ClaudeCockpit.Core.Texts;

/// <summary>Texte des Abzeichens der Taskleiste in der aktuellen Sprache.</summary>
public abstract class BadgeTexts
{
    private static readonly BadgeTexts De = new BadgeTextsDe();
    private static readonly BadgeTexts En = new BadgeTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static BadgeTexts Current => UiText.Pick(De, En);

    /// <summary>Hauptsitzung ruht.</summary>
    public abstract string Idle { get; }

    /// <summary>Hauptsitzung wartet auf den Nutzer.</summary>
    public abstract string Waiting { get; }

    /// <summary>Hauptsitzung arbeitet; mit <paramref name="agents"/> laufenden Agenten (0 = ohne Zusatz, genaue Zahl).</summary>
    public abstract string Working(int agents);

    /// <summary>Abzeichen der Zentrale: Beschreibung mit der genauen Zahl der wartenden Sitzungen (ab 1).</summary>
    public abstract string CentralWaiting(int count);
}
