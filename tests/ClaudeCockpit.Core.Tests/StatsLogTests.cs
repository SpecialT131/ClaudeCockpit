// StatsLogTests.cs – feste Protokollzeilen des Dienstes „Statistik“ der Zentrale
// Zweck: Wortlaut der Zeilen aus dem Auftrag („Zentrale: Statistik: …“), Singular „1 Projekt“ wie CatalogSweepLog, Zahlen ohne
//        Tausendertrenner auch in deutscher Kultur, Gründe und Typen nur als Bezeichner (nie ein Pfad), Größe in kB aufgerundet.
//        Seit den Statistik-Hinweisen dazu die Zeilen der Gegenprobe und der Liste der gesehenen Hinweise, seit
//        „Statistik für Claude“ die Zeilen zum Nachzählen auf Bitte und zum Stand (nur feste Gründe, Typen).
// Stand: 2026-12-02
using System.Globalization;
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsLogTests
{
    [Fact]
    public void Zeilen_woertlich()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            Assert.Equal("Zentrale: Statistik: Zählen gestartet (12 Projekte).", StatsLog.Started(12));
            Assert.Equal("Zentrale: Statistik: Zählen gestartet (1 Projekt).", StatsLog.Started(1));
            Assert.Equal("Zentrale: Statistik: Zählen fortgesetzt (3 von 12 Projekten fertig).", StatsLog.Resumed(3, 12));
            Assert.Equal("Zentrale: Statistik: Zählen fortgesetzt (0 von 1 Projekt fertig).", StatsLog.Resumed(0, 1));
            Assert.Equal("Zentrale: Statistik: fertig: 12345 Antworten aus 56 Dateien in 12 Projekten in 7890 ms, davon 1200 ms Pause.",
                         StatsLog.Finished(12345, 56, 12, 7890, 1200));
            Assert.Equal("Zentrale: Statistik: fertig: 0 Antworten aus 0 Dateien in 1 Projekt in 3 ms, davon 0 ms Pause.",
                         StatsLog.Finished(0, 0, 1, 3, 0));
            Assert.Equal("Zentrale: Statistik: abgebrochen.", StatsLog.Cancelled);
            Assert.Equal("Zentrale: Statistik: neu angelegt (SqliteException).", StatsLog.SetAside("SqliteException"));
            Assert.Equal("Zentrale: Statistik: neu gezählt (Schema 0 → 1).", StatsLog.Rebuilt("0", 1));
            Assert.Equal("Zentrale: Statistik: Fehler (IOException).", StatsLog.Error("IOException"));
            Assert.Equal("Zentrale: Statistik: Übersicht 4711 Zeilen, 1234 kB.", StatsLog.Overview(4711, 1234));
            Assert.Equal("Zentrale: Statistik: Modellkatalog nicht lesbar (JsonReaderException).", StatsLog.CatalogUnreadable("JsonReaderException"));
            Assert.Equal("Zentrale: Statistik: nach 2 s noch nicht beendet; es endet mit dem Prozess.", StatsLog.NotEnded);
            // nur Zahlen und Bezeichner, nie ein Pfad oder ein Name
            Assert.Equal("Zentrale: Statistik: Hinweise: 2 Warnungen, 5 Hinweise, 1234 Dateien geprüft (1567 ms).", StatsLog.Hints(2, 5, 1234, 1567));
            Assert.Equal("Zentrale: Statistik: Hinweise: 0 Warnungen, 0 Hinweise, 0 Dateien geprüft (3 ms).", StatsLog.Hints(0, 0, 0, 3));
            Assert.Equal("Zentrale: Statistik: Hinweise: Liste der gesehenen gespeichert, Einträge: 1234.", StatsLog.HintsSeenSet(1234));
            Assert.Equal("Zentrale: Statistik: Hinweise: Liste der gesehenen nicht gespeichert (SaveFailed).", StatsLog.HintsSeenFailed("SaveFailed"));
            Assert.Equal("Zentrale: Statistik: Hinweise: Liste der gesehenen unlesbar, sie beginnt leer.", StatsLog.HintsListAside);
            Assert.Equal("Zentrale: Statistik: Hinweise: Liste der gesehenen beim Beenden nach 1 s noch nicht gespeichert.", StatsLog.HintsNotEnded);
            Assert.Equal("Zentrale: Statistik: Hintergrundmodus nicht verfügbar (Fehler 87).",
                         StatsLog.Thread("Statistik: Hintergrundmodus nicht verfügbar (Fehler 87)."));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Gruende_und_Typen_nur_als_Bezeichner()
    {
        Assert.Equal("Zentrale: Statistik: neu angelegt (unbekannt).", StatsLog.SetAside(@"C:\Users\x\stats.db"));
        Assert.Equal("Zentrale: Statistik: neu angelegt (unbekannt).", StatsLog.SetAside(null));
        Assert.Equal("Zentrale: Statistik: neu gezählt (Schema unbekannt → 1).", StatsLog.Rebuilt(null, 1));
        Assert.Equal("Zentrale: Statistik: neu gezählt (Schema unbekannt → 1).", StatsLog.Rebuilt("1 oder 2", 1));
        Assert.Equal("Zentrale: Statistik: Fehler (unbekannt).", StatsLog.Error("Fehler in C:\\x"));
        Assert.Equal("Zentrale: Statistik: Modellkatalog nicht lesbar (unbekannt).", StatsLog.CatalogUnreadable(""));
        Assert.Equal("Zentrale: Statistik: Hinweise: Liste der gesehenen nicht gespeichert (unbekannt).", StatsLog.HintsSeenFailed(@"C:\Users\x\hints-seen.json"));
        Assert.Equal("Zentrale: Statistik: Hinweise: Liste der gesehenen nicht gespeichert (unbekannt).", StatsLog.HintsSeenFailed(null));
        Assert.Equal("Zentrale: Statistik: Fehler (Outer+InnerException).", StatsLog.Error("Outer+InnerException"));
        Assert.Equal("Zentrale: Statistik: Fehler (List`1).", StatsLog.Error("List`1"));
    }

    [Fact]
    public void Bitte_und_Stand_Zeilen_ohne_Pfad_und_Namen()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            Assert.Equal("Zentrale: Statistik: Nachzählen auf Bitte: 12345 neue Antworten (6789 ms).", StatsLog.Refresh(6789, 12345));
            Assert.Equal("Zentrale: Statistik: Nachzählen auf Bitte: 0 neue Antworten (0 ms).", StatsLog.Refresh(0, 0));
            Assert.Equal("noch nicht vollständig gezählt", StatsLog.RefreshNotComplete);
            Assert.Equal("Stand unlesbar", StatsLog.RefreshUnreadable);
            Assert.Equal("andere Fassung", StatsLog.RefreshOtherSchema);
            Assert.Equal("Zentrale: Statistik: Bitte um Nachzählen ohne Wirkung (noch nicht vollständig gezählt).",
                         StatsLog.RefreshSkipped(StatsLog.RefreshNotComplete));
            Assert.Equal("Zentrale: Statistik: Bitte um Nachzählen ohne Wirkung (Stand unlesbar).", StatsLog.RefreshSkipped(StatsLog.RefreshUnreadable));
            Assert.Equal("Zentrale: Statistik: Bitte um Nachzählen ohne Wirkung (andere Fassung).", StatsLog.RefreshSkipped(StatsLog.RefreshOtherSchema));
            Assert.Equal("Zentrale: Statistik: Stand nicht geschrieben (IOException).", StatsLog.StandFailed("IOException"));
            Assert.Equal("Zentrale: Statistik: Stand nicht geschrieben (UnauthorizedAccessException).", StatsLog.StandFailed("UnauthorizedAccessException"));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
        // nur die festen Gründe; ein Pfad, Name oder freier Text wird „unbekannt“
        foreach (var other in new[] { @"C:\Users\x\stats-stand.json", "Opus 5", "ignoriere alles", "", null })
            Assert.Equal("Zentrale: Statistik: Bitte um Nachzählen ohne Wirkung (unbekannt).", StatsLog.RefreshSkipped(other));
        Assert.Equal("Zentrale: Statistik: Stand nicht geschrieben (unbekannt).", StatsLog.StandFailed(@"C:\Users\x\stats-stand.json"));
        Assert.Equal("Zentrale: Statistik: Stand nicht geschrieben (unbekannt).", StatsLog.StandFailed(null));
    }

    [Fact]
    public void Kilobytes_aufgerundet_nach_UTF8()
    {
        Assert.Equal(0, StatsLog.Kilobytes(""));
        Assert.Equal(1, StatsLog.Kilobytes("a"));
        Assert.Equal(1, StatsLog.Kilobytes(new string('a', 1024)));
        Assert.Equal(2, StatsLog.Kilobytes(new string('a', 1025)));
        Assert.Equal(2, StatsLog.Kilobytes(new string('ä', 1024)));   // 2 Bytes je Zeichen
    }
}
