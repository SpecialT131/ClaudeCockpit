// UpdateTexts.cs – Texte der Benachrichtigung über ein Update (Toast), je Sprache eine Klasse
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Texts;

/// <summary>Texte der Update-Benachrichtigung in der aktuellen Sprache.</summary>
public abstract class UpdateTexts
{
    private static readonly UpdateTexts De = new UpdateTextsDe();
    private static readonly UpdateTexts En = new UpdateTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static UpdateTexts Current => UiText.Pick(De, En);

    /// <summary>Titel des Toasts „Update bereit“.</summary>
    public abstract string ReadyTitle(string version);

    /// <summary>Text des Toasts „Update bereit“.</summary>
    public abstract string ReadyBody { get; }

    /// <summary>Titel des Toasts „Update nicht vertrauenswürdig“.</summary>
    public abstract string UntrustedTitle(string version);

    /// <summary>Text des Toasts „Update nicht vertrauenswürdig“.</summary>
    public abstract string UntrustedBody { get; }

    /// <summary>Banner, wenn „Automatisch nach Updates suchen“ nicht gespeichert werden konnte.</summary>
    public abstract string AutoCheckNotSaved(string reason);

    // ---- Hilfsprogramm cockpit-update.exe. Der Helfer zeigt immer Deutsch (bekannte Grenze). ----

    /// <summary>Titel der Benachrichtigung während der Installation.</summary>
    public abstract string InstallingTitle { get; }

    /// <summary>Text dieser Benachrichtigung.</summary>
    public abstract string InstallingBody { get; }

    /// <summary>Titel der Benachrichtigung „installiert“.</summary>
    public abstract string InstalledTitle(string version);

    /// <summary>Text dieser Benachrichtigung (der Link „Was ist neu“ kommt von der Seite).</summary>
    public abstract string InstalledBody { get; }

    /// <summary>Titel der Benachrichtigung „fehlgeschlagen“ (der Grund steht im Text).</summary>
    public abstract string FailedTitle(string version);

    /// <summary>Grund eines Fehlschlags; <paramref name="detail"/> ist nur bei <c>WindowsDidNotClose</c> ein Ordnername. <c>None</c> hat keinen eigenen Text und gilt als unbekannt.</summary>
    public abstract string Reason(ClaudeCockpit.Core.Update.UpdateInstallReason reason, string? detail);

    /// <summary>Titel der Benachrichtigung eines Starts während der Installation.</summary>
    public abstract string StartDivertedTitle { get; }

    /// <summary>Text dieser Benachrichtigung.</summary>
    public abstract string StartDivertedBody { get; }

    /// <summary>MessageBox des Helfers nach einem Fehlschlag, wenn er kein Fenster öffnen konnte.</summary>
    public abstract string NothingStarted(string reason, string logPath);

    /// <summary>MessageBox des Helfers nach einem Erfolg, wenn er kein Fenster öffnen musste oder konnte.</summary>
    public abstract string InstalledMessage(string version);
}
