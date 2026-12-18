// UpdateTexts.En.cs – englische Texte der Update-Benachrichtigung
// Stand: 2026-12-17
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Texts;

internal sealed class UpdateTextsEn : UpdateTexts
{
    public override string ReadyTitle(string version) => $"Update to Claude Cockpit {version} ready";

    public override string ReadyBody => "Click for details. Nothing is installed until you choose to.";

    public override string UntrustedTitle(string version) => $"Update {version} not trusted";

    public override string UntrustedBody => "The signature does not match. Nothing was installed.";

    public override string AutoCheckNotSaved(string reason) =>
        $"The \"Check for updates automatically\" setting could not be saved ({reason}).";

    public override string InstallingTitle => "Claude Cockpit is being updated";

    public override string InstallingBody => "Its windows will reopen on their own afterwards.";

    public override string InstalledTitle(string version) => $"Claude Cockpit {version} installed";

    public override string InstalledBody => "Click for \"What's new\".";

    public override string FailedTitle(string version) => $"Update to {version} failed";

    public override string Reason(UpdateInstallReason reason, string? detail) => reason switch
    {
        UpdateInstallReason.WindowsDidNotClose => string.IsNullOrEmpty(detail)
            ? "A window could not be closed"
            : $"Window {detail} could not be closed",
        UpdateInstallReason.SetupBlocked => "A Cockpit started during setup",
        UpdateInstallReason.SetupCanceled => "Setup canceled",
        UpdateInstallReason.SetupFailed => "Setup ended with an error",
        UpdateInstallReason.McpServerRunning => "A tool server of a background session is still running",
        UpdateInstallReason.RestartNeeded => "Windows needs to restart",
        UpdateInstallReason.OtherLocation => "Installed in a different location",
        UpdateInstallReason.SignatureInvalid => "The signature of the setup does not match",
        UpdateInstallReason.SetupMissing => "Setup file is missing",
        UpdateInstallReason.SetupTimeout => "Setup took longer than 10 minutes",
        UpdateInstallReason.HelperGone => "Helper program ended",
        UpdateInstallReason.HelperNotStarted => "Helper program did not start",
        _ => "Unknown error (see log)",
    };

    public override string StartDivertedTitle => "Claude Cockpit is being updated";

    public override string StartDivertedBody => "It will open by itself afterwards.";

    public override string NothingStarted(string reason, string logPath) =>
        $"The update failed: {reason}.\n\nNo window could be reopened. Log: {logPath}";

    public override string InstalledMessage(string version) => $"Claude Cockpit {version} is installed.";
}
