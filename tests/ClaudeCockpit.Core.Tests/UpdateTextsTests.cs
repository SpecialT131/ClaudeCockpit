// UpdateTextsTests.cs – Texte der Update-Benachrichtigung in beiden Sprachen
// Zweck: Deutsch wortgleich wie festgelegt, Englisch ohne deutsche Zeichen, nichts leer,
//        Platzhalter ersetzt.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateTextsTests
{
    private const string GermanChars = "äöüÄÖÜß„“";

    private static string[] All(UpdateTexts t) => [t.ReadyTitle("1.5.1"), t.ReadyBody, t.UntrustedTitle("1.5.1"), t.UntrustedBody, t.AutoCheckNotSaved("x")];

    [Fact]
    public void UpdateTexts_de_en_vollständig()
    {
        using (UiText.Use(UiLanguage.De))
        {
            var t = UpdateTexts.Current;
            foreach (var s in All(t))
            {
                Assert.False(string.IsNullOrWhiteSpace(s));
                Assert.DoesNotContain("{", s, StringComparison.Ordinal);
            }
            Assert.Equal("Update auf Claude Cockpit 1.5.1 bereit", t.ReadyTitle("1.5.1"));
            Assert.Equal("Klicken für Einzelheiten. Installiert wird erst, wenn du es wählst.", t.ReadyBody);
            Assert.Equal("Update 1.5.1 nicht vertrauenswürdig", t.UntrustedTitle("1.5.1"));
            Assert.Equal("Die Signatur passt nicht. Es wurde nichts installiert.", t.UntrustedBody);
            Assert.Equal("Die Einstellung „Automatisch nach Updates suchen“ wurde nicht gespeichert (x).", t.AutoCheckNotSaved("x"));
        }
        using (UiText.Use(UiLanguage.En))
        {
            var t = UpdateTexts.Current;
            foreach (var s in All(t))
            {
                Assert.False(string.IsNullOrWhiteSpace(s));
                Assert.DoesNotContain("{", s, StringComparison.Ordinal);
                Assert.True(s.IndexOfAny(GermanChars.ToCharArray()) < 0, s);
            }
            Assert.Equal("Update to Claude Cockpit 1.5.1 ready", t.ReadyTitle("1.5.1"));
            Assert.Equal("Click for details. Nothing is installed until you choose to.", t.ReadyBody);
            Assert.Equal("Update 1.5.1 not trusted", t.UntrustedTitle("1.5.1"));
            Assert.Equal("The signature does not match. Nothing was installed.", t.UntrustedBody);
            Assert.Equal("The \"Check for updates automatically\" setting could not be saved (x).", t.AutoCheckNotSaved("x"));
        }
    }

    [Fact]
    public void Helfer_Texte_de_en_vollständig_Gründe_für_jeden_Wert()
    {
        foreach (var lang in new[] { UiLanguage.De, UiLanguage.En })
            using (UiText.Use(lang))
            {
                var t = UpdateTexts.Current;
                string[] fixedTexts =
                [
                    t.InstallingTitle, t.InstallingBody, t.InstalledTitle("1.6.1"), t.InstalledBody, t.FailedTitle("1.6.1"),
                    t.StartDivertedTitle, t.StartDivertedBody, t.InstalledMessage("1.6.1"),
                    t.NothingStarted("Grund", @"C:\l\cockpit-update.log"),
                ];
                foreach (var s in fixedTexts) Assert.False(string.IsNullOrWhiteSpace(s));
                Assert.Contains("1.6.1", t.InstalledTitle("1.6.1"), StringComparison.Ordinal);
                Assert.Contains("1.6.1", t.FailedTitle("1.6.1"), StringComparison.Ordinal);
                Assert.Contains(@"C:\l\cockpit-update.log", t.NothingStarted("Grund", @"C:\l\cockpit-update.log"), StringComparison.Ordinal);
                foreach (var reason in Enum.GetValues<ClaudeCockpit.Core.Update.UpdateInstallReason>())
                {
                    var text = t.Reason(reason, null);
                    Assert.False(string.IsNullOrWhiteSpace(text), reason.ToString());
                    Assert.DoesNotContain("{", text, StringComparison.Ordinal);
                    if (lang == UiLanguage.En) Assert.True(text.IndexOfAny(GermanChars.ToCharArray()) < 0, text);
                }
                Assert.Contains("Ordner", t.Reason(ClaudeCockpit.Core.Update.UpdateInstallReason.WindowsDidNotClose, "Ordner"), StringComparison.Ordinal);
                Assert.DoesNotContain("Ordner", t.Reason(ClaudeCockpit.Core.Update.UpdateInstallReason.WindowsDidNotClose, null), StringComparison.Ordinal);
            }
        using (UiText.Use(UiLanguage.De))
        {
            var t = UpdateTexts.Current;
            Assert.Equal("Fenster Alpha ließ sich nicht schließen", t.Reason(ClaudeCockpit.Core.Update.UpdateInstallReason.WindowsDidNotClose, "Alpha"));
            Assert.Equal("Ein Fenster ließ sich nicht schließen", t.Reason(ClaudeCockpit.Core.Update.UpdateInstallReason.WindowsDidNotClose, null));
            Assert.Equal("Setup brauchte länger als 10 Minuten", t.Reason(ClaudeCockpit.Core.Update.UpdateInstallReason.SetupTimeout, null));
            Assert.Equal("Unbekannter Fehler (siehe Protokoll)", t.Reason(ClaudeCockpit.Core.Update.UpdateInstallReason.Unknown, null));
        }
    }
}
