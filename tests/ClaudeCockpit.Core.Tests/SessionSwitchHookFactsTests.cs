// SessionSwitchHookFactsTests.cs – Hook-Fakten der Wechsel-Automatik (SessionSwitchHookFacts)
// Zweck: letzter Stop der Hauptsitzung mit rohen Array-Längen,
//        letzter Prompt nur als Prüfsumme, Arbeitszeit, SessionStart/Verdichtung; Task-Meldungen und Prompts
//        der eigenen Planungen sind markiert; Fremde, andere Sitzungen und Agenten wirken nie.
// Stand: 2026-12-10
using ClaudeCockpit.Core.SessionSwitch;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionSwitchHookFactsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
    private const string Main = "s1";
    private readonly SessionSwitchHookFacts _facts = new();

    private void Apply(string eventName, object payload, int seconds = 0) =>
        _facts.Apply(T.Hook(eventName, payload, T0.AddSeconds(seconds)), Main);

    [Fact]
    public void Stop_der_Hauptsitzung_mit_rohen_Längen()
    {
        Apply("Stop", new { session_id = Main, background_tasks = Array.Empty<object>(), session_crons = Array.Empty<object>() }, 5);
        var stop = _facts.Snapshot().LastStop!;
        Assert.Equal(Main, stop.SessionId);
        Assert.Equal(T0.AddSeconds(5), stop.At);
        Assert.Equal(0, stop.BackgroundCount);
        Assert.Equal(0, stop.CronCount);
        Assert.Empty(stop.CronPromptHashes);

        Apply("Stop", new { session_id = Main, background_tasks = new object[] { 1, "x" } }, 6);
        stop = _facts.Snapshot().LastStop!;
        Assert.Equal(2, stop.BackgroundCount);
        Assert.Null(stop.CronCount);
    }

    [Fact]
    public void Stop_mit_agent_id_zählt_nicht()
    {
        Apply("Stop", new { session_id = Main, agent_id = "a1", background_tasks = Array.Empty<object>() });
        Assert.Null(_facts.Snapshot().LastStop);
    }

    [Fact]
    public void Fremde_Herkunft_wirkt_nie()
    {
        _facts.Apply(T.Bg("Stop", new { session_id = Main, background_tasks = Array.Empty<object>() }), Main);
        _facts.Apply(T.Bg("UserPromptSubmit", new { session_id = Main, prompt = "hallo" }), Main);
        _facts.Apply(T.Bg("SessionStart", new { session_id = Main, source = "startup" }), Main);
        var s = _facts.Snapshot();
        Assert.Equal(SessionSwitchFacts.Empty, s);
    }

    [Fact]
    public void Andere_Sitzung_wirkt_nie()
    {
        Apply("Stop", new { session_id = "s2", background_tasks = Array.Empty<object>() });
        Apply("PreToolUse", new { session_id = "s2" });
        Apply("PreToolUse", new { tool_name = "Bash" });
        _facts.Apply(T.Hook("Stop", new { session_id = Main }), null);
        Assert.Equal(SessionSwitchFacts.Empty, _facts.Snapshot());
    }

    [Fact]
    public void TaskNotification_ist_markiert()
    {
        Apply("UserPromptSubmit", new { session_id = Main, prompt = "  <task-notification>\n<task-id>b1</task-id>\n</task-notification>" }, 3);
        var s = _facts.Snapshot();
        Assert.True(s.LastPrompt!.IsTaskNotification);
        Assert.Equal(T0.AddSeconds(3), s.LastWorkAt);

        Apply("UserPromptSubmit", new
        {
            session_id = Main,
            prompt = "[SYSTEM NOTIFICATION - NOT USER INPUT]\nZeile zwei.\nZeile drei.\n\n<task-notification>\n<task-id>b1</task-id>\n</task-notification>",
        }, 4);
        Assert.True(_facts.Snapshot().LastPrompt!.IsTaskNotification);

        Apply("UserPromptSubmit", new
        {
            session_id = Main,
            prompt = "Schau dir das an:\n<task-notification>\n<task-id>b1</task-id>\n</task-notification>",
        }, 5);
        Assert.False(_facts.Snapshot().LastPrompt!.IsTaskNotification);
    }

    [Fact]
    public void Prompt_nur_als_Prüfsumme()
    {
        Assert.Equal(SessionSwitchHookFacts.PromptHash("weiter"), SessionSwitchHookFacts.PromptHash("  weiter "));
        Assert.NotEqual(SessionSwitchHookFacts.PromptHash("weiter"), SessionSwitchHookFacts.PromptHash("anders"));
        Apply("Stop", new
        {
            session_id = Main,
            session_crons = new object[] { new { id = "c1", prompt = "prüfe den Build", recurring = true, schedule = "0 * * * *" } },
        }, 1);
        Apply("UserPromptSubmit", new { session_id = Main, prompt = "  weiter " }, 2);
        var text = _facts.Snapshot().ToString();
        Assert.DoesNotContain("weiter", text);
        Assert.DoesNotContain("prüfe den Build", text);
        Assert.Equal(SessionSwitchHookFacts.PromptHash("weiter"), _facts.Snapshot().LastPrompt!.TextHash);
    }

    [Fact]
    public void Cron_Prompt_ist_markiert()
    {
        var crons = new object[] { new { id = "c1", prompt = "prüfe den Build", recurring = true, schedule = "0 * * * *" } };
        Apply("Stop", new { session_id = Main, session_crons = crons }, 1);
        Assert.Single(_facts.Snapshot().LastStop!.CronPromptHashes);
        Apply("UserPromptSubmit", new { session_id = Main, prompt = "  prüfe den Build " }, 2);
        var s = _facts.Snapshot();
        Assert.True(s.LastPrompt!.IsCronPrompt);
        Assert.False(s.LastPrompt.IsTaskNotification);
        Assert.Equal(T0.AddSeconds(2), s.LastWorkAt);

        Apply("UserPromptSubmit", new { session_id = Main, prompt = "etwas anderes" }, 3);
        Assert.False(_facts.Snapshot().LastPrompt!.IsCronPrompt);

        var other = new SessionSwitchHookFacts();
        other.Apply(T.Hook("UserPromptSubmit", new { session_id = Main, prompt = "prüfe den Build" }, T0), Main);
        Assert.False(other.Snapshot().LastPrompt!.IsCronPrompt);
    }

    [Fact]
    public void Arbeitsereignisse_setzen_LastWorkAt()
    {
        var events = new (string Name, object Payload)[]
        {
            ("PreToolUse", new { session_id = Main }),
            ("PostToolUse", new { session_id = Main }),
            ("SubagentStart", new { session_id = Main, agent_id = "a1" }),
            ("PermissionRequest", new { session_id = Main }),
            ("Notification", new { session_id = Main, notification_type = "permission_prompt" }),
        };
        var seconds = 1;
        foreach (var (name, payload) in events)
        {
            Apply(name, payload, seconds);
            Assert.Equal(T0.AddSeconds(seconds), _facts.Snapshot().LastWorkAt);
            seconds++;
        }
        Apply("Notification", new { session_id = Main, notification_type = "idle_prompt" }, 99);
        Assert.Equal(T0.AddSeconds(seconds - 1), _facts.Snapshot().LastWorkAt);
    }

    [Fact]
    public void SessionStart_compact_wird_gemerkt()
    {
        Apply("SessionStart", new { session_id = Main, source = "startup" }, 1);
        var s = _facts.Snapshot();
        Assert.Equal("startup", s.LastSessionStart!.Source);
        Assert.Null(s.LastCompact);
        Apply("SessionStart", new { session_id = Main, source = "compact" }, 2);
        s = _facts.Snapshot();
        Assert.Equal("compact", s.LastSessionStart!.Source);
        Assert.Equal(T0.AddSeconds(2), s.LastCompact!.At);
        Apply("SessionStart", new { session_id = Main }, 3);
        s = _facts.Snapshot();
        Assert.Null(s.LastSessionStart!.Source);
        Assert.Equal(T0.AddSeconds(3), s.LastSessionStart.At);
        Assert.Equal(T0.AddSeconds(2), s.LastCompact!.At);
        foreach (var source in new[] { "resume", "clear" })
        {
            Apply("SessionStart", new { session_id = Main, source }, 4);
            Assert.Equal(source, _facts.Snapshot().LastSessionStart!.Source);
        }
    }

    [Fact]
    public void Jüngste_Zeit_gewinnt()
    {
        Apply("Stop", new { session_id = Main, background_tasks = Array.Empty<object>() }, 10);
        Apply("PreToolUse", new { session_id = Main }, 10);
        var before = _facts.Snapshot();
        Apply("Stop", new { session_id = Main, background_tasks = new object[] { new { id = "b1" } } }, 5);
        Apply("PreToolUse", new { session_id = Main }, 5);
        Apply("UserPromptSubmit", new { session_id = Main, prompt = "alt" }, 6);
        Assert.Equal(before.LastStop, _facts.Snapshot().LastStop);
        Assert.Equal(before.LastWorkAt, _facts.Snapshot().LastWorkAt);
        Assert.Equal(before.Version + 1, _facts.Snapshot().Version);   // nur der Prompt (LastPrompt war noch leer)
    }

    [Fact]
    public void Version_steigt_je_Änderung()
    {
        var v0 = _facts.Snapshot().Version;
        Apply("Stop", new { session_id = Main }, 1);
        var v1 = _facts.Snapshot().Version;
        Assert.True(v1 > v0);
        Apply("PreToolUse", new { session_id = Main }, 2);
        var v2 = _facts.Snapshot().Version;
        Assert.True(v2 > v1);
        Apply("PreToolUse", new { session_id = "s2" }, 3);
        Apply("Stop", new { session_id = Main, agent_id = "a" }, 3);
        Assert.Equal(v2, _facts.Snapshot().Version);
    }
}
