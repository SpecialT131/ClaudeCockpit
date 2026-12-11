// SessionSwitchHookFacts.cs – reine Fakten aus den Hooks für die Wechsel-Automatik (Unendlich-Sitzung)
// Zweck: Hält je Hauptsitzung den letzten Stop (mit rohen Array-Längen von background_tasks und session_crons), den
//        letzten Prompt nur als Prüfsumme, die letzte Arbeitszeit sowie den letzten SessionStart und
//        die letzte Verdichtung. Keine Logik darüber: Sperren, Automat und Host lesen nur Snapshot().
// Stand: 2026-12-10
using System.Security.Cryptography;
using System.Text;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Hooks;

namespace ClaudeCockpit.Core.SessionSwitch;

/// <summary>Letzter <c>Stop</c> der Hauptsitzung. <paramref name="BackgroundCount"/> und <paramref name="CronCount"/> sind die
/// rohen Array-Längen (<c>null</c> = Feld fehlt oder kein Array = unbekannt); <paramref name="CronPromptHashes"/> die
/// Prüfsummen der Prompts aus <c>session_crons</c> (nie der Text).</summary>
public sealed record StopFact(string SessionId, DateTimeOffset At, int? BackgroundCount, int? CronCount,
                              IReadOnlyList<string> CronPromptHashes);

/// <summary>Letzter <c>UserPromptSubmit</c> der Hauptsitzung nur als Prüfsumme. <paramref name="IsTaskNotification"/>:
/// Meldung einer Hintergrundaufgabe; <paramref name="IsCronPrompt"/>: Prompt einer Planung von Claude.</summary>
public sealed record PromptFact(string SessionId, DateTimeOffset At, string TextHash, bool IsTaskNotification, bool IsCronPrompt);

/// <summary><c>SessionStart</c> der Hauptsitzung; <paramref name="Source"/> (<c>startup</c>, <c>resume</c>, <c>clear</c>,
/// <c>compact</c>) ist <c>null</c>, wenn Claude sie nicht meldet.</summary>
public sealed record SessionStartFact(string SessionId, string? Source, DateTimeOffset At);

/// <summary>Stand der Fakten; <see cref="Version"/> steigt bei jeder Änderung.</summary>
public sealed record SessionSwitchFacts(long Version, StopFact? LastStop, PromptFact? LastPrompt, DateTimeOffset? LastWorkAt,
                                        SessionStartFact? LastSessionStart, SessionStartFact? LastCompact)
{
    public static SessionSwitchFacts Empty { get; } = new(0, null, null, null, null, null);
}

public sealed class SessionSwitchHookFacts
{
    private readonly object _gate = new();
    private long _version;
    private StopFact? _lastStop;
    private PromptFact? _lastPrompt;
    private DateTimeOffset? _lastWorkAt;
    private SessionStartFact? _lastSessionStart;
    private SessionStartFact? _lastCompact;

    /// <summary>Prüfsumme eines Prompts: SHA-256 (Hex, klein) der UTF-8-Bytes von <c>text.Trim()</c>.</summary>
    public static string PromptHash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes((text ?? "").Trim())));

    /// <summary>Nimmt ein Hook-Ereignis auf (Regeln im Kopf). Wirft nie.</summary>
    public void Apply(HookEvent e, string? mainSessionId)
    {
        try
        {
            if (e is null || e.Origin.IsForeign) return;
            if (e.SessionId is not { } session || mainSessionId is null || session != mainSessionId) return;
            var at = e.Received;
            lock (_gate)
            {
                var changed = false;
                switch (e.EventName)
                {
                    case "Stop":
                        if (e.AgentId is null && (_lastStop is null || at >= _lastStop.At))
                        {
                            _lastStop = new StopFact(session, at, e.BackgroundTasksRawCount, e.SessionCronsRawCount,
                                                     [.. e.SessionCrons.Select(c => PromptHash(c.Prompt))]);
                            changed = true;
                        }
                        break;
                    case "UserPromptSubmit":
                        if (_lastPrompt is null || at >= _lastPrompt.At)
                        {
                            var hash = PromptHash(e.Prompt ?? "");
                            var isCron = _lastStop is { } stop && stop.SessionId == session && stop.CronPromptHashes.Contains(hash);
                            _lastPrompt = new PromptFact(session, at, hash, TaskNotification.ParseAll(e.Prompt).Count > 0, isCron);
                            changed = true;
                        }
                        changed |= Work(at);
                        break;
                    case "PreToolUse":
                    case "PostToolUse":
                    case "SubagentStart":
                    case "PermissionRequest":
                        changed |= Work(at);
                        break;
                    case "Notification":
                        if (e.NotificationType != "idle_prompt") changed |= Work(at);
                        break;
                    case "SessionStart":
                        if (_lastSessionStart is null || at >= _lastSessionStart.At)
                        {
                            _lastSessionStart = new SessionStartFact(session, e.Source, at);
                            changed = true;
                        }
                        if (e.Source == "compact" && (_lastCompact is null || at >= _lastCompact.At))
                        {
                            _lastCompact = new SessionStartFact(session, e.Source, at);
                            changed = true;
                        }
                        break;
                }
                if (changed) _version++;
            }
        }
        catch (Exception)
        {
            // Vertrag: wirft nie; die Fakten bleiben, wie sie waren (HookSession schützt den Aufruf zusätzlich).
        }
    }

    private bool Work(DateTimeOffset at)
    {
        if (_lastWorkAt is { } last && at <= last) return false;
        _lastWorkAt = at;
        return true;
    }

    public SessionSwitchFacts Snapshot()
    {
        lock (_gate)
            return new SessionSwitchFacts(_version, _lastStop, _lastPrompt, _lastWorkAt, _lastSessionStart, _lastCompact);
    }
}
