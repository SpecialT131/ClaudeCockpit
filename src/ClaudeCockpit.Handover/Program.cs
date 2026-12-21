// Program.cs
// Stand: 2026-12-21
using System.Globalization;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Handover;
using ClaudeCockpit.Core.Texts;

const int maxRoutineBytes = 64 * 1024;
var mutexWait = TimeSpan.FromSeconds(1);

HandoverLog? log = null;
try
{
    byte[]? stdin;
    using (var input = Console.OpenStandardInput())
        stdin = HandoverFiles.ReadCapped(input, HandoverFiles.MaxStdinBytes);

    if (args.Length != 1 || !IsRoutinePath(args[0])) return 0;   // bad-args: Protokollordner unbekannt
    var routinePath = args[0];
    var sessionFolder = Path.GetDirectoryName(routinePath);
    if (string.IsNullOrEmpty(sessionFolder)) return 0;

    var routineBytes = HandoverFiles.ReadShared(routinePath, maxRoutineBytes);
    if (routineBytes is null) return 0;
    var routine = RoutineFile.TryParse(routineBytes);
    if (routine is null) return 0;
    var language = UiLanguageRules.TryParse(routine.Language, out var parsed) ? parsed : UiLanguage.De;
    UiText.SetProcess(language, UiLanguageRules.FormatCulture(language, CultureInfo.CurrentCulture));
    log = new HandoverLog(routine.LogFolder);

    if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDE_JOB_DIR"))) return 0;
    if (!routine.Routine) return 0;
    if (!CockpitStatusStore.IsAlive(routine.CockpitPid, routine.CockpitStartedMs))
    {
        log.Info("Stumm " + HandoverCodes.CockpitGone + ".");
        return 0;
    }
    if (stdin is null)
    {
        log.Info("Stumm " + HandoverCodes.TooLarge + ".");
        return 0;
    }
    var hook = HandoverInput.TryRead(stdin);
    if (hook is null || hook.AgentId is not null) return 0;

    byte[]? output = null;
    using (var mutex = new Mutex(initiallyOwned: false, HandoverFiles.MutexName(sessionFolder)))
    {
        bool owned;
        try
        {
            owned = mutex.WaitOne(mutexWait);
        }
        catch (AbandonedMutexException)
        {
            owned = true;   // der Vorgänger endete ohne Freigabe: der Mutex gehört jetzt diesem Thread
        }
        if (!owned)
        {
            log.Info("Stumm " + HandoverCodes.Busy + Detail(hook, null) + ".");
            return 0;
        }
        try
        {
            var statePath = Path.Combine(sessionFolder, HandoverDefaults.StateFileName);
            var stateBytes = HandoverFiles.ReadShared(statePath);
            var state = stateBytes is null ? HandoverState.Empty : HandoverState.TryParse(stateBytes);
            var folder = routine.Folder;
            var decision = HandoverRoutine.Decide(hook, routine, state, DateTimeOffset.Now,
                () => folder is null ? [] : HandoverFiles.ListTop(folder));
            var after = decision.State.ToJson();
            if (!after.AsSpan().SequenceEqual(state.ToJson())) HandoverFiles.WriteAtomic(statePath, after);
            if (decision.Context is { } context)
            {
                output = HandoverRoutine.Output(hook.EventName, context);
                log.Info("Hinweis " + decision.Code + Detail(hook, Percent(hook, routine)) + ".");
            }
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    if (output is not null)
    {
        using var stdout = Console.OpenStandardOutput();
        stdout.Write(output);
        stdout.Flush();
    }
}
catch (Exception e)
{
    log?.Error("Fehler " + HandoverCodes.Error + " (" + e.GetType().Name + ").");
}
return 0;

// Voller Pfad mit dem Dateinamen routine.json (Schritt 2); wirft nie.
static bool IsRoutinePath(string path) =>
    !string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path)
    && string.Equals(Path.GetFileName(path), HandoverDefaults.RoutineFileName, StringComparison.OrdinalIgnoreCase);

// Prozent nur, wenn routine.json ihn für genau diese Sitzung nennt und das Ereignis ihn nutzt (UserPromptSubmit, PostToolUse).
static int? Percent(HandoverInput hook, RoutineFile routine) =>
    hook.EventName is "UserPromptSubmit" or "PostToolUse" && routine.Context is { } c && c.Session == hook.SessionId ? c.Percent : null;

// Einzelheiten einer Zeile: Ereignis (nur die drei der Routine), Kurzkennung (nur bei gültiger Kennung), Prozent.
static string Detail(HandoverInput hook, int? percent)
{
    var parts = new List<string>(3);
    if (hook.EventName is "SessionStart" or "UserPromptSubmit" or "PostToolUse") parts.Add(hook.EventName);
    if (HandoverRoutine.IsValidSessionId(hook.SessionId))
        parts.Add("Sitzung " + hook.SessionId[..Math.Min(8, hook.SessionId.Length)]);   // de: Protokoll
    if (percent is { } p) parts.Add(p.ToString(CultureInfo.InvariantCulture) + " %");
    return parts.Count == 0 ? "" : " (" + string.Join(", ", parts) + ")";
}
