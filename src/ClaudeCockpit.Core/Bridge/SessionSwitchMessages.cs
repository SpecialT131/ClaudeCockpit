// SessionSwitchMessages.cs – Bridge-Nachrichten des Sitzungswechsels (Host ↔ Hauptseite)
// Stand: 2026-12-21
using System.Text.Json;
using ClaudeCockpit.Core.SessionSwitch;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Bridge;

/// <summary>Ergebnis-Codes, die die Seite für einen Lauf meldet (<c>session-switch-report</c>). Welcher Code zu welcher
/// Lauf-Art passt, entscheidet der Automat, nicht der Parser.</summary>
public static class SessionSwitchResults
{
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        "ok", "sent", "input", "no-prompt-line", "prompt-not-empty", "menu-open", "user-typing", "other-sequence", "page-hidden",
        "page-slow", "failed-clear-echo", "failed-no-prompt-line", "failed-prompt-echo", "failed-dialog", "failed-keys", "failed-internal",
    };
}

/// <summary>Ergebnis eines Laufs (<c>session-switch-run</c>) der Seite; <c>Id</c> ganze Zahl ≥ 1, <c>Result</c> aus
/// <see cref="SessionSwitchResults.All"/>.</summary>
public sealed record SessionSwitchReportMessage(long Id, string Result) : WebMessage;

/// <summary>Handlung des Nutzers am Wechsel: <c>Action</c> <c>now</c>, <c>cancel</c>, <c>resume</c>, <c>set</c> (dann
/// <c>Auto</c> und <c>OwnRoutine</c>, dazu optional <c>Routine</c>; null = unverändert) oder <c>popup</c> (dann <c>Open</c>);
/// die übrigen Felder sind null.</summary>
public sealed record SessionSwitchActionMessage(string Action, bool? Auto, bool? OwnRoutine, bool? Open, bool? Routine = null) : WebMessage;

public static partial class WebMessageParser
{
    private static SessionSwitchReportMessage? ReadSessionSwitchReport(JsonElement m) =>
        m.TryGet("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var n) && n >= 1
        && m.TryGet("result", out var r) && r.TryGetString(out var result) && SessionSwitchResults.All.Contains(result)
            ? new SessionSwitchReportMessage(n, result)
            : null;

    private static SessionSwitchActionMessage? ReadSessionSwitchAction(JsonElement m) =>
        ReadChoiceOf(m, "action", "now", "cancel", "resume", "set", "popup") switch
        {
            "now" => new SessionSwitchActionMessage("now", null, null, null),
            "cancel" => new SessionSwitchActionMessage("cancel", null, null, null),
            "resume" => new SessionSwitchActionMessage("resume", null, null, null),
            "set" when ReadStrictBool(m, "auto") is { } auto && ReadStrictBool(m, "ownRoutine") is { } own
                       && (!m.TryGet("routine", out _) || ReadStrictBool(m, "routine") is not null) =>   // vorhanden, aber kein Bool = ungültig
                new SessionSwitchActionMessage("set", auto, own, null, ReadStrictBool(m, "routine")),
            "popup" when ReadStrictBool(m, "open") is { } open => new SessionSwitchActionMessage("popup", null, null, open),
            _ => null,
        };

    private static bool? ReadStrictBool(JsonElement m, string name) =>
        m.TryGet(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.ValueKind == JsonValueKind.True : null;
}

public static partial class HostMessages
{
    /// <summary><c>session-switch</c>: Zustand der Wechsel-Automatik für die Seite.
    /// <paramref name="loader"/> = <c>none</c>, <c>user</c>, <c>project</c>, <c>local</c> oder null (nicht geprüft);
    /// <paramref name="notes"/> Hinweis-Codes (<see cref="SessionSwitchNotes"/>), nie Text.</summary>
    public static string SessionSwitch(SessionSwitchView view, SessionSwitchSettings settings, string? loader, IReadOnlyList<string> notes)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(notes);
        return Serialize(new
        {
            type = "session-switch",
            state = SwitchStateCode(view.State),
            reasons = view.Reasons.Select(SwitchReasonDto).ToList(),
            step = view.Step,
            runId = view.RunId,
            auto = settings.Auto,
            ownRoutine = settings.OwnRoutine,
            listed = settings.Listed,
            projectsValid = settings.ProjectsValid,
            report = view.Report,
            percent = view.Percent is { } p ? (int?)(int)Math.Round(p, MidpointRounding.AwayFromZero) : null,
            count = view.Count,
            maxInRow = view.MaxInRow,
            countdownEndsAt = view.CountdownEndsAt?.ToUnixTimeMilliseconds(),
            now = view.NowReasons.Select(SwitchReasonDto).ToList(),
            pause = view.PauseCode is null ? null : SwitchPauseDto(view.PauseCode, view.PauseStep),
            prompt = settings.Prompt,
            loader,
            routine = settings.Routine,
            routineActive = settings.RoutineActive,
            notes,
        });
    }

    /// <summary><c>session-switch-run</c>: ein Lauf für die Seite; <c>text</c> und <c>settleMs</c> nur beim Lauf <c>prompt</c> gesetzt.</summary>
    public static string SessionSwitchRun(SessionSwitchRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return Serialize(new { type = "session-switch-run", run = run.Kind, id = run.Id, text = run.Text, settleMs = run.SettleMs });
    }

    private static string SwitchStateCode(SessionSwitchState state) => state switch
    {
        SessionSwitchState.Off => "off",
        SessionSwitchState.Unavailable => "unavailable",
        SessionSwitchState.WaitingReport => "waiting-report",
        SessionSwitchState.Waiting => "waiting",
        SessionSwitchState.Countdown => "countdown",
        SessionSwitchState.Switching => "switching",
        SessionSwitchState.Paused => "paused",
        _ => throw new ArgumentOutOfRangeException(nameof(state)),   // de: Programmierfehler
    };

    private static Dictionary<string, object?> SwitchReasonDto(SessionSwitchReason r)
    {
        var d = new Dictionary<string, object?> { ["code"] = r.Code };
        if (r.Count is { } count) d["count"] = count;
        if (r.Until is { } until) d["until"] = until.ToUnixTimeMilliseconds();
        return d;
    }

    private static Dictionary<string, object?> SwitchPauseDto(string code, int? step)
    {
        var d = new Dictionary<string, object?> { ["code"] = code };
        if (step is { } s) d["step"] = s;
        return d;
    }
}
