// CatalogSweepLogTests.cs – feste Protokollzeilen des Durchgangs der Zentrale über mehrere Projekte
// Stand: 2026-11-23
using System.Globalization;
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class CatalogSweepLogTests
{
    [Fact]
    public void Gestartet_Singular_und_Plural_je_Art()
    {
        Assert.Equal("Artefakt-Verzeichnis: alle Projekte: Lesen gestartet (44 Projekte).", CatalogSweepLog.Started(true, 44));
        Assert.Equal("Artefakt-Verzeichnis: alle Projekte: Lesen gestartet (1 Projekt).", CatalogSweepLog.Started(true, 1));
        Assert.Equal("Artefakt-Verzeichnis: alle Projekte: Lesen gestartet (0 Projekte).", CatalogSweepLog.Started(true, 0));
        Assert.Equal("Artefakt-Verzeichnis: Projekte der Auswahl: Lesen gestartet (2 Projekte).", CatalogSweepLog.Started(false, 2));
    }

    [Fact]
    public void Fortgesetzt_fertig_abgebrochen()
    {
        Assert.Equal("Artefakt-Verzeichnis: alle Projekte: Lesen fortgesetzt (7 von 20 Projekten fertig).", CatalogSweepLog.Resumed(true, 7, 20));
        Assert.Equal("Artefakt-Verzeichnis: alle Projekte: Lesen fortgesetzt (0 von 1 Projekt fertig).", CatalogSweepLog.Resumed(true, 0, 1));
        Assert.Equal("Artefakt-Verzeichnis: alle Projekte: fertig: 12 Bezüge aus 300 Dateien in 44 Projekten in 9050 ms, davon 4200 ms Pause.",
                     CatalogSweepLog.Finished(true, 12, 300, 44, 9050, 4200));
        Assert.Equal("Artefakt-Verzeichnis: Projekte der Auswahl: fertig: 0 Bezüge aus 0 Dateien in 1 Projekt in 3 ms, davon 0 ms Pause.",
                     CatalogSweepLog.Finished(false, 0, 0, 1, 3, 0));
        Assert.Equal("Artefakt-Verzeichnis: alle Projekte: abgebrochen.", CatalogSweepLog.Cancelled(true));
        Assert.Equal("Artefakt-Verzeichnis: Projekte der Auswahl: abgebrochen.", CatalogSweepLog.Cancelled(false));
    }

    [Fact]
    public void Zahlen_ohne_Tausendertrennzeichen_in_jeder_Kultur()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal("Artefakt-Verzeichnis: alle Projekte: fertig: 12345 Bezüge aus 67890 Dateien in 1234 Projekten in 1234567 ms, davon 7654321 ms Pause.",
                         CatalogSweepLog.Finished(true, 12345, 67890, 1234, 1234567, 7654321));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
