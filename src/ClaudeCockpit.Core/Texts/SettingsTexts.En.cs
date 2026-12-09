// SettingsTexts.En.cs – englische Meldungen des Menüs ⚙ (Glossar: color scheme, artifacts, tasks, statistics, guide, tip)
// Stand: 2026-12-05
namespace ClaudeCockpit.Core.Texts;

internal sealed class SettingsTextsEn : SettingsTexts
{
    public override string ThemeNotSaved(string reason) => $"The color scheme could not be saved ({reason}).";

    public override string TerminalLookNotSaved(string reason) => $"The terminal appearance could not be saved ({reason}).";

    public override string ArtifactsInAppNotSaved(string reason) =>
        $"The \"Show artifacts in the Cockpit\" setting could not be saved ({reason}).";

    public override string TasksMcpNotSaved(string reason) =>
        $"The \"Share tasks with Claude\" setting could not be saved ({reason}).";

    public override string StatsMcpNotSaved(string reason) =>
        $"The \"Share statistics with Claude\" setting could not be saved ({reason}).";

    public override string GuideNotSaved(string reason) =>
        $"The \"Guide tips\" setting could not be saved ({reason}).";

    public override string VoiceButtonModeNotSaved(string reason) =>
        $"The mode of the dictation button could not be saved ({reason}).";

    public override string ArtifactsProjectNotSaved(string reason) =>
        $"The \"Artifacts: Whole project\" setting could not be saved ({reason}).";

    public override string EditorChoiceNotSaved(string reason) => $"The editor choice could not be saved ({reason}).";

    public override string ConfigNotCreated(string reason) => $"The settings file could not be created ({reason}).";
}
