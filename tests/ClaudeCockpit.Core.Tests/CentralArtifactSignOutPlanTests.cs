// CentralArtifactSignOutPlanTests.cs – Entscheidung beim Abmelden im Cockpit (CentralArtifactSignOutPlan) und Delete der Reiterdatei
// Zweck: ohne erreichbare Zentrale löscht das Cockpit die Reiterdatei.
// Stand: 2026-11-25
using ClaudeCockpit.Core.Central;
using static ClaudeCockpit.Core.Central.CentralArtifactSignOutStep;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralArtifactSignOutPlanTests
{
    [Theory]
    [InlineData(true, AskCentral)]
    [InlineData(false, DeleteFile)]    // der Aufrufer sucht vor dem Löschen noch einmal; taucht eine auf, gilt AskCentral
    public void Vor_dem_Fragen_entscheidet_nur_ob_eine_Zentrale_laeuft(bool running, CentralArtifactSignOutStep expected) =>
        Assert.Equal(expected, CentralArtifactSignOutPlan.Decide(running, asked: false, delivered: false, emptyInTime: false));

    [Theory]
    [InlineData(true, true, true, Done)]                  // Befehl angekommen, Datei leer in der Frist
    [InlineData(false, true, true, Done)]                 // Zentrale hat sich danach beendet: trotzdem fertig
    [InlineData(true, true, false, LeaveStanding)]        // Frist abgelaufen, Zentrale läuft noch: stehen lassen (Grenze)
    [InlineData(false, true, false, DeleteFile)]          // Frist abgelaufen, keine Zentrale mehr: selbst löschen
    [InlineData(true, false, false, LeaveStanding)]       // Befehl nicht angekommen, Zentrale läuft noch
    [InlineData(false, false, false, DeleteFile)]         // Befehl nicht angekommen, keine Zentrale mehr
    public void Nach_dem_Fragen(bool runningNow, bool delivered, bool emptyInTime, CentralArtifactSignOutStep expected) =>
        Assert.Equal(expected, CentralArtifactSignOutPlan.Decide(runningNow, asked: true, delivered, emptyInTime));

    [Fact]
    public void Delete_loescht_die_Datei_und_Load_liest_danach_keine_Reiter()
    {
        using var dir = new TempDir();
        Assert.True(CentralArtifactTabsFile.Save(dir.Root,
            new CentralArtifactTabsData([new("k1", "https://claude.ai/artifact/aaa-111", "Eins")], "k1")));
        Assert.NotNull(CentralArtifactTabsFile.Load(dir.Root));
        Assert.True(CentralArtifactTabsFile.Delete(dir.Root));
        Assert.False(File.Exists(dir.Combine(CentralArtifactTabsFile.FileName)));
        Assert.Null(CentralArtifactTabsFile.Load(dir.Root));   // fehlt → keine Reiter, die Zentrale stellt nichts wieder her
    }

    [Fact]
    public void Delete_ohne_Datei_ist_kein_Fehler()
    {
        using var dir = new TempDir();
        Assert.True(CentralArtifactTabsFile.Delete(dir.Root));
        Assert.True(CentralArtifactTabsFile.Delete(Path.Combine(dir.Root, "gibt-es-nicht")));
    }
}
