// UpdateTexts.De.cs – deutsche Texte der Update-Benachrichtigung
// Stand: 2026-12-17
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Texts;

internal sealed class UpdateTextsDe : UpdateTexts
{
    public override string ReadyTitle(string version) => $"Update auf Claude Cockpit {version} bereit";

    public override string ReadyBody => "Klicken für Einzelheiten. Installiert wird erst, wenn du es wählst.";

    public override string UntrustedTitle(string version) => $"Update {version} nicht vertrauenswürdig";

    public override string UntrustedBody => "Die Signatur passt nicht. Es wurde nichts installiert.";

    public override string AutoCheckNotSaved(string reason) =>
        $"Die Einstellung „Automatisch nach Updates suchen“ wurde nicht gespeichert ({reason}).";

    public override string InstallingTitle => "Claude Cockpit wird aktualisiert";

    public override string InstallingBody => "Die Fenster öffnen danach von selbst wieder.";

    public override string InstalledTitle(string version) => $"Claude Cockpit {version} installiert";

    public override string InstalledBody => "Klicken für „Was ist neu“.";

    public override string FailedTitle(string version) => $"Update auf {version} fehlgeschlagen";

    public override string Reason(UpdateInstallReason reason, string? detail) => reason switch
    {
        UpdateInstallReason.WindowsDidNotClose => string.IsNullOrEmpty(detail)
            ? "Ein Fenster ließ sich nicht schließen"
            : $"Fenster {detail} ließ sich nicht schließen",
        UpdateInstallReason.SetupBlocked => "Ein Cockpit startete während des Setups",
        UpdateInstallReason.SetupCanceled => "Setup abgebrochen",
        UpdateInstallReason.SetupFailed => "Setup mit Fehler beendet",
        UpdateInstallReason.McpServerRunning => "Ein Werkzeug-Server einer Hintergrund-Sitzung läuft noch",
        UpdateInstallReason.RestartNeeded => "Windows muss neu starten",
        UpdateInstallReason.OtherLocation => "An einem anderen Ort installiert",
        UpdateInstallReason.SignatureInvalid => "Signatur des Setups stimmt nicht",
        UpdateInstallReason.SetupMissing => "Setup-Datei fehlt",
        UpdateInstallReason.SetupTimeout => "Setup brauchte länger als 10 Minuten",
        UpdateInstallReason.HelperGone => "Hilfsprogramm beendet",
        UpdateInstallReason.HelperNotStarted => "Hilfsprogramm startete nicht",
        _ => "Unbekannter Fehler (siehe Protokoll)",
    };

    public override string StartDivertedTitle => "Claude Cockpit wird gerade aktualisiert";

    public override string StartDivertedBody => "Es öffnet danach von selbst.";

    public override string NothingStarted(string reason, string logPath) =>
        $"Das Update ist fehlgeschlagen: {reason}.\n\nEs konnte kein Fenster wieder geöffnet werden. Protokoll: {logPath}";

    public override string InstalledMessage(string version) => $"Claude Cockpit {version} ist installiert.";
}
