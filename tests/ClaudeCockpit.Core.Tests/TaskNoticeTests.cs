// TaskNoticeTests.cs – Banner nach Fläche
// Zweck: TaskNotice bildet den Satz erst beim Lesen und je Fläche (Fenster „Aufgaben“ oder Zentrale): ein fertiger Text bleibt
//        unverändert, „bitte prüfen“ zeigt in der Zentrale keinen Satz mit Fenster, „erneut geändert“ hat je Fläche seinen Satz,
//        rulesRejected gibt den Fehlertext roh zurück (wie AutoTaskRunPolicy.AllowRules); RunNowCheck liefert den Code.
// Stand: 2026-12-19
using System.Globalization;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class TaskNoticeTests
{
    private static IDisposable English() => UiText.Use(UiLanguage.En, new CultureInfo("en-US"));

    [Fact]
    public void Zentrale_Banner_englisch_ohne_Fenster()
    {
        using var _ = English();
        var central = TaskNotice.Of(AutoTaskRunNote.NeedsReview()).For(NoteSurface.Central);
        Assert.Equal(TaskRunTexts.Current.CentralNeedsReview, central);
        Assert.DoesNotContain("Tasks window", central);
        Assert.Contains("Tasks window", TaskNotice.Of(AutoTaskRunNote.NeedsReview()).For(NoteSurface.Window));
    }

    [Fact]
    public void Zentrale_Banner_deutsch_wie_bisher()
    {
        var needsReview = TaskNotice.Of(AutoTaskRunNote.NeedsReview());
        Assert.Equal("Erst prüfen und aktivieren – Claude hat den Auftrag geändert.", needsReview.For(NoteSurface.Central));
        Assert.Equal(TaskRunLegacy.NeedsReview, needsReview.For(NoteSurface.Window));
        Assert.Equal(
            "Claude hat die Aufgabe inzwischen erneut geändert – bitte den neuen Auftrag ansehen und dann aktivieren.",
            TaskNotice.ReviewStaleNotice.For(NoteSurface.Central));
        Assert.Equal(TaskRunLegacy.ReviewStale, TaskNotice.ReviewStaleNotice.For(NoteSurface.Window));
    }

    [Fact]
    public void Erneut_geaendert_englisch_je_Flaeche()
    {
        using var _ = English();
        Assert.Equal(TaskRunTexts.Current.ReviewStale, TaskNotice.ReviewStaleNotice.For(NoteSurface.Window));
        Assert.Equal(TaskRunTexts.Current.CentralReviewStale, TaskNotice.ReviewStaleNotice.For(NoteSurface.Central));
        Assert.DoesNotContain(TaskNotice.ReviewStaleNotice.For(NoteSurface.Central), c => "äöüß„“".Contains(c));
    }

    [Fact]
    public void Fertiger_Text_bleibt_unveraendert()
    {
        var notice = TaskNotice.Of("Ein fertiger Satz.");
        Assert.Equal("Ein fertiger Satz.", notice.For(NoteSurface.Window));
        Assert.Equal("Ein fertiger Satz.", notice.For(NoteSurface.Central));
    }

    [Fact]
    public void Hinweis_AllowStale_und_Missed_ueber_AutoTaskRunNotes()
    {
        foreach (var language in new[] { UiLanguage.De, UiLanguage.En })
        {
            using var _ = UiText.Use(language, new CultureInfo(language == UiLanguage.En ? "en-US" : "de-DE"));
            foreach (var note in new[] { AutoTaskRunNote.AllowStale(), AutoTaskRunNote.Missed(2)! })
            {
                Assert.Equal(AutoTaskRunNotes.Text(note, NoteSurface.Window), TaskNotice.Of(note).For(NoteSurface.Window));
                Assert.Equal(AutoTaskRunNotes.Text(note, NoteSurface.Central), TaskNotice.Of(note).For(NoteSurface.Central));
            }
        }
    }

    [Fact]
    public void RulesRejected_roh_wie_AllowRules()
    {
        foreach (var language in new[] { UiLanguage.De, UiLanguage.En })
        {
            using var _ = UiText.Use(language, new CultureInfo(language == UiLanguage.En ? "en-US" : "de-DE"));
            var note = AutoTaskRunNote.RulesRejected("Höchstens 100 Regeln.");
            Assert.Equal("Höchstens 100 Regeln.", TaskNotice.Of(note).For(NoteSurface.Window));
            Assert.Equal("Höchstens 100 Regeln.", TaskNotice.Of(note).For(NoteSurface.Central));
        }
    }

    [Fact]
    public void RulesRejected_ohne_Wert_ist_leer()
    {
        Assert.Equal("", TaskNotice.Of(new AutoTaskRunNote(AutoTaskRunNoteCodes.RulesRejected, null)).For(NoteSurface.Window));
    }

    [Fact]
    public void Null_wird_abgelehnt()
    {
        Assert.Throws<ArgumentNullException>(() => TaskNotice.Of((string)null!));
        Assert.Throws<ArgumentNullException>(() => TaskNotice.Of((AutoTaskRunNote)null!));
    }
}
