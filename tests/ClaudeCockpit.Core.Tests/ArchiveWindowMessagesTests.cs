// ArchiveWindowMessagesTests.cs – die feste Liste der Nachrichten des Archivfensters (ArchiveWindowMessages.Accepts)
// Zweck: Aus dem Archivfenster erreicht nichts Claude; es
//        nimmt die archive-*-Nachrichten außer archive-open, dazu open-file, reveal-file, editor-chosen,
//        clipboard-write, log und command close an; alles andere wird mit Grund verworfen.
//        archive-folder-answer (Antwort auf die Frage beim Ordnerwechsel) gehört dazu und ist
//        eine Werkzeug-Nachricht (IsToolMessage; der Lesemodus der Zentrale verwirft sie), 18 archive-*-Typen.
// Stand: 2026-12-03
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public class ArchiveWindowMessagesTests
{
    private static List<Type> MessageTypes() => typeof(WebMessage).Assembly.GetTypes()
        .Where(t => t.IsSubclassOf(typeof(WebMessage)) && !t.IsAbstract)
        .ToList();

    private static WebMessage Blank(Type type) =>
        (WebMessage)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);

    private static readonly string[] Others = ["open-file", "reveal-file", "editor-chosen", "clipboard-write", "log"];

    [Fact]
    public void Archivfenster_nimmt_nur_die_feste_Liste_an()
    {
        var names = new HashSet<string>();
        foreach (var type in MessageTypes())
        {
            var message = Blank(type);
            var name = WebMessageParser.TypeName(message);
            names.Add(name);
            var accepted = ArchiveWindowMessages.Accepts(message, out var reason);
            if (name == "command") { Assert.False(accepted); continue; }   // ohne Namen nie; close unten
            var expected = (name.StartsWith("archive-", StringComparison.Ordinal) && name != "archive-open") || Others.Contains(name);
            Assert.Equal(expected, accepted);
            if (expected) Assert.Equal("", reason);
            else Assert.Equal(WebMessageParser.IsTerminalMessage(message) ? "kein Terminal" : "nur im Hauptfenster", reason);
        }
        foreach (var n in Others) Assert.Contains(n, names);
        Assert.Equal(18, names.Count(n => n.StartsWith("archive-", StringComparison.Ordinal) && n != "archive-open"));
    }

    [Fact]
    public void Archivfenster_verwirft_Terminal_und_Hauptfenster_Nachrichten()
    {
        WebMessage[] terminal =
        [
            new InputMessage("main", "x"), new BinaryMessage("main", "x"), new ResizeMessage("main", 80, 24),
            new PasteRequestMessage("main"), new ReadyMessage("main", 80, 24), new ProgramStatusMessage("main", "state=idle"),
        ];
        foreach (var message in terminal)
        {
            Assert.False(ArchiveWindowMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("kein Terminal", reason);
        }
        WebMessage[] mainOnly =
        [
            new OpenLinkMessage("https://example.com"), new SetThemeMessage("dark"), new AgentWindowOpenMessage(null, null),
            new ArchiveOpenMessage(), new AgentsReadyMessage(), new ShowInMainMessage(@"C:\a.md", null, null),
            new SearchRequest(1, "x"), new OpenConfigMessage(),
        ];
        foreach (var message in mainOnly)
        {
            Assert.False(ArchiveWindowMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("nur im Hauptfenster", reason);
        }
    }

    [Fact]
    public void Archivfenster_command_nur_close()
    {
        Assert.True(ArchiveWindowMessages.Accepts(new CommandMessage("close"), out var reason));
        Assert.Equal("", reason);
        Assert.False(ArchiveWindowMessages.Accepts(new CommandMessage("restart"), out reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(ArchiveWindowMessages.Accepts(new CommandMessage("Close"), out _));
    }

    [Fact]
    public void Archivfenster_nimmt_geparste_Nachrichten_an()
    {
        Assert.True(ArchiveWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"archive-ready"}""")!, out _));
        Assert.True(ArchiveWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"archive-search","query":"x"}""")!, out _));
        Assert.True(ArchiveWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"open-file","path":"C:\\a.md"}""")!, out _));
        Assert.False(ArchiveWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"archive-open"}""")!, out _));
        Assert.Throws<ArgumentNullException>(() => ArchiveWindowMessages.Accepts(null!, out _));
    }

    [Fact]   // Antwort auf die Frage beim Ordnerwechsel
    public void Archivfenster_nimmt_archive_folder_answer_als_Werkzeug_an()
    {
        var answer = WebMessageParser.Parse("""{"type":"archive-folder-answer","id":1,"choice":"keep"}""")!;
        Assert.True(ArchiveWindowMessages.Accepts(answer, out var reason));
        Assert.Equal("", reason);
        Assert.True(ArchiveWindowMessages.IsToolMessage(answer));   // die Zentrale verwirft sie vor jedem Werkzeug-Code
        Assert.True(ArchiveWindowMessages.IsToolMessage(new ArchiveFolderAnswerMessage(2, "cancel")));
    }
}
