// ArtifactCatalogScheduleTests.cs – wann der Dienst des Artefakt-Verzeichnisses Claudes Protokolle liest
// Zweck: Nur sichtbar; beim Sichtbarwerden sofort, danach erst 60 s nach dem Ende des letzten Laufs; jedes neue Sichtbarwerden
//        liest sofort wieder; Wartezeit bis zur nächsten Fälligkeit; Zurücksetzen bei einem anderen Projekt; Anteil der
//        gelesenen Bytes für „liest nach … ‹p› %“; Fortschritt an die Seite höchstens 4/s und nur bei neuem Anteil. Protokoll des ersten Laufs und der Folgeläufe, Sperre nach Fehlern 10 s bis 5 min.
//        ein 60-s-Lauf zeigt „liest nach …“ erst nach 500 ms, die Liste geht nur bei
//        Änderung; minimiertes Hauptfenster gilt als nicht sichtbar.
// Stand: 2026-11-19
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactCatalogScheduleTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Unsichtbar_nie_faellig()
    {
        var s = new ArtifactCatalogSchedule();
        Assert.False(s.IsDue(null, S(0)));
        Assert.False(s.IsDue(null, S(1000)));
        Assert.Null(s.Wait(null, S(0)));   // kein Weckruf ohne Sichtbarkeit
        Assert.Equal(TimeSpan.FromSeconds(60), ArtifactCatalogSchedule.Interval);
    }

    [Fact]
    public void Sofort_beim_Sichtbarwerden_danach_60_s_nach_dem_Ende()
    {
        var s = new ArtifactCatalogSchedule();
        Assert.True(s.IsDue(1, S(10)));
        Assert.Equal(TimeSpan.Zero, s.Wait(1, S(10)));
        s.Started(1, S(10));
        Assert.False(s.IsDue(1, S(11)));   // läuft
        s.Finished(S(40));                 // ein langer Lauf: gezählt wird ab seinem Ende
        Assert.False(s.IsDue(1, S(99)));
        Assert.Equal(S(1), s.Wait(1, S(99)));
        Assert.True(s.IsDue(1, S(100)));
        s.Started(1, S(100));
        s.Finished(S(101));
        Assert.False(s.IsDue(1, S(160)));
        Assert.True(s.IsDue(1, S(161)));
    }

    [Fact]
    public void Neues_Sichtbarwerden_liest_sofort_wieder()
    {
        var s = new ArtifactCatalogSchedule();
        s.Started(1, S(0));
        s.Finished(S(5));
        Assert.False(s.IsDue(1, S(6)));
        Assert.False(s.IsDue(null, S(7)));    // zugeklappt oder verdeckt
        Assert.True(s.IsDue(2, S(8)));        // wieder sichtbar: sofort, auch innerhalb der 60 s
        Assert.Equal(TimeSpan.Zero, s.Wait(2, S(8)));
        s.Started(2, S(8));
        // Abgebrochen (verdeckt) zählt als Ende; beim nächsten Sichtbarwerden geht es sofort weiter.
        s.Finished(S(9));
        Assert.True(s.IsDue(3, S(10)));
        Assert.False(s.IsDue(2, S(10)));      // derselbe Zeitraum: erst nach 60 s
    }

    [Fact]
    public void Zuruecksetzen_fuer_ein_anderes_Projekt()
    {
        var s = new ArtifactCatalogSchedule();
        s.Started(1, S(0));
        s.Finished(S(5));
        Assert.False(s.IsDue(1, S(6)));
        s.Reset();
        Assert.True(s.IsDue(1, S(6)));
    }

    [Fact]
    public void Anteil_der_gelesenen_Bytes()
    {
        Assert.Equal(0, ArtifactCatalogSchedule.Percent(new CatalogProgress(0, 0, 0)));        // nichts zu lesen
        Assert.Equal(0, ArtifactCatalogSchedule.Percent(new CatalogProgress(0, 1000, 0)));
        Assert.Equal(37, ArtifactCatalogSchedule.Percent(new CatalogProgress(379, 1000, 2)));  // abgerundet
        Assert.Equal(99, ArtifactCatalogSchedule.Percent(new CatalogProgress(999, 1000, 0)));
        Assert.Equal(100, ArtifactCatalogSchedule.Percent(new CatalogProgress(1000, 1000, 0)));
        Assert.Equal(100, ArtifactCatalogSchedule.Percent(new CatalogProgress(1500, 1000, 0)));   // geklemmt
        Assert.Equal(0, ArtifactCatalogSchedule.Percent(new CatalogProgress(-5, 1000, 0)));
        Assert.Equal(50, ArtifactCatalogSchedule.Percent(new CatalogProgress(long.MaxValue / 2, long.MaxValue - 1, 0)));   // ohne Überlauf
    }

    [Fact]
    public void Fortschritt_hoechstens_4_je_Sekunde_und_nur_neu()
    {
        var s = new ArtifactCatalogSchedule();
        Assert.True(s.ProgressDue(0, S(0)));
        s.ProgressSent(0, S(0));
        Assert.False(s.ProgressDue(0, S(5)));      // gleicher Anteil: nichts Neues
        Assert.False(s.ProgressDue(3, S(0.1)));    // neu, aber zu früh
        Assert.True(s.ProgressDue(3, S(0.25)));
        s.ProgressSent(3, S(0.25));
        Assert.False(s.ProgressDue(4, S(0.4)));
        Assert.True(s.ProgressDue(4, S(0.5)));
        s.ProgressSent(4, S(0.5));
        // Ein neuer Lauf (Started) beginnt wieder ohne gesendeten Anteil und ohne Drossel: 0 % kommt sofort.
        s.Started(1, S(0.51));
        Assert.True(s.ProgressDue(0, S(0.51)));
        Assert.True(s.ProgressDue(4, S(0.51)));
    }

    // ---- Protokollzeilen des ersten Laufs und der Folgeläufe

    private static CatalogScanSummary Done(int newRefs, bool cancelled = false) => new(3, newRefs, 100, cancelled);

    [Fact]
    public void Protokoll_erster_Lauf_immer_Folgelaeufe_nur_mit_Neuem()
    {
        var s = new ArtifactCatalogSchedule();
        Assert.False(s.FirstRun);                 // noch kein Lauf
        s.Started(1, S(0));
        Assert.True(s.FirstRun);                  // „Lesen gestartet.“ sofort
        Assert.True(s.LogsRun(Done(0), failed: false));
        s.Finished(S(1));
        Assert.True(s.FirstRun);                  // bleibt bis zum nächsten Start der erste

        s.Started(2, S(1.5));                           // auch ein neuer Zeitraum der Sichtbarkeit ist ein Folgelauf
        Assert.False(s.FirstRun);
        Assert.False(s.LogsRun(Done(0), failed: false));            // still
        Assert.True(s.LogsRun(Done(2), failed: false));             // neue Bezüge
        Assert.True(s.LogsRun(Done(0, cancelled: true), false));    // abgebrochen
        Assert.True(s.LogsRun(null, failed: true));                 // Fehler
        Assert.True(s.LogsRun(Done(0), failed: true));
        s.Finished(S(2));

        // Ein anderes Projekt: der erste Lauf meldet sich wieder.
        s.Reset();
        s.Started(2, S(3));
        Assert.True(s.FirstRun);
        Assert.True(s.LogsRun(Done(0), failed: false));
    }

    // ---- Wartezeit nach Fehlern des Verzeichnisses

    [Fact]
    public void Nach_Fehlern_10_s_dann_doppelt_bis_5_min_Erfolg_setzt_zurueck()
    {
        var s = new ArtifactCatalogSchedule();
        Assert.Null(s.StoreWait(S(0)));           // ohne Fehler: sofort
        Assert.Equal(S(10), ArtifactCatalogSchedule.FirstRetry);
        Assert.Equal(TimeSpan.FromMinutes(5), ArtifactCatalogSchedule.MaxRetry);

        s.StoreFailed(S(0));
        Assert.Equal(S(10), s.StoreWait(S(0)));
        Assert.Equal(S(4), s.StoreWait(S(6)));
        Assert.Null(s.StoreWait(S(10)));          // fällig
        var at = 10.0;
        foreach (var expected in new[] { 20, 40, 80, 160, 300, 300, 300 })
        {
            s.StoreFailed(S(at));
            Assert.Equal(S(expected), s.StoreWait(S(at)));
            at += expected;
            Assert.Null(s.StoreWait(S(at)));
        }

        // Ein anderes Projekt ändert nichts an der Datei: die Wartezeit bleibt.
        s.StoreFailed(S(at));
        s.Reset();
        Assert.Equal(S(300), s.StoreWait(S(at)));

        // Erfolg: frei, der nächste Fehler beginnt wieder mit 10 s.
        s.StoreSucceeded();
        Assert.Null(s.StoreWait(S(at)));
        s.StoreFailed(S(at));
        Assert.Equal(S(10), s.StoreWait(S(at)));
    }

    // ---- kein Aufblitzen von „liest nach …“ bei jedem 60-s-Lauf, die Liste nur bei Änderung

    [Fact]
    public void Lauf_im_selben_Zeitraum_zeigt_den_Lesestand_erst_nach_500_ms()
    {
        var s = new ArtifactCatalogSchedule();
        Assert.Equal(TimeSpan.FromMilliseconds(500), ArtifactCatalogSchedule.QuietStart);
        s.Started(1, S(0));                       // erster Lauf beim Aufklappen: sofort „liest nach … 0 %“ (wie bisher)
        Assert.True(s.ShowsReading(S(0)));
        Assert.True(s.ProgressDue(0, S(0)));
        s.Finished(S(1));

        s.Started(1, S(61));                      // 60-s-Lauf im selben Zeitraum der Sichtbarkeit
        Assert.False(s.ShowsReading(S(61)));
        Assert.False(s.ProgressDue(0, S(61)));
        Assert.False(s.ProgressDue(4, S(61.499)));
        Assert.True(s.ShowsReading(S(61.5)));
        Assert.True(s.ProgressDue(4, S(61.5)));
        s.ProgressSent(4, S(61.5));
        Assert.False(s.ProgressDue(5, S(61.6)));  // danach wieder höchstens 4/s
        s.Finished(S(62));

        s.Started(2, S(63));                      // neues Sichtbarwerden (aufgeklappt, Reiter gezeigt): wieder sofort
        Assert.True(s.ProgressDue(0, S(63)));
        s.Finished(S(64));
        s.Reset();                                // anderes Projekt
        s.Started(2, S(65));
        Assert.True(s.ShowsReading(S(65)));
        Assert.False(new ArtifactCatalogSchedule().ShowsReading(S(0)));   // ohne Lauf nie
    }

    private static CatalogArtifact Entry(string key, string title, params string[] aliases) =>
        new(key, "https://claude.ai/artifact/" + key, title, ArtifactKind.Page, null, 2, false, ArtifactChange.Updated,
            new DateTimeOffset(2026, 11, 19, 10, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero),
            "s1", "Gespräch", null, aliases);

    [Fact]
    public void Liste_nur_bei_Aenderung()
    {
        var s = new ArtifactCatalogSchedule();
        var a = Entry("k1", "Plan", "x");
        Assert.True(s.ListDue([]));               // die erste Liste immer, auch leer
        s.ListSent([]);
        Assert.False(s.ListDue([]));
        Assert.True(s.ListDue([a]));
        s.ListSent([a]);
        Assert.False(s.ListDue([Entry("k1", "Plan", "x")]));          // gleiche Werte in neuen Objekten
        Assert.True(s.ListDue([a with { Title = "Plan 2" }]));
        Assert.True(s.ListDue([a with { Deleted = true }]));
        Assert.True(s.ListDue([a with { Aliases = ["x", "y"] }]));
        Assert.True(s.ListDue([a with { LastAt = a.LastAt.AddSeconds(1) }]));
        Assert.True(s.ListDue([a with { SessionTitle = null }]));
        Assert.True(s.ListDue([a, a]));
        Assert.True(s.ListDue([]));
        Assert.False(s.ListDue([a]));             // ListDue merkt nichts
        s.Started(1, S(0));
        Assert.False(s.ListDue([a]));             // ein Lauf vergisst die Liste nicht
        s.Reset();                                // anderes Projekt: seine erste Liste geht immer
        Assert.True(s.ListDue([a]));
        Assert.Throws<ArgumentNullException>(() => s.ListDue(null!));
    }

    // ---- Ein minimiertes Hauptfenster zählt als „nicht sichtbar“

    [Fact]
    public void Minimiert_gilt_als_nicht_sichtbar_danach_der_letzte_Wert_der_Seite()
    {
        var v = new ArtifactsProjectVisibility();
        Assert.False(v.Visible);
        Assert.True(v.SetPage(true));
        Assert.False(v.SetMinimized(true));       // minimiert: nicht lesen
        Assert.False(v.Visible);
        Assert.False(v.SetPage(true));            // eine Meldung der Seite ändert daran nichts
        Assert.True(v.SetMinimized(false));       // wiederhergestellt: der letzte Wert der Seite
        Assert.False(v.SetPage(false));
        v.SetMinimized(true);
        Assert.False(v.SetMinimized(false));      // die Seite meldete zuletzt „nicht sichtbar“
        Assert.True(v.SetPage(true));
    }
}
