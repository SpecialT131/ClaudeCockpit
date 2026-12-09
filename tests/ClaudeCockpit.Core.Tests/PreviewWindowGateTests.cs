// PreviewWindowGateTests.cs – Tür des Routers eines Vorschaufensters (PreviewWindowGate): erst „angedockt“, dann die feste Liste
// Zweck: Nach dem Andocken verwirft der Router des Vorschaufensters alles außer log
//        mit dem Grund „angedockt“ – die Kennung gehört dann der Hauptseite. Nach MarkDocked verwirft die Tür auch ein
//        zweites preview-dock (Doppelklick auf „⇤ Andocken“). Vorher gilt PreviewWindowMessages.Accepts. „Genau einmal
//        angedockt“, auch während des Wartens auf das Loslassen der Eingabetaste, prüft PreviewWindowRulesTests.
// Stand: 2026-11-08
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public sealed class PreviewWindowGateTests
{
    private static PreviewDockMessage Dock(string tab = "p3") => new(tab, PreviewViewState.Default);

    private static IEnumerable<WebMessage> Sample() =>
    [
        new PreviewReadyMessage(),
        Dock(),
        Dock("p9"),
        new PreviewOpenMessage("p3", @"C:\w\a.md"),
        new PreviewCloseMessage("p3"),
        new PreviewImageRequest("p3", "i1", @"C:\w\b.png"),
        new FileChangesRequest(@"C:\w\a.md"),
        new GitDiffRequest(@"C:\w\a.md"),
        new OpenFileMessage(@"C:\w\a.md", 1, 1),
        new RevealFileMessage(@"C:\w\a.md"),
        new EditorChosenMessage(1, "code"),
        new ClipboardWriteMessage("", "x"),
        new OpenLinkMessage("https://example.com/"),
        new ShowInMainMessage(@"C:\w\c.md", null, null, "abschnitt"),
        new CommandMessage("close"),
        new CommandMessage("restart"),
        new InputMessage("main", "x"),
        new ResizeMessage("main", 80, 24),
        new ReadyMessage("main", 80, 24),
        new PreviewRevealRequest("p3", null, null, null, null, null),
        new LogMessage("info", "x"),
    ];

    [Fact]
    public void Vor_dem_Andocken_gilt_die_feste_Liste()
    {
        var gate = new PreviewWindowGate("p3");
        Assert.Equal("p3", gate.Tab);
        Assert.False(gate.Docked);
        foreach (var message in Sample())
        {
            var expected = PreviewWindowMessages.Accepts(message, "p3", out var expectedReason);
            Assert.Equal(expected, gate.Accepts(message, out var reason));
            Assert.Equal(expectedReason, reason);
        }
    }

    [Fact]
    public void Nach_dem_Andocken_nur_noch_log()
    {
        var gate = new PreviewWindowGate("p3");
        Assert.True(gate.MarkDocked());
        Assert.True(gate.Docked);
        foreach (var message in Sample())
        {
            var accepted = gate.Accepts(message, out var reason);
            if (message is LogMessage)
            {
                Assert.True(accepted);
                Assert.Equal("", reason);
            }
            else
            {
                // Auch ein fremder Reiter oder eine Nachricht mit term: zuerst zählt „angedockt“.
                Assert.False(accepted, WebMessageParser.TypeName(message));
                Assert.Equal("angedockt", reason);
            }
        }
    }

    [Fact]
    public void Tuer_verwirft_nach_MarkDocked_preview_dock_preview_open_und_command()
    {
        // Nur die Tür. Ist MarkDocked gerufen, verwirft sie ein weiteres preview-dock, ein spätes
        // preview-open und ein command close (das Fenster schließt
        // das Hauptfenster). Hier ruft das Modell MarkDocked sofort; im Cockpit kommt es erst nach dem Warten auf das
        // Loslassen der Eingabetaste, und bis dahin lässt die Tür ein zweites preview-dock noch durch. Dass der Reiter
        // trotzdem genau einmal angedockt wird, sichert das Hauptfenster nach dem Warten: PreviewWindowRulesTests.Doppeltes_preview_dock_waehrend_des_Wartens_dockt_genau_einmal_an.
        var gate = new PreviewWindowGate("p3");
        var docked = 0;
        var reasons = new List<string>();
        void Route(WebMessage message)
        {
            if (!gate.Accepts(message, out var reason))
            {
                reasons.Add($"{WebMessageParser.TypeName(message)}: {reason}");
                return;
            }
            if (message is PreviewDockMessage)
            {
                docked++;
                gate.MarkDocked();
            }
        }

        Route(Dock());
        Route(Dock());
        Route(new PreviewOpenMessage("p3", @"C:\w\a.md"));
        Route(new CommandMessage("close"));
        Route(new LogMessage("info", "x"));

        Assert.Equal(1, docked);
        Assert.Equal(["preview-dock: angedockt", "preview-open: angedockt", "command: angedockt"], reasons);
    }

    [Fact]
    public void MarkDocked_wirkt_einmal()
    {
        var gate = new PreviewWindowGate("p3");
        Assert.True(gate.MarkDocked());
        Assert.False(gate.MarkDocked());   // schon angedockt: nichts Neues (kein zweites „angedockt“ im Protokoll)
        Assert.True(gate.Docked);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Ohne_Kennung_keine_Tuer(string tab)
    {
        Assert.Throws<ArgumentException>(() => new PreviewWindowGate(tab));
    }

    [Fact]
    public void Ohne_Nachricht_Fehler()
    {
        var gate = new PreviewWindowGate("p3");
        Assert.Throws<ArgumentNullException>(() => gate.Accepts(null!, out _));
        Assert.Throws<ArgumentNullException>(() => new PreviewWindowGate(null!));
    }
}
