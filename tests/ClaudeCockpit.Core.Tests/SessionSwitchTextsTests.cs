// SessionSwitchTextsTests.cs – Texte des Sitzungswechsels in beiden Sprachen
// Zweck: Deutsch wortgleich wie festgelegt, Englisch ohne deutsche Zeichen, nichts leer.
// Stand: 2026-12-10
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionSwitchTextsTests
{
    private const string GermanChars = "äöüÄÖÜß„“";

    private static string[] All(SessionSwitchTexts t) =>
    [
        t.DefaultPrompt, t.Title, t.Switched(1, 3), t.SwitchedNow, t.PausedMaxInRow(3), t.PausedLoop(12), t.PausedFailed(4),
        t.PausedCancelled, t.PausedInput,
    ];

    [Fact]
    public void SessionSwitchTexts_de_en_vollständig()
    {
        using (UiText.Use(UiLanguage.De))
        {
            var t = SessionSwitchTexts.Current;
            foreach (var s in All(t)) Assert.False(string.IsNullOrWhiteSpace(s));
            Assert.Equal("weiter", t.DefaultPrompt);
            Assert.Equal("Sitzungswechsel", t.Title);
            Assert.Equal("Sitzung gewechselt (1 von 3 in Folge)", t.Switched(1, 3));
            Assert.Equal("Sitzung gewechselt", t.SwitchedNow);
            Assert.Equal("3 Wechsel in Folge ohne deine Eingabe", t.PausedMaxInRow(3));
            Assert.Equal("Neue Sitzung schon bei 12 % – möglicher Kreislauf", t.PausedLoop(12));
            Assert.Equal("Schritt 4 ohne Ergebnis – bitte im Terminal prüfen", t.PausedFailed(4));
            Assert.Equal("Sitzungswechsel abgebrochen", t.PausedCancelled);
            Assert.Equal("Sitzungswechsel angehalten – Eingabe im Terminal", t.PausedInput);
        }
        using (UiText.Use(UiLanguage.En))
        {
            var t = SessionSwitchTexts.Current;
            foreach (var s in All(t))
            {
                Assert.False(string.IsNullOrWhiteSpace(s));
                Assert.True(s.IndexOfAny(GermanChars.ToCharArray()) < 0, s);
            }
            Assert.Equal("continue", t.DefaultPrompt);
            Assert.Equal("Session switch", t.Title);
            Assert.Equal("Session switched (1 of 3 in a row)", t.Switched(1, 3));
            Assert.Equal("Session switched", t.SwitchedNow);
            Assert.Equal("3 switches in a row without your input", t.PausedMaxInRow(3));
            Assert.Equal("New session already at 12% – possible loop", t.PausedLoop(12));
            Assert.Equal("Step 4 had no result – please check the terminal", t.PausedFailed(4));
            Assert.Equal("Session switch cancelled", t.PausedCancelled);
            Assert.Equal("Session switch paused – input in the terminal", t.PausedInput);
        }
    }
}
