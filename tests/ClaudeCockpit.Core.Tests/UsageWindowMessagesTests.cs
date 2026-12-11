// UsageWindowMessagesTests.cs – die feste Liste der Nachrichten des Nutzungsfensters (UsageWindowMessages.Accepts), die
//                               Tür nach dem Andocken und die Wache der Hauptseite (RefusedOnMainPage)
// Zweck:
//        Nichts aus dem Nutzungsfenster erreicht Claude. Es nimmt usage-ready, usage-open, usage-close, usage-dock,
//        open-file, reveal-file, editor-chosen, clipboard-write, log und command close an; alles andere wird mit Grund
//        verworfen („kein Terminal“ für Nachrichten mit term, sonst „nur im Hauptfenster“). Nach dem Andocken nur noch log
//        (Grund „angedockt“, vor jedem anderen Grund). Die Hauptseite schickt usage-open bei abgedocktem Reiter nicht an
//        den Dienst (RefusedOnMainPage; der Router holt dann das Fenster nach vorn).
// Stand: 2026-12-10
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public class UsageWindowMessagesTests
{
    private static List<Type> MessageTypes() => typeof(WebMessage).Assembly.GetTypes()
        .Where(t => t.IsSubclassOf(typeof(WebMessage)) && !t.IsAbstract)
        .ToList();

    private static WebMessage Blank(Type type) =>
        (WebMessage)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);

    private static readonly string[] Accepted =
    [
        "usage-ready", "usage-open", "usage-close", "usage-dock", "open-file", "reveal-file", "editor-chosen",
        "clipboard-write", "log",
    ];

    [Fact]
    public void Nutzungsfenster_nimmt_nur_die_feste_Liste_an()
    {
        var names = new HashSet<string>();
        foreach (var type in MessageTypes())
        {
            var message = Blank(type);
            var name = WebMessageParser.TypeName(message);
            names.Add(name);
            var accepted = UsageWindowMessages.Accepts(message, out var reason);
            if (name == "command") { Assert.False(accepted); continue; }   // ohne Namen nie; close unten
            if (Accepted.Contains(name))
            {
                Assert.True(accepted, name);
                Assert.Equal("", reason);
            }
            else
            {
                Assert.False(accepted, name);
                Assert.Equal(WebMessageParser.IsTerminalMessage(message) ? "kein Terminal" : "nur im Hauptfenster", reason);
            }
        }
        foreach (var n in Accepted) Assert.Contains(n, names);
        Assert.Equal(135, names.Count);   // ein neuer Typ muss hier bewusst eingeordnet werden
    }

    [Fact]
    public void Nutzungsfenster_verwirft_Terminal_Vorschau_und_Hauptfenster_Nachrichten()
    {
        WebMessage[] terminal =
        [
            new InputMessage("main", "x"), new BinaryMessage("main", "x"), new ResizeMessage("main", 80, 24),
            new PasteRequestMessage("main"), new ReadyMessage("main", 80, 24), new ProgramStatusMessage("main", "state=idle"),
        ];
        foreach (var message in terminal)
        {
            Assert.False(UsageWindowMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("kein Terminal", reason);
        }
        WebMessage[] mainOnly =
        [
            new PreviewOpenMessage("p1", @"C:\w\a.md"), new PreviewUndockMessage("p1", @"C:\w\a.md", null, PreviewViewState.Default),
            new UsageUndockMessage("top"), new OpenLinkMessage("https://example.com"), new SetThemeMessage("dark"),
            new AgentWindowOpenMessage(null, null), new ArchiveOpenMessage(), new ArchiveReadyMessage(), new PreviewReadyMessage(),
            new ShowInMainMessage(@"C:\a.md", null, null), new SearchRequest(1, "x"), new OpenConfigMessage(),
        ];
        foreach (var message in mainOnly)
        {
            Assert.False(UsageWindowMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("nur im Hauptfenster", reason);
        }
    }

    [Fact]
    public void Nutzungsfenster_command_nur_close()
    {
        Assert.True(UsageWindowMessages.Accepts(new CommandMessage("close"), out var reason));
        Assert.Equal("", reason);
        Assert.False(UsageWindowMessages.Accepts(new CommandMessage("restart"), out reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(UsageWindowMessages.Accepts(new CommandMessage("devtools"), out reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(UsageWindowMessages.Accepts(new CommandMessage("Close"), out _));
    }

    [Fact]
    public void Nach_dem_Andocken_nur_log()
    {
        // Vor dem Andocken wie die feste Liste.
        Assert.True(UsageWindowMessages.Accepts(new UsageDockMessage("top"), docked: false, out var reason));
        Assert.Equal("", reason);
        Assert.False(UsageWindowMessages.Accepts(new InputMessage("main", "x"), docked: false, out reason));
        Assert.Equal("kein Terminal", reason);

        // Danach „angedockt“ vor jedem anderen Grund – auch ein zweites usage-dock (Doppelklick) und usage-open.
        WebMessage[] refused =
        [
            new UsageDockMessage("top"), new UsageOpenMessage("top"), new UsageCloseMessage(), new UsageReadyMessage(),
            new OpenFileMessage(@"C:\a.md", 1, 1), new CommandMessage("close"), new InputMessage("main", "x"),
            new UsageUndockMessage("top"),
        ];
        foreach (var message in refused)
        {
            Assert.False(UsageWindowMessages.Accepts(message, docked: true, out reason), WebMessageParser.TypeName(message));
            Assert.Equal(UsageWindowMessages.DockedReason, reason);
        }
        Assert.Equal("angedockt", UsageWindowMessages.DockedReason);
        Assert.True(UsageWindowMessages.Accepts(new LogMessage("info", "x"), docked: true, out reason));
        Assert.Equal("", reason);
    }

    [Fact]
    public void Hauptseite_usage_open_bei_abgedocktem_Reiter_geht_nicht_an_den_Dienst()
    {
        // Abgedockt: Der Reiter gehört dem Fenster; ein usage-open der Hauptseite holt es nach vorn, statt zweimal zu lesen.
        Assert.True(UsageWindowMessages.RefusedOnMainPage(new UsageOpenMessage("top"), detached: true));
        Assert.True(UsageWindowMessages.RefusedOnMainPage(new UsageOpenMessage(null), detached: true));
        Assert.False(UsageWindowMessages.RefusedOnMainPage(new UsageOpenMessage("top"), detached: false));
        // usage-close der Hauptseite ändert nach dem Abdocken ohnehin nichts (UsageReaders), usage-undock holt das Fenster.
        Assert.False(UsageWindowMessages.RefusedOnMainPage(new UsageCloseMessage(), detached: true));
        Assert.False(UsageWindowMessages.RefusedOnMainPage(new UsageUndockMessage("top"), detached: true));
        Assert.False(UsageWindowMessages.RefusedOnMainPage(new PreviewOpenMessage("p1", @"C:\a.md"), detached: true));
        Assert.Throws<ArgumentNullException>(() => UsageWindowMessages.RefusedOnMainPage(null!, true));
    }

    [Fact]
    public void Nutzungsfenster_nimmt_geparste_Nachrichten_an()
    {
        Assert.True(UsageWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"usage-ready"}""")!, out _));
        Assert.True(UsageWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"usage-dock","section":"context"}""")!, out _));
        Assert.True(UsageWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"usage-open"}""")!, out _));
        Assert.True(UsageWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"open-file","path":"C:\\a.md"}""")!, out _));
        Assert.False(UsageWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"usage-undock","section":"top"}""")!, out _));
        Assert.False(UsageWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"input","data":"x"}""")!, out _));
        Assert.Throws<ArgumentNullException>(() => UsageWindowMessages.Accepts(null!, out _));
        Assert.Throws<ArgumentNullException>(() => UsageWindowMessages.Accepts(null!, true, out _));
    }
}
