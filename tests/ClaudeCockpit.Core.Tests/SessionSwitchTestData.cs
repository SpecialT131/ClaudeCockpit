// SessionSwitchTestData.cs – gemeinsame Testhilfe für Sperren und Automat der Wechsel-Automatik (ohne [Fact])
// Stand: 2026-12-10
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.SessionSwitch;

namespace ClaudeCockpit.Core.Tests;

internal static class SessionSwitchTestData
{
    public static readonly DateTimeOffset T0 = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    public static SessionSwitchSettings Settings(bool ownRoutine = true, int quietSeconds = 5) =>
        new(true, true, ownRoutine, false, SessionSwitchSettings.DefaultFolder, "weiter", 3, 30, 10, quietSeconds, 30, true, true);

    public static HandoverFile FileOf(string session, DateTimeOffset modified, string? mark, string? name = null) =>
        new(name ?? $"2026-12-10_1200-{session}.md", modified, mark);

    public static HandoverScanResult ScanOf(DateTimeOffset scannedAt, params HandoverFile[] files) =>
        new(HandoverFolderState.Ok, [.. files.OrderByDescending(f => f.Modified)], scannedAt);

    /// <summary>Hooks ok, Claude läuft, Hauptsitzung <paramref name="main"/> mit Marke zur Zeit T0, Stop T0+1 s mit 0/0,
    /// Prompt T0−60 s, Arbeit T0−50 s, Now = T0+10 s, keine Agenten, Idle.</summary>
    public static SessionSwitchInputs Ready(string main = "s-main")
    {
        var facts = new SessionSwitchFacts(1,
            new StopFact(main, T0.AddSeconds(1), 0, 0, []),
            new PromptFact(main, T0.AddSeconds(-60), "h", false, false),
            T0.AddSeconds(-50),
            new SessionStartFact(main, "startup", T0.AddSeconds(-120)),
            null);
        var now = T0.AddSeconds(10);
        return new SessionSwitchInputs(now, true, true, main, ScanOf(now, FileOf(main, T0, main)), facts, 0, MainState.Idle, null, null, false);
    }

    /// <summary>Wie <see cref="Ready"/>, aber für beliebiges <paramref name="now"/>: Marke now−10 s, Stop now−9 s, Arbeit now−60 s.
    /// <paramref name="prompt"/> ersetzt den Standard-Prompt (now−70 s), <paramref name="startSource"/> die Quelle des SessionStart.</summary>
    public static SessionSwitchInputs ReadyAt(string main, DateTimeOffset now, PromptFact? prompt = null, string startSource = "startup",
        DateTimeOffset? startAt = null)
    {
        var facts = new SessionSwitchFacts(1,
            new StopFact(main, now.AddSeconds(-9), 0, 0, []),
            prompt ?? new PromptFact(main, now.AddSeconds(-70), "h", false, false),
            now.AddSeconds(-60),
            new SessionStartFact(main, startSource, startAt ?? now.AddSeconds(-130)),
            null);
        return new SessionSwitchInputs(now, true, true, main, ScanOf(now, FileOf(main, now.AddSeconds(-10), main)), facts, 0, MainState.Idle,
            null, null, false);
    }

    /// <summary>Verschiebt die Uhr um <paramref name="ms"/> und erneuert die Ordnerprüfung.</summary>
    public static SessionSwitchInputs At(SessionSwitchInputs i, double ms)
    {
        var now = i.Now.AddMilliseconds(ms);
        return i with { Now = now, Scan = i.Scan is null ? null : i.Scan with { ScannedAt = now } };
    }

    /// <summary>Neue Hauptsitzung <paramref name="id"/> mit SessionStart <paramref name="source"/> zur Zeit <paramref name="at"/>
    /// (Fakten der alten Sitzung entfallen, kein Bericht).</summary>
    public static SessionSwitchInputs WithSession(SessionSwitchInputs i, string id, DateTimeOffset at, string source = "clear") =>
        i with
        {
            MainSessionId = id,
            Facts = new SessionSwitchFacts(i.Facts.Version + 1, null, null, null, new SessionStartFact(id, source, at), null),
            Scan = ScanOf(i.Now),
        };

    /// <summary>Letzter Prompt der Hauptsitzung zur Zeit <paramref name="at"/> (Text nur als Prüfsumme wie in der Praxis).</summary>
    public static SessionSwitchInputs WithPrompt(SessionSwitchInputs i, string text, DateTimeOffset at, bool taskNotification = false,
        bool cron = false) =>
        i with
        {
            Facts = i.Facts with
            {
                Version = i.Facts.Version + 1,
                LastPrompt = new PromptFact(i.MainSessionId!, at, SessionSwitchHookFacts.PromptHash(text), taskNotification, cron),
                LastWorkAt = at,
            },
        };
}
