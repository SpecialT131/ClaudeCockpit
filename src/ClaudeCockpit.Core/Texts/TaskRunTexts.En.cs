// TaskRunTexts.En.cs – englische Texte der Hinweise eines Laufs (Glossar: task, run, prompt, needs review, hub)
// Stand: 2026-12-05
using System.Globalization;
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Texts;

internal sealed class TaskRunTextsEn : TaskRunTexts
{
    public override string NeedsReview => "Changed by Claude – review and activate it in the Tasks window first.";

    public override string CentralNeedsReview => "Review and activate first – Claude changed the prompt.";

    public override string AllowStale =>
        "Claude changed the prompt after this run – please look at the new prompt and either start the task again or enter the rule in the form.";

    public override string RulesNotSaved => "Rules not saved: the tasks file is in use or unreadable";

    public override string ForcedStopped => "stopped after the result";

    public override string ForcedTimeLimit => "ended after the result because of the time limit";

    public override string Missed(int count)
    {
        if (count >= AutoTaskPlanner.MissedMax)
            return $"at least {AutoTaskPlanner.MissedMax.ToString("N0", UiText.FormatCulture)} earlier scheduled times missed";
        return count == 1 ? "1 earlier scheduled time missed" : $"{count.ToString("N0", UiText.FormatCulture)} earlier scheduled times missed";
    }

    public override string RulesRejected(string error) => "Invalid rules: " + error;

    public override string StartFailed(int? win32Error, string? executable) => win32Error switch
    {
        2 or 3 => string.IsNullOrEmpty(executable)
            ? "Claude could not be started: program file not found"
            : $"Claude could not be started: program file not found ({executable})",
        { } code => string.Create(CultureInfo.InvariantCulture, $"Claude could not be started (Windows error {code})"),
        _ => "Claude could not be started",
    };
}
