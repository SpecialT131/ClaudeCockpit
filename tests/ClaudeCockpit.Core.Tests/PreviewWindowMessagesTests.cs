// PreviewWindowMessagesTests.cs – die feste Liste der Nachrichten des Vorschaufensters (PreviewWindowMessages.Accepts)
// Stand: 2026-12-10
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public class PreviewWindowMessagesTests
{
    private static List<Type> MessageTypes() => typeof(WebMessage).Assembly.GetTypes()
        .Where(t => t.IsSubclassOf(typeof(WebMessage)) && !t.IsAbstract)
        .ToList();

    private static WebMessage Blank(Type type) =>
        (WebMessage)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);

    private static readonly string[] Plain =
    [
        "preview-ready", "file-changes", "git-diff", "open-file", "reveal-file", "editor-chosen", "clipboard-write",
        "open-link", "log", "show-in-main",
    ];

    private static readonly string[] WithTab = ["preview-dock", "preview-open", "preview-close", "preview-image"];

    [Fact]
    public void Vorschaufenster_nimmt_nur_die_feste_Liste_an()
    {
        var names = new HashSet<string>();
        foreach (var type in MessageTypes())
        {
            var message = Blank(type);
            var name = WebMessageParser.TypeName(message);
            names.Add(name);
            var accepted = PreviewWindowMessages.Accepts(message, "p3", out var reason);
            if (name == "command") { Assert.False(accepted); continue; }   // ohne Namen nie; close unten
            if (Plain.Contains(name))
            {
                Assert.True(accepted, name);
                Assert.Equal("", reason);
            }
            else if (WithTab.Contains(name))
            {
                Assert.False(accepted, name);   // uninitialisiert: Tab null
                Assert.Equal("fremder Reiter", reason);
            }
            else
            {
                Assert.False(accepted, name);
                Assert.Equal(WebMessageParser.IsTerminalMessage(message) ? "kein Terminal" : "nur im Hauptfenster", reason);
            }
        }
        foreach (var n in Plain.Concat(WithTab)) Assert.Contains(n, names);
        Assert.Equal(135, names.Count);   // ein neuer Typ muss hier bewusst eingeordnet werden
    }

    [Fact]
    public void Vorschaufenster_nur_eigener_Reiter()
    {
        WebMessage[] own =
        [
            new PreviewOpenMessage("p3", @"C:\w\a.md"), new PreviewCloseMessage("p3"),
            new PreviewImageRequest("p3", "i1", @"C:\w\a.png"), new PreviewDockMessage("p3", PreviewViewState.Default),
        ];
        foreach (var message in own)
        {
            Assert.True(PreviewWindowMessages.Accepts(message, "p3", out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("", reason);
            Assert.False(PreviewWindowMessages.Accepts(message, "p4", out reason), WebMessageParser.TypeName(message));
            Assert.Equal("fremder Reiter", reason);
            Assert.False(PreviewWindowMessages.Accepts(message, "P3", out _), "ordinal");
        }
    }

    [Fact]
    public void Vorschaufenster_verwirft_Terminal_und_Hauptfenster_Nachrichten()
    {
        WebMessage[] terminal =
        [
            new InputMessage("main", "x"), new BinaryMessage("main", "x"), new ResizeMessage("main", 80, 24),
            new ReadyMessage("main", 80, 24), new PasteRequestMessage("main"), new ProgramStatusMessage("main", "state=idle"),
        ];
        foreach (var message in terminal)
        {
            Assert.False(PreviewWindowMessages.Accepts(message, "p3", out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("kein Terminal", reason);
        }
        WebMessage[] mainOnly =
        [
            new PreviewUndockMessage("p3", @"C:\w\a.md", null, PreviewViewState.Default),
            new PreviewRevealRequest("p3", null, null, null, null, null),
            new AgentWindowOpenMessage(null, null), new ArchiveOpenMessage(), new SetThemeMessage("dark"),
            new OpenConfigMessage(), new SearchRequest(1, "x"), new AgentDetailRequest("a"), new MessagesRequest(),
            new CloseBackgroundChosenMessage(1, "keep"),
        ];
        foreach (var message in mainOnly)
        {
            Assert.False(PreviewWindowMessages.Accepts(message, "p3", out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("nur im Hauptfenster", reason);
        }
    }

    [Fact]
    public void Vorschaufenster_command_nur_close()
    {
        Assert.True(PreviewWindowMessages.Accepts(new CommandMessage("close"), "p3", out var reason));
        Assert.Equal("", reason);
        Assert.False(PreviewWindowMessages.Accepts(new CommandMessage("restart"), "p3", out reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(PreviewWindowMessages.Accepts(new CommandMessage("devtools"), "p3", out _));
        Assert.False(PreviewWindowMessages.Accepts(new CommandMessage("Close"), "p3", out _));
    }

    [Fact]
    public void Vorschaufenster_nimmt_geparste_Nachrichten_an()
    {
        Assert.True(PreviewWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"preview-ready"}""")!, "p3", out _));
        Assert.True(PreviewWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"preview-dock","tab":"p3"}""")!, "p3", out _));
        Assert.False(PreviewWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"preview-dock","tab":"p4"}""")!, "p3", out _));
        Assert.False(PreviewWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"preview-undock","tab":"p3","path":"C:\\a.md"}""")!, "p3", out _));
        Assert.Throws<ArgumentNullException>(() => PreviewWindowMessages.Accepts(null!, "p3", out _));
    }

    [Fact]
    public void Hauptseite_verwirft_Reiternachrichten_abgedockter_Kennungen()
    {
        var registry = new ClaudeCockpit.Core.Files.PreviewWindowRegistry();
        Assert.True(registry.TryAdd(new("p3", @"C:\w\a.md", "doc", PreviewViewState.Default)));
        WebMessage[] forDetached =
        [
            new PreviewOpenMessage("p3", @"C:\w\a.md"), new PreviewCloseMessage("p3"),
            new PreviewImageRequest("p3", "i1", @"C:\w\a.png"),
            new PreviewOpenMessage("p3", @"C:\w\anders.md"),   // auch mit anderem Pfad: der Eintrag gehört dem Fenster
        ];
        foreach (var message in forDetached)
        {
            Assert.True(PreviewWindowMessages.RefusedOnMainPage(message, registry.Contains, out var tab), WebMessageParser.TypeName(message));
            Assert.Equal("p3", tab);
        }
        WebMessage[] passes =
        [
            new PreviewOpenMessage("p4", @"C:\w\a.md"), new PreviewCloseMessage("p4"),
            new PreviewImageRequest("p4", "i1", @"C:\w\a.png"),
            new PreviewCloseMessage("P3"),   // ordinal wie das Register
            new PreviewUndockMessage("p3", @"C:\w\a.md", null, PreviewViewState.Default),   // „schon abgedockt“ entscheidet das Fenster
            new PreviewRevealRequest("p3", null, null, null, null, null),                     // der Weg zum Vorschaufenster
            new PreviewDockMessage("p3", PreviewViewState.Default), new PreviewReadyMessage(),
            new FileChangesRequest(@"C:\w\a.md"), new GitDiffRequest(@"C:\w\a.md"), new LogMessage("info", "x"),
            new PreviewCloseMessage(null!),
        ];
        foreach (var message in passes)
        {
            Assert.False(PreviewWindowMessages.RefusedOnMainPage(message, registry.Contains, out var tab), WebMessageParser.TypeName(message));
            Assert.Null(tab);
        }
        // Ohne Abfrage (kein Register) verwirft die Hauptseite nichts; nach dem Andocken gilt der Reiter wieder ihr.
        Assert.False(PreviewWindowMessages.RefusedOnMainPage(new PreviewCloseMessage("p3"), null, out _));
        registry.Remove("p3");
        Assert.False(PreviewWindowMessages.RefusedOnMainPage(new PreviewOpenMessage("p3", @"C:\w\a.md"), registry.Contains, out _));
        Assert.Throws<ArgumentNullException>(() => PreviewWindowMessages.RefusedOnMainPage(null!, registry.Contains, out _));
    }

    [Fact]
    public void Ohne_eigene_Kennung_gilt_nichts_als_eigener_Reiter()
    {
        WebMessage[] tabbed =
        [
            new PreviewOpenMessage("p3", @"C:\w\a.md"), new PreviewCloseMessage("p3"),
            new PreviewImageRequest("p3", "i1", @"C:\w\a.png"), new PreviewDockMessage("p3", PreviewViewState.Default),
            new PreviewCloseMessage(""), new PreviewCloseMessage(null!),
        ];
        foreach (var ownTab in new string?[] { null, "" })
            foreach (var message in tabbed)
            {
                Assert.False(PreviewWindowMessages.Accepts(message, ownTab!, out var reason), WebMessageParser.TypeName(message));
                Assert.Equal("fremder Reiter", reason);
            }
    }
}
