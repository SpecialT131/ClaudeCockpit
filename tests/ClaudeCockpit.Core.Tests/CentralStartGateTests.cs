// CentralStartGateTests.cs – Annehmen eines Starts in der Zentrale (CentralStartGate): Reihenfolge der Gründe, feste
//                             Protokollgründe und die Hinweisleiste nur bei „ein Start läuft schon“
// Stand: 2026-11-21
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralStartGateTests
{
    [Theory]
    [InlineData(false, false, true, false, CentralStartRefusal.None)]
    [InlineData(true, false, true, false, CentralStartRefusal.Closing)]
    [InlineData(true, true, false, true, CentralStartRefusal.Closing)]     // Schließen geht allem vor
    [InlineData(false, true, true, true, CentralStartRefusal.DialogOpen)]  // der Dialog vor der allgemeinen Sperre
    [InlineData(false, false, false, true, CentralStartRefusal.DialogOpen)]
    [InlineData(false, true, true, false, CentralStartRefusal.Busy)]
    [InlineData(false, true, false, false, CentralStartRefusal.Busy)]      // die Sperre vor ungültigen Optionen
    [InlineData(false, false, false, false, CentralStartRefusal.NoOptions)]
    public void Check_in_dieser_Reihenfolge(bool closing, bool busy, bool hasOptions, bool dialogOpen, CentralStartRefusal expected)
    {
        Assert.Equal(expected, CentralStartGate.Check(closing, busy, hasOptions, dialogOpen));
    }

    [Fact]
    public void Gruende_fuers_Protokoll_und_die_Hinweisleiste_nur_bei_laufendem_Start()
    {
        Assert.Null(CentralStartGate.Reason(CentralStartRefusal.None));
        Assert.Equal("das Fenster schließt", CentralStartGate.Reason(CentralStartRefusal.Closing));
        Assert.Equal("ein Start läuft schon", CentralStartGate.Reason(CentralStartRefusal.Busy));
        Assert.Equal("der Ordnerdialog ist offen", CentralStartGate.Reason(CentralStartRefusal.DialogOpen));
        Assert.Equal("Startoptionen ungültig", CentralStartGate.Reason(CentralStartRefusal.NoOptions));

        Assert.Equal("Ein Cockpit startet noch – gleich noch einmal versuchen.", HostTexts.CentralStartBusy);
        Assert.Equal(HostTexts.CentralStartBusy, CentralStartGate.Banner(CentralStartRefusal.Busy));
        Assert.Null(CentralStartGate.Banner(CentralStartRefusal.None));
        Assert.Null(CentralStartGate.Banner(CentralStartRefusal.Closing));     // die Seite geht gerade weg
        Assert.Null(CentralStartGate.Banner(CentralStartRefusal.DialogOpen));  // der Dialog liegt vorn, es startet nichts
        Assert.Null(CentralStartGate.Banner(CentralStartRefusal.NoOptions));   // ein Programmfehler, nicht „gleich noch einmal“

        Assert.Throws<ArgumentOutOfRangeException>(() => CentralStartGate.Reason((CentralStartRefusal)99));
    }
}
