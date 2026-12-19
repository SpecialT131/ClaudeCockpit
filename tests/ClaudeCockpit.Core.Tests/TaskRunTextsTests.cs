// TaskRunTextsTests.cs – Lauf-Sätze und gepinnte Sätze
// Zweck: Die fünf gepinnten deutschen Sätze (TaskRunLegacy) stehen wörtlich wie in HostTexts auf main (sie stehen in gespeicherten
//        run.json); TaskRunTexts.De gibt sie zurück; die Fassaden von HostTexts sind gleich TaskRunTexts.Current (De und En);
//        das englische Profil trägt keine deutschen Zeichen.
// Stand: 2026-12-19
using System.Globalization;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class TaskRunTextsTests
{
    private static IDisposable Use(UiLanguage language) =>
        UiText.Use(language, new CultureInfo(language == UiLanguage.En ? "en-US" : "de-DE"));

    [Fact]
    public void Gepinnte_Saetze_wortgleich()   // Literale aus main (HostTexts.cs:807–836)
    {
        Assert.Equal("Von Claude geändert – erst im Fenster „Aufgaben“ prüfen und aktivieren.", TaskRunLegacy.NeedsReview);
        Assert.Equal("Von Claude geändert – erst im Fenster „Aufgaben“ prüfen und fortsetzen.", TaskRunLegacy.NeedsReviewBefore);
        Assert.Equal(
            "Claude hat die Aufgabe inzwischen erneut geändert – bitte den neuen Auftrag ansehen und dann aktivieren.",
            TaskRunLegacy.ReviewStale);
        Assert.Equal(
            "Claude hat die Aufgabe inzwischen erneut geändert – bitte den neuen Auftrag ansehen und dann fortsetzen.",
            TaskRunLegacy.ReviewStaleBefore);
        Assert.Equal(
            "Claude hat den Auftrag nach diesem Lauf geändert – bitte den neuen Auftrag ansehen und die Aufgabe erneut starten oder die Regel im Formular eintragen.",
            TaskRunLegacy.AllowStale);
        Assert.Equal(TaskRunLegacy.NeedsReviewBefore, HostTexts.TaskNeedsReviewBefore);
        Assert.Equal(TaskRunLegacy.ReviewStaleBefore, HostTexts.TaskReviewStaleBefore);
    }

    [Fact]
    public void Deutsch_gibt_die_gepinnten_Saetze()
    {
        using var _ = Use(UiLanguage.De);
        var texts = TaskRunTexts.Current;
        Assert.Equal(TaskRunLegacy.NeedsReview, texts.NeedsReview);
        Assert.Equal(TaskRunLegacy.ReviewStale, texts.ReviewStale);
        Assert.Equal(TaskRunLegacy.AllowStale, texts.AllowStale);
        Assert.Equal("Erst prüfen und aktivieren – Claude hat den Auftrag geändert.", texts.CentralNeedsReview);
        Assert.Equal(TaskRunLegacy.ReviewStale, texts.CentralReviewStale);
        Assert.Same(TaskRunTexts.German, texts);
    }

    [Fact]
    public void Englisch_waehlt_die_englische_Instanz()
    {
        using var _ = Use(UiLanguage.En);
        Assert.Same(TaskRunTexts.English, TaskRunTexts.Current);
        Assert.NotEqual(TaskRunTexts.German.ReviewStale, TaskRunTexts.English.ReviewStale);
    }

    [Fact]
    public void TaskRunTexts_englisch_ohne_deutsche_Zeichen()
    {
        var en = TaskRunTexts.English;
        var all = new[]
        {
            en.NeedsReview, en.CentralNeedsReview, en.ReviewStale, en.CentralReviewStale, en.AllowStale, en.RulesNotSaved,
            en.ForcedStopped, en.ForcedTimeLimit, en.Missed(1), en.Missed(3), en.RulesRejected("x"), en.StartFailed(2, "claude.exe"),
        };
        foreach (var text in all)
        {
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.DoesNotContain(text, c => "äöüßÄÖÜ„“".Contains(c));
        }
        Assert.DoesNotContain("Tasks window", en.CentralNeedsReview);
        Assert.DoesNotContain("Tasks window", en.CentralReviewStale);
    }

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void Fassaden_gleich_TaskRunTexts(UiLanguage language)
    {
        using var _ = Use(language);
        var texts = TaskRunTexts.Current;
        Assert.Equal(texts.NeedsReview, HostTexts.TaskNeedsReview);
        Assert.Equal(texts.CentralNeedsReview, HostTexts.CentralTaskNeedsReview);
        Assert.Equal(texts.ReviewStale, HostTexts.TaskReviewStale);
        Assert.Equal(texts.CentralReviewStale, HostTexts.CentralTaskReviewStale);
        Assert.Equal(texts.AllowStale, HostTexts.TaskAllowStale);
    }

    // ── Gründe von launchRejected ──

    private static Dictionary<string, string> V(params string[] kv)
    {
        var d = new Dictionary<string, string>();
        for (var i = 0; i < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
        return d;
    }

    [Fact]
    public void LaunchRejected_englisch_je_Grund_ohne_deutsche_Zeichen()
    {
        using var _ = Use(UiLanguage.En);
        var t = TaskRunTexts.Current;
        Assert.Equal("Invalid task: model: Bad.", t.TaskInvalid("model", "Bad."));
        Assert.Equal("Invalid task: model: Bad.", t.LaunchRejected("taskInvalid", V("field", "model", "check", "Bad.")));
        Assert.Equal("claude.exe not found", t.LaunchRejected("claudeNotFound", null));
        Assert.Equal("Command line too long (33,000 characters, at most 32,000)", t.LaunchRejected("commandTooLong", V("length", "33000")));
        foreach (var (reason, values) in new (string, Dictionary<string, string>?)[]
        {
            ("forbiddenValue", null), ("testNotExe", null), ("cmdOnly", null),
            ("folderNotAllowed", V("folder", "C:/x")), ("folderMissing", V("folder", "C:/x")),
        })
        {
            var text = t.LaunchRejected(reason, values);
            Assert.NotNull(text);
            Assert.DoesNotContain(text!, c => "äöüß„“".Contains(c));
        }
    }

    [Fact]
    public void LaunchRejected_null_bei_unbekanntem_Grund_oder_fehlendem_Wert()
    {
        using var _ = Use(UiLanguage.De);
        var t = TaskRunTexts.Current;
        Assert.Null(t.LaunchRejected("later", null));
        Assert.Null(t.LaunchRejected("folderMissing", null));
        Assert.Null(t.LaunchRejected("folderMissing", V("other", "x")));
        Assert.Null(t.LaunchRejected("taskInvalid", V("field", "x")));
        Assert.Null(t.LaunchRejected("commandTooLong", V("length", "abc")));
    }
}
