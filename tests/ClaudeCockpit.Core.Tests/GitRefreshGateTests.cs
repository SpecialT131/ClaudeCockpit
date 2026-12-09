// GitRefreshGateTests.cs – Sperre der Abgleiche von GitService bei inaktivem Fenster (Bereich „Dateien“ der Zentrale)
// Zweck: Mit onlyWhileActive läuft kein git status, solange das Fenster
//        nicht aktiv ist – kein Takt, keine Beobachtung, keine Konfiguration, auch nicht der erste Abgleich; bei der Aktivierung
//        genau einer, sofort, wenn etwas zurückgehalten wurde. Ohne die Option (Hauptfenster, Agenten-, Vorschaufenster) ist
//        alles wie bisher: jeder Auslöser darf, und die Aktivierung gleicht entprellt ab.
// Stand: 2026-11-21
using ClaudeCockpit.Core.Git;

namespace ClaudeCockpit.Core.Tests;

public sealed class GitRefreshGateTests
{
    [Fact]
    public void Ohne_Option_wie_bisher()
    {
        var gate = new GitRefreshGate(onlyWhileActive: false);
        Assert.True(gate.Allow());                 // erster Abgleich, Beobachtung, Konfiguration: auch inaktiv
        Assert.False(gate.Held);
        Assert.Equal(GitActivation.Debounced, gate.SetActive(true));
        Assert.True(gate.Allow());
        Assert.Equal(GitActivation.None, gate.SetActive(true));     // keine Änderung
        Assert.Equal(GitActivation.None, gate.SetActive(false));
        Assert.True(gate.Allow());
        Assert.Equal(GitActivation.Debounced, gate.SetActive(true));
    }

    [Fact]
    public void Inaktiv_kein_Abgleich_bei_Aktivierung_genau_einer()
    {
        var gate = new GitRefreshGate(onlyWhileActive: true);
        Assert.False(gate.Allow());                // erster Abgleich beim Anlegen: zurückgehalten
        Assert.False(gate.Allow());                // weitere Auslöser (index geändert, Konfiguration): ebenso, gemerkt
        Assert.True(gate.Held);

        Assert.Equal(GitActivation.Now, gate.SetActive(true));      // genau ein Abgleich, sofort
        Assert.False(gate.Held);
        Assert.True(gate.Allow());                 // aktiv: Takt und Beobachtung wie bisher

        Assert.Equal(GitActivation.None, gate.SetActive(false));
        Assert.Equal(GitActivation.Debounced, gate.SetActive(true));   // nichts zurückgehalten: der Abgleich der Aktivierung
        Assert.Equal(GitActivation.None, gate.SetActive(false));
        Assert.False(gate.Allow());
        Assert.Equal(GitActivation.Now, gate.SetActive(true));
        Assert.Equal(GitActivation.None, gate.SetActive(true));
    }
}
