// TaskCheckTexts.En.cs – englische Prüfsätze der Aufgaben (Glossar: task, prompt, schedule, allowed tools, budget limit, time limit)
// Stand: 2026-12-19
namespace ClaudeCockpit.Core.Texts;

internal sealed class TaskCheckTextsEn : TaskCheckTexts
{
    private static string N(int value) => value.ToString("N0", UiText.FormatCulture);

    public override string NameMissing => "The name is missing.";

    public override string NameTooLong(int max) => $"The name can have at most {N(max)} characters.";

    public override string NameControl => "The name must not contain control characters.";

    public override string NameBidi => "The name contains bidirectional text control characters.";

    public override string NameTaken => "A task with this name already exists.";

    public override string PromptMissing => "The prompt is missing.";

    public override string PromptTooLong(int max) => $"The prompt can have at most {N(max)} characters.";

    public override string PromptStartsWithDash => "The prompt must not start with \"-\" – Claude would take it for an option.";

    public override string PromptNeedsTwoWords =>
        "The prompt needs at least two words (a single word could be taken by Claude as a command of its own).";

    public override string PromptControl => "The prompt must not contain control characters other than tab and line break.";

    public override string PromptBidi => "The prompt contains bidirectional text control characters.";

    public override string FolderMissing => "The folder is missing.";

    public override string FolderControl => "The folder must not contain control characters.";

    public override string FolderNotLocal => @"The folder must be a local path with a drive letter (e.g. C:\Projects\Example).";

    public override string ScheduleMissing => "The schedule is missing.";

    public override string ModelUnsafe =>
        "The model can contain only letters, digits and . _ : [ ] - (at most 64 characters, not starting with \"-\").";

    public override string ModelForbidden(string word) => $"The model must not contain \"{word}\" – {NeverPassed}.";

    public override string EffortUnsafe =>
        "The effort can contain only letters, digits and . _ : [ ] - (at most 64 characters, not starting with \"-\").";

    public override string EffortForbidden(string word) => $"The effort must not contain \"{word}\" – {NeverPassed}.";

    public override string NeverPassed => "the Cockpit never passes this on to Claude";

    public override string BudgetPositive => "The budget limit must be greater than 0 (empty = no limit).";

    public override string MaxMinutesRange(int min, int max) => $"The time limit must be between {N(min)} and {N(max)} minutes.";

    public override string RulesTooMany(int max) => $"At most {N(max)} rules.";

    public override string RuleEmpty => "A rule under \"Allowed tools\" is empty.";

    public override string RuleTooLong(int max) => $"A rule can have at most {N(max)} characters.";

    public override string RuleDash(string rule) => $"The rule \"{rule}\" must not start with \"-\" – Claude would take it for an option.";

    public override string RuleControl => "A rule under \"Allowed tools\" contains control characters.";

    public override string RuleComma(string rule) =>
        $"The rule \"{rule}\" contains a comma – all rules are passed to Claude separated by commas, so this does not work.";

    public override string RuleSpace(string rule) =>
        $"The rule \"{rule}\" contains whitespace outside parentheses – Claude would turn it into several rules, so this does not work.";

    public override string RuleForbidden(string rule, string word) => $"The rule \"{rule}\" contains \"{word}\" – {NeverPassed}.";

    public override string ProposedRuleBidi => "A proposed rule contains bidirectional text control characters.";

    public override string ProposedRuleEmpty => "A proposed rule is empty.";

    public override string ProposedRulesTooMany(int max) => $"At most {N(max)} rules together with those already allowed.";

    public override string TaskGone => "The task no longer exists.";

    // ---- Schedule

    public override string EveryHoursRange => "With \"every n hours\", n must be between 1 and 24.";

    public override string StartTimeMissing => "The start time is missing.";

    public override string WholeMinute => "Times apply to whole minutes only (no seconds).";

    public override string TimeMissing => "A time is missing.";

    public override string EveryDaysRange => "With \"every n days\", n must be between 2 and 365.";

    public override string StartDateMissing => "The start date is missing.";

    public override string EveryWeeksRange => "With \"every n weeks\", n must be between 1 and 52.";

    public override string DayOfMonthMissing => "The day of the month is missing.";

    public override string DayOfMonthRange => "The day of the month must be between 1 and 31 or \"last day\".";

    public override string OnceMissing => "Date and time are missing.";

    public override string UnknownKind => "Unknown schedule type.";

    public override string NoWeekday => "No weekday is selected.";

    public override string UnknownWeekday => "Unknown weekday.";

    public override string CronMissing => "The cron expression is missing.";

    public override string CronNever => "The cron expression never matches within a year.";

    public override string GapTooSmall(DateTime first, DateTime second) =>
        $"There must be at least 1 hour between two scheduled times ({Clock(first)} and {Clock(second)}).";

    public override string ScheduleInvalid(string problem) => "Invalid schedule: " + problem;

    private static string Clock(DateTime time) => time.ToString("t", UiText.FormatCulture);

    // ---- Cron expression

    public override string CronEmpty => "The cron expression is empty.";

    public override string CronFieldCount(int count) =>
        $"A cron expression has exactly 5 fields ({CronFieldName(0)}, {CronFieldName(1)}, {CronFieldName(2)}, {CronFieldName(3)}, {CronFieldName(4)}), "
        + $"this one has {N(count)}.";

    public override string CronFieldName(int index) => index switch
    {
        0 => "minute",
        1 => "hour",
        2 => "day of month",
        3 => "month",
        _ => "day of week",
    };

    public override string CronEmptyItem(string field, string text) => $"Field \"{field}\": empty entry in \"{text}\".";

    public override string CronStepNeedsRange(string field, string item) =>
        $"Field \"{field}\": A step needs \"*\" or a range before it (\"{item}\").";

    public override string CronRangeBackwards(string field, string range) => $"Field \"{field}\": The range \"{range}\" runs backwards.";

    public override string CronStepRange(string field, string step, int widest) =>
        $"Field \"{field}\": The step \"{step}\" must be a number from 1 to {N(widest)}.";

    public override string CronNumberMissing(string field) => $"Field \"{field}\": A number is missing.";

    public override string CronNamesNotAllowed(string field, string text) =>
        $"Field \"{field}\": Names such as \"{text}\" are not allowed, only numbers.";

    public override string CronNotNumber(string field, string text) => $"Field \"{field}\": \"{text}\" is not a number.";

    public override string CronOutOfRange(string field, string text, int min, int max) =>
        $"Field \"{field}\": {text} is outside {N(min)} to {N(max)}.";

    // ---- Task file

    public override string FileTooLarge => "The task file is larger than 1 MiB; it will not be changed.";

    public override string FileUnreadable => "The task file cannot be read (locked or no access); it will not be changed.";

    public override string FileNotUtf8 => "The task file is not valid UTF-8; it will not be changed.";

    public override string FileNotJson => "The task file is not valid JSON; it will not be changed.";

    public override string FileUnknownForm => "The task file has an unknown form; it will not be changed.";

    public override string FileUnknownVersion => "The task file has an unknown version; it will not be changed.";

    public override string EntryUnreadable(int index, string reason) =>
        $"Entry {N(index)} of the task file is unreadable and stays unchanged: {reason}";

    public override string EntryReviewDropped(int index) =>
        $"Entry {N(index)} of the task file: The saved state from before Claude's change was ignored (unreadable or without \"needs review\").";

    public override string EntryProposalDropped(int index) =>
        $"Entry {N(index)} of the task file: The tools proposed by Claude were ignored (unreadable or without \"needs review\").";

    public override string TextInvalid => "A text is invalid.";

    public override string EntryNotObject => "The entry is not an object.";

    public override string IdInvalid => "\"id\" is not an ID of 8 hex characters.";

    public override string IdDuplicate => "The ID appears twice.";

    public override string AllowedToolsNotList => "\"allowedTools\" is not a list.";

    public override string ScheduleNotObject => "\"schedule\" is not an object.";

    public override string ScheduleKindUnknown => "\"schedule.kind\" is not a known schedule type.";

    public override string KeyMissing(string key) => $"\"{key}\" is missing.";

    public override string KeyIs(string key, string what) => $"\"{key}\" is {what}.";

    public override string ChangedByWithoutAt => "\"changedBy\" without \"changedAt\".";

    public override string ChangedAtWithoutBy => "\"changedAt\" without \"changedBy\".";

    public override string NeedsReviewWithoutBy => "\"needsReview\" without \"changedBy\".";

    public override string IsNotClaude => "not \"claude\"";

    public override string IsNotText => "not a string";

    public override string IsNotInteger => "not a whole number";

    public override string IsNotNumber => "not a number";

    public override string IsNotBoolean => "neither true nor false";

    public override string IsNotList => "not a list";

    public override string IsNotWeekday => "not a weekday 0–6";

    public override string IsNotApproval => "not a known permission mode";

    public override string IsNotTimestamp => "not a time with offset";

    public override string IsOutsideYears => "outside the years 2000–9000";

    public override string IsNotDate => "not a date YYYY-MM-DD";

    public override string IsNotClock => "not a time hh:mm";

    public override string IsNotLocalTime => "not a time YYYY-MM-DDThh:mm";

    // ---- Draft

    public override string DraftTimesTooMany(int max) => $"At most {N(max)} times – there must be at least 1 hour between two scheduled times.";

    public override string DraftDaysTooMany(int max) => $"At most {N(max)} weekdays.";
}
