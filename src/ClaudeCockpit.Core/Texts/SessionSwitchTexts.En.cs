// SessionSwitchTexts.En.cs – englische Texte des Sitzungswechsels (Glossar: session switch, switch, loop)
// Stand: 2026-12-10
namespace ClaudeCockpit.Core.Texts;

internal sealed class SessionSwitchTextsEn : SessionSwitchTexts
{
    public override string DefaultPrompt => "continue";

    public override string Title => "Session switch";

    public override string Switched(int count, int max) => $"Session switched ({count} of {max} in a row)";

    public override string SwitchedNow => "Session switched";

    public override string PausedMaxInRow(int count) => $"{count} switches in a row without your input";

    public override string PausedLoop(int percent) => $"New session already at {percent}% – possible loop";

    public override string PausedFailed(int step) => $"Step {step} had no result – please check the terminal";

    public override string PausedCancelled => "Session switch cancelled";

    public override string PausedInput => "Session switch paused – input in the terminal";
}
