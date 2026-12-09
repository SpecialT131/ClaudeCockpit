// ArtifactWindowMessagesTests.cs – die feste Liste der Nachrichten, die das Fenster der abgedockten Anzeige claude.ai
//                                  (artifact-window.html) annimmt (ArtifactWindowMessages.Accepts)
// Stand: 2026-12-04
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactWindowMessagesTests
{
    private static List<Type> MessageTypes() => typeof(WebMessage).Assembly.GetTypes()
        .Where(t => t.IsSubclassOf(typeof(WebMessage)) && !t.IsAbstract)
        .ToList();

    private static WebMessage Blank(Type type) =>
        (WebMessage)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);

    private static readonly string[] Accepted =
    [
        "artifact-window-ready", "artifact-view-dock", "artifact-view-browser", "artifact-view-reload",
        "artifact-view-consent", "artifact-tab", "log",
    ];

    [Fact]
    public void Nimmt_nur_die_feste_Liste_an()
    {
        var names = new HashSet<string>();
        foreach (var type in MessageTypes())
        {
            var message = Blank(type);
            var name = WebMessageParser.TypeName(message);
            names.Add(name);
            Assert.Equal(Accepted.Contains(name), ArtifactWindowMessages.Accepts(message));
        }
        foreach (var n in Accepted) Assert.Contains(n, names);
        Assert.Equal(133, names.Count);   // ein neuer Typ muss hier bewusst eingeordnet werden

        // Ausdrücklich: kein Link, kein Öffnen eines anderen Artefakts, kein Abmelden, kein Schließen über die Seite, nichts
        // an Claude.
        WebMessage[] refused =
        [
            new OpenLinkMessage("https://claude.ai/artifact/x"), new ArtifactViewOpenMessage("k1"), new ArtifactOpenBrowserMessage("k1"), new ArtifactViewSignOutMessage(),
            new ArtifactViewUndockMessage(), new ArtifactViewCloseMessage(),
            new ArtifactsInAppMessage(true), new ArtifactViewBoundsMessage(true, 0, 0, 10, 10), new ArtifactSeenMessage("k1"),
            new InputMessage("main", "x"), new CommandMessage("close"), new CommandMessage("restart"), new ClipboardWriteMessage("main", "x"),
        ];
        foreach (var message in refused) Assert.False(ArtifactWindowMessages.Accepts(message), WebMessageParser.TypeName(message));
        Assert.True(ArtifactWindowMessages.Accepts(new LogMessage("info", "x")));
        // Angenommen, aber nur vorsorglich – abgedockt ist der Hinweis nicht erreichbar; „Weiter“ geht vorsorglich.
        Assert.True(ArtifactWindowMessages.Accepts(new ArtifactViewConsentMessage()));
        Assert.Throws<ArgumentNullException>(() => ArtifactWindowMessages.Accepts(null!));
    }

    [Fact]
    public void Grund_fuer_Verworfenes()
    {
        Assert.Equal("kein Terminal", ArtifactWindowMessages.RefusalReason(new InputMessage("main", "x")));
        Assert.Equal("kein Terminal", ArtifactWindowMessages.RefusalReason(new ClipboardWriteMessage("main", "x")));
        Assert.Equal("nur im Hauptfenster", ArtifactWindowMessages.RefusalReason(new OpenLinkMessage("https://claude.ai/artifact/x")));
        Assert.Equal("nur im Hauptfenster", ArtifactWindowMessages.RefusalReason(new CommandMessage("close")));
        Assert.Equal("nur im Hauptfenster", ArtifactWindowMessages.RefusalReason(new ArtifactViewUndockMessage()));
        Assert.Throws<ArgumentNullException>(() => ArtifactWindowMessages.RefusalReason(null!));
    }

    [Fact]
    public void Nimmt_geparste_Nachrichten_an()
    {
        foreach (var type in new[] { "artifact-window-ready", "artifact-view-dock", "artifact-view-browser", "artifact-view-reload", "artifact-view-consent" })
            Assert.True(ArtifactWindowMessages.Accepts(WebMessageParser.Parse($$"""{"type":"{{type}}"}""")!), type);
        Assert.False(ArtifactWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"artifact-view-open","key":"k1"}""")!));
        Assert.False(ArtifactWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"artifact-view-signout"}""")!));
        Assert.False(ArtifactWindowMessages.Accepts(WebMessageParser.Parse("""{"type":"open-link","uri":"https://claude.ai/artifact/x"}""")!));
    }
}
