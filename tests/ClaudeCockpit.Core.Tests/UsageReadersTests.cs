// UsageReadersTests.cs – Seiten, die den Bericht des Reiters „Nutzung“ lesen, und die Übergabe beim Ab- und Andocken
//                        (UsageReaders)
// Zweck: Der UsageReportService liest nur, solange eine
//        Seite den Reiter offen hat. Beim Abdocken schließt die Hauptseite ihren Reiter ohne usage-close; der Host gibt
//        den Zustand „offen“ lückenlos an das Fenster weiter (nie zweimal offen, kein „zu“ dazwischen, also kein Abbruch
//        und kein neues Nachlesen), beim Andocken umgekehrt. ✕ des Fensters schließt den Reiter (wie usage-close). Die
//        Entscheidungen beim Schließen und Andocken trifft PreviewWindowRules (dieselben Regeln wie für Vorschaufenster).
// Stand: 2026-11-26
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public class UsageReadersTests
{
    private const string Main = UsageReaders.MainPage;
    private const string Window = UsageReaders.WindowPage;

    private sealed class Sink : IBridgeSink
    {
        public List<string> Sent { get; } = [];
        public void Send(string json) => Sent.Add(json);
    }

    [Fact]
    public void Seiten_heissen_main_und_window()
    {
        Assert.Equal("main", Main);
        Assert.Equal("window", Window);
    }

    [Fact]
    public void Erste_Seite_beginnt_letzte_beendet()
    {
        var readers = new UsageReaders();
        var main = new Sink();
        Assert.Equal(UsageReadChange.Started, readers.Open(Main, main));
        Assert.True(readers.IsOpen(Main));
        Assert.Equal(UsageReadChange.Stopped, readers.Close(Main));
        Assert.Equal(0, readers.Count);
        Assert.Equal(UsageReadChange.None, readers.Close(Main));   // schon zu: nichts
    }

    [Fact]
    public void Zweites_Oeffnen_derselben_Seite_ersetzt_nur_die_Senke()
    {
        var readers = new UsageReaders();
        var first = new Sink();
        var second = new Sink();
        Assert.Equal(UsageReadChange.Started, readers.Open(Main, first));
        Assert.Equal(UsageReadChange.None, readers.Open(Main, second));   // nicht zweimal offen
        Assert.Equal(1, readers.Count);
        Assert.Same(second, Assert.Single(readers.Sinks));
    }

    [Fact]
    public void Abdocken_gibt_offen_ohne_Pause_an_das_Fenster()
    {
        var readers = new UsageReaders();
        readers.Open(Main, new Sink());

        // Die Hauptseite schließt ihren Reiter ohne usage-close; der Host überträgt: kein Stopped (kein Abbruch, Dateien
        // bleiben offen, kein neues Nachlesen), kein Started (nicht zweimal offen).
        Assert.Equal(UsageReadChange.None, readers.Transfer(Main, Window));
        Assert.False(readers.IsOpen(Main));
        Assert.True(readers.IsOpen(Window));
        Assert.Equal(1, readers.Count);
        Assert.Empty(readers.Sinks);   // bis zum Handschlag der Seite des Fensters keine Senke: Berichte fallen weg

        // Handschlag der Seite des Fensters (usage-ready): erst jetzt eine Senke, wieder ohne Start.
        var window = new Sink();
        Assert.Equal(UsageReadChange.None, readers.Open(Window, window));
        Assert.Same(window, Assert.Single(readers.Sinks));
    }

    [Fact]
    public void Spaetes_usage_close_der_Hauptseite_nach_dem_Abdocken_aendert_nichts()
    {
        var readers = new UsageReaders();
        readers.Open(Main, new Sink());
        readers.Transfer(Main, Window);
        Assert.Equal(UsageReadChange.None, readers.Close(Main));   // z. B. Schließen im selben Augenblick wie „Abdocken“
        Assert.True(readers.IsOpen(Window));
        // Ebenso ein Neuladen der Hauptseite (PageUnloading → Close(main)).
        Assert.Equal(UsageReadChange.None, readers.Close(Main));
        Assert.Equal(1, readers.Count);
    }

    [Fact]
    public void Abdocken_ohne_offenen_Reiter_der_Hauptseite_beginnt_zu_lesen()
    {
        // Etwa nach einem Neuladen der Hauptseite während des Wartens auf das Loslassen der Eingabetaste: Das Fenster
        // zeigt den Reiter, also wird gelesen.
        var readers = new UsageReaders();
        Assert.Equal(UsageReadChange.Started, readers.Transfer(Main, Window));
        Assert.True(readers.IsOpen(Window));
    }

    [Fact]
    public void Zweites_Abdocken_behaelt_die_Senke_des_Fensters()
    {
        // Doppelklick auf „⧉ Abdocken“: Das zweite usage-undock holt nur das vorhandene Fenster nach vorn; seine Seite
        // bekommt weiter Berichte.
        var readers = new UsageReaders();
        readers.Open(Main, new Sink());
        readers.Transfer(Main, Window);
        var window = new Sink();
        readers.Open(Window, window);
        Assert.Equal(UsageReadChange.None, readers.Transfer(Main, Window, new Sink()));
        Assert.Same(window, Assert.Single(readers.Sinks));
    }

    [Fact]
    public void Andocken_gibt_offen_ohne_Pause_an_die_Hauptseite_zurueck()
    {
        var readers = new UsageReaders();
        readers.Open(Main, new Sink());
        readers.Transfer(Main, Window);
        readers.Open(Window, new Sink());

        // usage-dock → PreviewWindowRules.DockRefusal null → Transfer mit der Senke der Hauptseite.
        Assert.Null(PreviewWindowRules.DockRefusal(cockpitClosing: false, windowOpen: true, windowDocked: false, registered: true, mainPageLoaded: true));
        var main = new Sink();
        Assert.Equal(UsageReadChange.None, readers.Transfer(Window, Main, main));
        Assert.False(readers.IsOpen(Window));
        Assert.Same(main, Assert.Single(readers.Sinks));

        // Die Hauptseite öffnet ihren Reiter auf usage-docked-in und schickt usage-open: nicht zweimal offen.
        var reopened = new Sink();
        Assert.Equal(UsageReadChange.None, readers.Open(Main, reopened));
        Assert.Same(reopened, Assert.Single(readers.Sinks));
        // Das angedockte Fenster schließt danach (Closed): PreviewWindowRules.Closed → None, nichts am Reiter.
        Assert.Equal(PreviewWindowClosedAction.None, PreviewWindowRules.Closed(closingPreviews: false, windowDocked: true, registered: true));
        Assert.True(readers.IsOpen(Main));
    }

    [Fact]
    public void Andocken_ohne_geladene_Hauptseite_bleibt_im_Fenster()
    {
        Assert.Equal(PreviewWindowRules.MainPageNotLoaded,
            PreviewWindowRules.DockRefusal(cockpitClosing: false, windowOpen: true, windowDocked: false, registered: true, mainPageLoaded: false));
        Assert.Equal(PreviewWindowRules.WindowGone,
            PreviewWindowRules.DockRefusal(cockpitClosing: false, windowOpen: true, windowDocked: true, registered: true, mainPageLoaded: true));
        Assert.Equal(PreviewWindowRules.CockpitClosing,
            PreviewWindowRules.DockRefusal(cockpitClosing: true, windowOpen: true, windowDocked: false, registered: true, mainPageLoaded: true));
    }

    [Fact]
    public void X_des_Fensters_schliesst_den_Reiter()
    {
        var readers = new UsageReaders();
        readers.Open(Main, new Sink());
        readers.Transfer(Main, Window);
        readers.Open(Window, new Sink());

        // ✕ (ohne Andocken): CloseTab → wie usage-close des Fensters; die letzte Seite beendet das Lesen.
        Assert.Equal(PreviewWindowClosedAction.CloseTab, PreviewWindowRules.Closed(closingPreviews: false, windowDocked: false, registered: true));
        Assert.Equal(UsageReadChange.Stopped, readers.Close(Window));
        Assert.Equal(0, readers.Count);
    }

    [Fact]
    public void Fehler_vor_dem_ersten_Handschlag_dockt_zurueck()
    {
        var readers = new UsageReaders();
        readers.Open(Main, new Sink());
        readers.Transfer(Main, Window);

        // Das Fenster schloss nach einem eigenen Fehler vor seinem Handschlag, die Hauptseite ist geladen: DockBack →
        // zurück an die Hauptseite (usage-docked-in), ohne Pause.
        Assert.Equal(PreviewWindowClosedAction.DockBack,
            PreviewWindowRules.Closed(closingPreviews: false, windowDocked: false, registered: true, failedBeforeReady: true, mainPageLoaded: true));
        var main = new Sink();
        Assert.Equal(UsageReadChange.None, readers.Transfer(Window, Main, main));
        Assert.Same(main, Assert.Single(readers.Sinks));

        // Ohne geladene Hauptseite schließt der Reiter wie mit ✕.
        Assert.Equal(PreviewWindowClosedAction.CloseTab,
            PreviewWindowRules.Closed(closingPreviews: false, windowDocked: false, registered: true, failedBeforeReady: true, mainPageLoaded: false));
    }

    [Fact]
    public void Beenden_schliesst_das_Fenster_ohne_Uebergabe()
    {
        var readers = new UsageReaders();
        readers.Transfer(Main, Window);
        Assert.Equal(PreviewWindowClosedAction.WithCockpit, PreviewWindowRules.Closed(closingPreviews: true, windowDocked: false, registered: true));
        readers.Clear();   // UsageReportService.Stop
        Assert.Equal(0, readers.Count);
        Assert.Empty(readers.Sinks);
    }

    [Fact]
    public void Uebergabe_auf_sich_selbst_aendert_nichts()
    {
        var readers = new UsageReaders();
        var window = new Sink();
        readers.Open(Window, window);
        Assert.Equal(UsageReadChange.None, readers.Transfer(Window, Window, new Sink()));
        Assert.Same(window, Assert.Single(readers.Sinks));
    }

    [Fact]
    public void Leere_Seitennamen_werfen()
    {
        var readers = new UsageReaders();
        Assert.Throws<ArgumentException>(() => readers.Open("", new Sink()));
        Assert.Throws<ArgumentNullException>(() => readers.Open(Main, null!));
        Assert.Throws<ArgumentException>(() => readers.Close(""));
        Assert.Throws<ArgumentException>(() => readers.Transfer(Main, ""));
        Assert.Throws<ArgumentException>(() => readers.Transfer("", Window));
    }
}
