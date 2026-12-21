// Stand: 2026-12-22
namespace ClaudeCockpit.Core.Texts;

internal sealed class HandoverTextsEn : HandoverTexts
{
    public override string Prefix => "Note from Claude Cockpit (handover routine, enabled by the user for this project):";

    public override string Outline =>
        "Assignment, User requirements, Status, Done, Work in progress, Running agents and background tasks, " +
        "Decisions, Open questions, Next steps, Findings, Verified/not verified, Key files";

    private static string Form(string? template, string outline) =>
        template is null ? $"Structure: {outline}." : $"Structure as in the template `{template}`.";

    public override string Report(int percent, int level, string path, string? template) =>
        $"{Prefix} The context of this session is at {percent}% of the window until automatic compaction; " +
        $"from {level}% the user wants a handover report. Expected: create the report now at `{path}`. " +
        $"{Form(template, Outline)} No completion mark belongs in it yet; it will be requested later.";

    public override string Remind(int percent, int level, string path) =>
        $"{Prefix} The context of this session is at {percent}% of the window until automatic compaction. " +
        $"There is no handover report for this session in this cycle yet; from {level}% the user wants one. " +
        $"Expected: create or update it at `{path}`, without a completion mark.";

    public override string Switch(int percent, int level, string path, string markLine, bool cockpitSwitches) =>
        $"{Prefix} The context of this session is at {percent}% of the window until automatic compaction; " +
        $"from {level}% the user wants to switch to a fresh session. The handover report of this session is `{path}`. " +
        "Expected: do not start anything new (no new agents, reviews or long runs); let running agents and " +
        "background tasks finish, stop nothing and record their results; commit finished work; " +
        "update the report in all sections. If something runs permanently (server, monitor) or a question is open, " +
        "that belongs in the report and with the user, and the mark is left out. " +
        $"Only when nothing is running and no question for the user is open, write exactly `{markLine}` as the very last line of the report file `{path}` " +
        (cockpitSwitches
            ? "and end the reply. Then the Cockpit switches the session itself (`/clear`, then the configured follow-up prompt); the new session receives the path of the report."
            : "and end the reply, then recommend the user to switch.");

    public override string Line(int percent, string path, string markLine) =>
        $"{Prefix} Reminder: the context is at {percent}% of the window until automatic compaction; " +
        "the user wants to switch to a fresh session. " +
        $"As soon as nothing is running and no question is open, exactly `{markLine}` is expected as the very last line of the report file `{path}`.";

    public override string Compact(string path, string? template) =>
        $"{Prefix} The context of this session has just been compacted automatically. The user wants a fresh " +
        $"handover report at `{path}` for this; earlier reports and marks do not count for this cycle. {Form(template, Outline)} " +
        "No completion mark belongs in it yet.";

    public override string Pointer(string path, string writtenAt) =>
        $"{Prefix} The newest open handover report of this project is `{path}` (written {writtenAt}). " +
        "Expected: read it completely first, check it against git and the files, continue with its next steps " +
        $"and move it to `{ArchiveFolder(path)}` once taken over.";
}
