// TaskTexts.En.cs – englische Texte der Aufgaben
// Stand: 2026-12-19
using System.Globalization;
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Texts;

internal sealed class TaskTextsEn : TaskTexts
{
    private static string Clock(TimeOnly time) => time.ToString("t", UiText.FormatCulture);

    private static string Clock(DateTime time) => time.ToString("t", UiText.FormatCulture);

    private static string Date(DateOnly date) => date.ToString("d", UiText.FormatCulture);

    private static string N(int value) => value.ToString("N0", UiText.FormatCulture);

    /// <summary>Ordinalzahl 1st, 2nd, 3rd, 4th … 11th, 12th, 13th … 21st, 22nd, 23rd.</summary>
    private static string Ordinal(int day)
    {
        var suffix = (day % 100) is >= 11 and <= 13 ? "th" : (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return day.ToString(CultureInfo.InvariantCulture) + suffix;
    }

    public override IReadOnlyList<string> WeekdaysShort => ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    public override string DayRange(string first, string last) => first + "–" + last;

    public override string EveryHour => "every hour";

    public override string EveryHours(int n) => $"every {N(n)} hours";

    public override string HourStartSuffix(TimeOnly time) => " starting at " + Clock(time);

    public override string HourDaySuffix(DateOnly date) => " on " + Date(date);

    public override string Daily => "daily";

    public override string EveryDays(int n) => $"every {N(n)} days";

    public override string EveryWeek => "every week on ";

    public override string EveryWeeks(int n) => $"every {N(n)} weeks on ";

    public override string MonthlyLastDay => "monthly on the last day";

    public override string MonthlyOn(int day) => $"monthly on the {Ordinal(day)}";

    public override string Monthly => "monthly";

    public override string OnceAt(DateTime at) => $"once on {Date(DateOnly.FromDateTime(at))} at {Clock(at)}";

    public override string Once => "once";

    public override string Cron(string? expression) => "Cron " + expression;

    public override string Manual => "manual only";

    public override string UnknownSchedule => "unknown schedule";

    public override string TimesSuffix(IReadOnlyList<TimeOnly> times) => times.Count switch
    {
        0 => "",
        1 => " at " + Clock(times[0]),
        _ => " at " + string.Join(", ", times.Take(times.Count - 1).Select(Clock)) + " and " + Clock(times[^1]),
    };

    public override string StartSuffix(DateOnly date) => " from " + Date(date);

    public override string InheritedUnknown => "for you: unknown";

    public override string InheritedNotSet => "for you: Ask (nothing set)";

    public override string InRunSuffix => "; in a run like \"Allowed tools only\"";

    public override string InheritedIneffective(string word, string configured, string why) =>
        $"for you: {word} (set to {configured}, {why})";

    public override string InheritedWithMode(string word, string mode, string? source) =>
        source is null ? $"for you: {word} ({mode})" : $"for you: {word} ({mode}, {source})";

    public override string InheritedOther(string mode, string? source) =>
        source is null ? $"for you: {mode}" : $"for you: {mode} ({source})";

    public override string NotEffectiveInProject => "has no effect in the project";

    public override string LockedByManagement => "locked by managed settings";

    public override string? SourceLabel(string? source) => source switch
    {
        PermissionDefaults.SourceManaged => "set by managed settings",
        PermissionDefaults.SourceLocal => "set locally in the project",
        PermissionDefaults.SourceProject => "set in the project",
        _ => null,
    };

    public override string? ModeWord(string mode) => mode switch
    {
        "default" or "manual" => "Ask",
        "acceptEdits" => "Edits allowed",
        "plan" => "plan only",
        "auto" => "Auto with Claude's reviewer",
        "dontAsk" => "allowed tools only",
        "bypassPermissions" => "full rights without asking",
        _ => null,
    };

    public override string EndedWithoutResult(int exitCode) =>
        $"Claude ended without a result (exit code {exitCode.ToString(CultureInfo.InvariantCulture)}).";

    public override string SubtypeMissing => "subtype missing";

    public override string FallbackName => "Claude's plan";

    public override string TooFrequent =>
        "Claude's plan runs more than once an hour; a task runs at most hourly – so \"every hour\" is suggested.";

    public override string FileBusy => "Task file busy or unreadable (too large?) – please save again";

    public override string FileBusyAction => "Task file busy right now – please try again.";

    public override string FileUnreadable =>
        "The task file is unreadable and stays unchanged – nothing can be changed again until it is repaired.";

    public override string Elsewhere =>
        "This conversation is already open in another program – the Hub does not resume it a second time.";

    public override string RunGone => "That run no longer exists.";

    public override string NotResumable => "This run cannot be resumed as a conversation: it has not ended or has no session.";

    public override string FolderMissing(string folder) => $"The task's folder is missing: {folder}";

    public override string NotPickedUp => "No Cockpit is running tasks: the request was not picked up within 10 s and was withdrawn.";

    public override string NotPickedUpByRunner =>
        "The runner did not pick up the request within 2 minutes; it was withdrawn – please try again.";

    public override string RequestFailed => "The request to the runner could not be written; details are in the log.";

    public override string ContinueFailed => "The new Cockpit could not be started; details are in the log.";

    public override string ChangeFailed => "That did not work; details are in the log.";

    public override string HintHead(string name, string id, string folder, string when) =>
        $"Note from Claude Cockpit about the automatic task \"{name}\" (ID {id}, folder {folder}), {when}.";

    public override string HintHeadNoTask(string id, string when) =>
        $"Note from Claude Cockpit about an automatic task (ID {id}), {when}.";

    public override string HintRunAt(DateTime start) => "run from " + Date(DateOnly.FromDateTime(start)) + ", " + Clock(start);

    public override string HintNoStart => "run without a start time";

    public override string HintIntro =>
        "In this run, Claude Code denied these commands. They change the folder with cd, pushd or Set-Location:";

    public override string HintMore(int n) => $"… and {N(n)} more";

    public override string HintWhy =>
        "Why no rule helps: runs of automatic tasks have nobody to answer a confirmation prompt. Claude Code does not allow a command that changes the folder and then writes or calls git there without asking, and no rule under \"Allowed tools\" changes that – not even Bash(cd *).";

    public override string HintPleaseChange =>
        "Please change the task's prompt (server cockpit-aufgaben, tool update_task, field prompt; without the server the user changes the prompt in the Cockpit with \"Edit\" – then give them the new prompt as text) and include this instruction:\n"
        + "\"Never use cd, pushd or Set-Location in Bash and PowerShell commands, not even with && or in parentheses. Give paths in full or relative to the working folder, e.g. `mkdir \"sub/new\"`, `git -C \"sub\" status`, `npm --prefix \"sub\" test`, `Get-ChildItem -LiteralPath \"sub\"`. Read files in other folders with the Read tool and the full path.\"";

    public override string HintAlso => "In addition:";

    public override string HintAllowedByUser =>
        "- Allowed tools, permission mode and the task's folder can only be changed by the user in the Cockpit. Tell them the rules the new commands need – one by one and narrow, e.g. Bash(mkdir *). git -C needs Bash(git *); Bash(git status *) does not match git -C \"sub\" status. No Bash(cd *) rule: it is never needed and does not help.";

    public override string HintOtherFolder(string folder) =>
        $"- If the work is in a folder other than {folder}, it is better to set the task's folder there: no rule allows writing outside the task's folder. Reading there works with the Read tool and a rule like Read(//c/path/**).";

    public override string HintTaskFolder => "the task's folder";

    public override string HintOutside(string folder, string list) => $"- These commands change to folders outside {folder}: {list}";

    public override string HintReadRule(string target, string rule) => $"{target} (for reading: {rule})";

    public override string HintRights =>
        "- The task has allowed tools or its own permission mode: after your change the Cockpit pauses it until the user reviews and activates it in the Cockpit. Tell them so.";

    public override string ToastTaskWord => "Task";

    public override string ToastState(AutoTaskRunState state) => state switch
    {
        AutoTaskRunState.Waiting => "waiting",
        AutoTaskRunState.Running => "running",
        AutoTaskRunState.Done => "done",
        AutoTaskRunState.ToolDenied => "tool denied",
        AutoTaskRunState.QuotaExhausted => "usage limit reached",
        AutoTaskRunState.Error => "error",
        AutoTaskRunState.BudgetLimit => "budget limit",
        AutoTaskRunState.TimeLimit => "time limit",
        AutoTaskRunState.Stopped => "stopped",
        AutoTaskRunState.Aborted => "aborted",
        _ => ((int)state).ToString(CultureInfo.InvariantCulture),
    };

    public override string QuotaToastBody => "Runs continue";
}
