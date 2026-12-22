// BridgeTests.cs
// Stand: 2026-12-22
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Git;
using ClaudeCockpit.Core.Guide;
using ClaudeCockpit.Core.Messages;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Teams;
using ClaudeCockpit.Core.Terminal;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Usage;
using StatusArchiveRoom = ClaudeCockpit.Core.Central.StatusArchiveRoom;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class BridgeTests
{
    // ---- JS → Host ----

    [Fact]
    public void Eingehende_Nachrichten_werden_erkannt()
    {
        Assert.Equal(new ReadyMessage("main", 132, 40), WebMessageParser.Parse("{\"type\":\"ready\",\"term\":\"main\",\"cols\":132,\"rows\":40}"));
        Assert.Equal(new InputMessage("main", "\u001b[A"), WebMessageParser.Parse("{\"type\":\"input\",\"term\":\"main\",\"data\":\"\\u001b[A\"}"));
        Assert.Equal(new ResizeMessage("main", 120, 30), WebMessageParser.Parse("{\"type\":\"resize\",\"term\":\"main\",\"cols\":0,\"rows\":-5}"));
        Assert.Equal(new ProgressMessage("main", 1, 100), WebMessageParser.Parse("{\"type\":\"progress\",\"term\":\"main\",\"state\":1,\"value\":250}"));
        Assert.Equal(new PasteRequestMessage("main"), WebMessageParser.Parse("{\"type\":\"paste-request\"}"));

        // Jede terminalbezogene Nachricht übernimmt die Kennung.
        Assert.Equal(new BinaryMessage("tm-1", "\u001b[M !!"), WebMessageParser.Parse("{\"type\":\"binary\",\"term\":\"tm-1\",\"data\":\"\\u001b[M !!\"}"));
        Assert.Equal(new TitleMessage("tm-1", "Claude"), WebMessageParser.Parse("{\"type\":\"title\",\"term\":\"tm-1\",\"title\":\"Claude\"}"));
        Assert.Equal(new NotifyMessage("tm-1", null, "fertig"), WebMessageParser.Parse("{\"type\":\"notify\",\"term\":\"tm-1\",\"body\":\"fertig\"}"));
        Assert.Equal(new ClipboardWriteMessage("tm-1", "x"), WebMessageParser.Parse("{\"type\":\"clipboard-write\",\"term\":\"tm-1\",\"text\":\"x\"}"));
        Assert.Equal(new BellMessage("tm_2"), WebMessageParser.Parse("{\"type\":\"bell\",\"term\":\"tm_2\"}"));

        // Nachrichten ohne Terminalbezug
        Assert.Equal(new OpenLinkMessage("https://a.de/x"), WebMessageParser.Parse("{\"type\":\"open-link\",\"uri\":\"https://a.de/x\"}"));
        Assert.Equal(new CommandMessage("restart"), WebMessageParser.Parse("{\"type\":\"command\",\"name\":\"restart\"}"));
        Assert.Equal(new LogMessage("info", "x"), WebMessageParser.Parse("{\"type\":\"log\",\"text\":\"x\"}"));
        Assert.Equal(new AgentDetailRequest("a1"), WebMessageParser.Parse("{\"type\":\"agent-detail\",\"id\":\"a1\"}"));

        Assert.Null(WebMessageParser.Parse("{\"type\":\"open-url\",\"url\":\"https://a.de\"}")); // ersetzt durch open-link
        Assert.Null(WebMessageParser.Parse("{\"type\":\"unbekannt\"}"));
        Assert.Null(WebMessageParser.Parse("kaputt"));
    }

    [Fact]
    public void Einsame_Ersatzzeichen_beenden_das_Cockpit_nicht()
    {
        // JSON.stringify schreibt ein einsames Ersatzzeichen als Escape (z. B. Text per Drag & Drop);
        // GetString() warf dann InvalidOperationException bis zum Shutdown. Freitext → U+FFFD, der Rest bleibt.
        Assert.Equal(new InputMessage("main", "a�b"), WebMessageParser.Parse("""{"type":"input","term":"main","data":"a\ud800b"}"""));
        Assert.Equal(new TitleMessage("main", "�"), WebMessageParser.Parse("""{"type":"title","title":"\udc00"}"""));
        Assert.Equal(new ClipboardWriteMessage("main", "x�"), WebMessageParser.Parse("""{"type":"clipboard-write","text":"x\ud83d"}"""));
        Assert.Equal(new LogMessage("info", "�"), WebMessageParser.Parse("""{"type":"log","text":"\ud800"}"""));

        // Kennung, Link und Binärdaten müssen genau stimmen: ungültig.
        Assert.Null(WebMessageParser.Parse("""{"type":"input","term":"\ud800","data":"a"}"""));
        Assert.Equal(new OpenLinkMessage(""), WebMessageParser.Parse("""{"type":"open-link","uri":"https://example.com/\ud800"}"""));
        Assert.Equal(new BinaryMessage("main", ""), WebMessageParser.Parse("""{"type":"binary","data":"\u001b[M\ud800"}"""));

        // Ein ungültiger Name stört die Suche nach type und term nicht (TryGetProperty vergliche „t\ud800“).
        Assert.Equal(new InputMessage("main", "a"), WebMessageParser.Parse("""{"type":"input","data":"a","t\ud800":0}"""));

        // Roh im Text (kein Escape): JsonDocument.Parse(string) wirft ArgumentException → verworfen.
        Assert.Null(WebMessageParser.Parse("{\"type\":\"input\",\"data\":\"" + '\uD800' + "\"}"));
    }

    [Fact]
    public void Terminal_Kennung_fehlt_gilt_main()
    {
        Assert.Equal(new InputMessage("main", "x"), WebMessageParser.Parse("{\"type\":\"input\",\"data\":\"x\"}"));
        Assert.Equal(new InputMessage("main", "x"), WebMessageParser.Parse("{\"type\":\"input\",\"term\":\"\",\"data\":\"x\"}"));
        Assert.Equal(new InputMessage("main", "x"), WebMessageParser.Parse("{\"type\":\"input\",\"term\":null,\"data\":\"x\"}"));
    }

    [Fact]
    public void Ungültige_Terminal_Kennung_wird_verworfen()
    {
        Assert.Null(WebMessageParser.Parse("{\"type\":\"input\",\"term\":\"../x\",\"data\":\"x\"}"));
        Assert.Null(WebMessageParser.Parse("{\"type\":\"input\",\"term\":\"a b\",\"data\":\"x\"}"));
        Assert.Null(WebMessageParser.Parse("{\"type\":\"input\",\"term\":\"main\\n\",\"data\":\"x\"}")); // $ allein ließe „\n“ am Ende zu
        Assert.Null(WebMessageParser.Parse("{\"type\":\"input\",\"term\":\"" + new string('a', 41) + "\",\"data\":\"x\"}"));
        Assert.Null(WebMessageParser.Parse("{\"type\":\"input\",\"term\":5,\"data\":\"x\"}"));        // nur Text, keine Zahl
        Assert.Null(WebMessageParser.Parse("{\"type\":\"bell\",\"term\":\"ä\"}"));

        var longest = new string('a', 40);
        Assert.Equal(new InputMessage(longest, "x"), WebMessageParser.Parse("{\"type\":\"input\",\"term\":\"" + longest + "\",\"data\":\"x\"}"));

        // Nachrichten ohne Terminalbezug lesen kein term.
        Assert.Equal(new CommandMessage("restart"), WebMessageParser.Parse("{\"type\":\"command\",\"term\":\"../x\",\"name\":\"restart\"}"));
    }

    [Fact]
    public void Drop_files_wird_erkannt()
    {
        Assert.Equal(new DropFilesMessage("main"), WebMessageParser.Parse("{\"type\":\"drop-files\",\"term\":\"main\"}"));
    }

    [Fact]
    public void Program_status_wird_als_Terminal_Nachricht_gelesen()
    {
        Assert.Equal(new ProgramStatusMessage("main", "state=idle"),
                     WebMessageParser.Parse("""{"type":"program-status","term":"main","data":"state=idle"}"""));

        // term wie jede Terminal-Nachricht: fehlt = main, eine andere gültige Kennung bleibt, eine ungültige verwirft.
        Assert.Equal(new ProgramStatusMessage("main", "state=working:progress=42"),
                     WebMessageParser.Parse("""{"type":"program-status","data":"state=working:progress=42"}"""));
        Assert.Equal(new ProgramStatusMessage("tm-1", "state=done"),
                     WebMessageParser.Parse("""{"type":"program-status","term":"tm-1","data":"state=done"}"""));
        Assert.Null(WebMessageParser.Parse("""{"type":"program-status","term":"../x","data":"state=idle"}"""));

        // data roh: Der Parser prüft nichts darin (fehlt = "", überlang bleibt), das entscheidet ProgramStatus.Parse.
        Assert.Equal(new ProgramStatusMessage("main", ""), WebMessageParser.Parse("""{"type":"program-status"}"""));
        var longData = "state=idle:" + new string('x', ProgramStatus.MaxDataLength);
        Assert.Equal(new ProgramStatusMessage("main", longData),
                     WebMessageParser.Parse("{\"type\":\"program-status\",\"data\":\"" + longData + "\"}"));
        Assert.Null(ProgramStatus.Parse(longData));

        // Terminal-Nachricht: Typname aus dem Protokoll, nur das Hauptfenster nimmt sie an.
        var message = new ProgramStatusMessage("main", "state=idle");
        Assert.Equal("program-status", WebMessageParser.TypeName(message));
        Assert.True(WebMessageParser.IsTerminalMessage(message));
        Assert.False(AgentWindowMessages.Accepts(message, out var reason));
        Assert.Equal("kein Terminal", reason);
    }

    [Fact]
    public void Workflow_Fenster_und_Bereit_sind_unbekannt()   // das Workflow-Fenster fiel
    {
        // Wie jeder unbekannte Typ: Parse liefert null, der WebViewHost verwirft die Nachricht mit einer Protokollzeile.
        Assert.Null(WebMessageParser.Parse("""{"type":"workflow-window","runKey":"wf_123-abc:x"}"""));
        Assert.Null(WebMessageParser.Parse("""{"type":"workflow-ready","runKey":"toolu_01AB"}"""));
        Assert.Null(WebMessageParser.Parse("""{"type":"workflow-window"}"""));
        Assert.Null(WebMessageParser.Parse("""{"type":"workflow-ready","term":"main"}"""));
        Assert.DoesNotContain(MessageTypes(), t => t.Name.StartsWith("Workflow", StringComparison.Ordinal));
        Assert.Null(typeof(HostMessages).GetMethod("Workflow"));

        // Die Regel für runKey bleibt (Ziel von agent-window-open).
        Assert.True(WebMessageParser.IsValidRunKey("run-1"));
        Assert.True(WebMessageParser.IsValidRunKey(new string('k', 80)));
        Assert.False(WebMessageParser.IsValidRunKey(new string('k', 81)));
        Assert.False(WebMessageParser.IsValidRunKey(null));
    }

    /// <summary>Alle Nachrichtentypen JS → Host der Core-Assembly (nicht abstrakte Unterklassen von WebMessage).</summary>
    private static List<Type> MessageTypes() => typeof(WebMessage).Assembly.GetTypes()
        .Where(t => t.IsSubclassOf(typeof(WebMessage)) && !t.IsAbstract)
        .ToList();

    private static string NameOf(Type type) =>
        WebMessageParser.TypeName((WebMessage)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type));

    [Fact]
    public void Typname_jeder_Nachricht_ist_der_aus_dem_Protokoll()   // eine Tabelle der Namen (WebMessageParser)
    {
        var types = MessageTypes();
        Assert.Equal(146, types.Count);   // kommt ein Typ hinzu, gehört er in TypeName und hierher
        foreach (var type in types)
        {
            var name = NameOf(type);
            Assert.NotEqual(type.Name, name);
            // Der Name ergibt beim Parsen wieder genau diesen Typ (runKey als gültiges Ziel von agent-window-open, term
            // fehlt = main, die Pflichtfelder der Datei-Nachrichten aus RequiredFields).
            var parsed = WebMessageParser.Parse(Msg(name, [("runKey", "\"run-1\""), .. RequiredFields(name)]));
            Assert.IsType(type, parsed);
        }
        Assert.Equal("clipboard-write", WebMessageParser.TypeName(new ClipboardWriteMessage("main", "x")));
        Assert.Equal("agent-window-open", WebMessageParser.TypeName(new AgentWindowOpenMessage("run-1", null)));
        Assert.Equal("show-in-main", WebMessageParser.TypeName(new ShowInMainMessage(@"C:\a.md", null, null)));
    }

    [Fact]
    public void Terminal_Nachricht_ist_jede_mit_term()   // Grund im Protokoll des Agentenfensters
    {
        foreach (var type in MessageTypes())
        {
            var message = (WebMessage)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
            Assert.True(type.GetProperty("Term") is not null == WebMessageParser.IsTerminalMessage(message), NameOf(type));
        }
        Assert.True(WebMessageParser.IsTerminalMessage(new InputMessage("main", "x")));
        Assert.False(WebMessageParser.IsTerminalMessage(new GitDiffRequest(@"C:\a.md")));
        Assert.False(WebMessageParser.IsTerminalMessage(new CommandMessage("restart")));
        Assert.False(WebMessageParser.IsTerminalMessage(new OpenLinkMessage("https://example.com")));
        Assert.Throws<ArgumentNullException>(() => WebMessageParser.IsTerminalMessage(null!));
    }

    // die feste Liste des Routers im Agentenfenster als reine Funktion.
    private static readonly string[] AgentWindowAccepted =
    [
        "agents-ready", "agent-detail", "messages-request", "clipboard-write", "log", "open-file", "reveal-file",
        "editor-chosen", "show-in-main",
        "history-request",   // Ansicht „Verlauf“
        "open-link",         // Web-Links der Detailansicht (Markdown)
        "guide-request", "guide-seen", "guide-reset", "guide-enabled",
    ];

    [Fact]
    public void Agentenfenster_nimmt_nur_die_feste_Liste_an()   // jeder Typ ist bewusst eingeordnet
    {
        foreach (var type in MessageTypes())
        {
            var message = (WebMessage)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
            var name = NameOf(type);
            var accepted = AgentWindowMessages.Accepts(message, out var reason);
            if (name == "command")
            {
                // Ohne Name (uninitialisiert: null) nie angenommen; der Name close ist unten geprüft.
                Assert.False(accepted, name);
                continue;
            }
            if (AgentWindowAccepted.Contains(name))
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
        // Jeder Typ der Liste existiert (Tippfehler in der Liste fielen sonst nicht auf).
        var names = MessageTypes().Select(NameOf).ToHashSet();
        foreach (var n in AgentWindowAccepted) Assert.Contains(n, names);
        Assert.Equal(146, names.Count);   // ein neuer Typ lässt Typname_jeder_Nachricht_ist_der_aus_dem_Protokoll und diesen Test scheitern
    }

    [Fact]
    public void Agentenfenster_command_nur_close()
    {
        Assert.True(AgentWindowMessages.Accepts(new CommandMessage("close"), out var reason));
        Assert.Equal("", reason);
        Assert.False(AgentWindowMessages.Accepts(new CommandMessage("restart"), out reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(AgentWindowMessages.Accepts(new CommandMessage("devtools"), out reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(AgentWindowMessages.Accepts(new CommandMessage("Close"), out _));
    }

    // ---- Agenten-Archiv: die 18 Nachrichten des Archivfensters, streng gelesen

    private const string AKey = "0b1c2d3e-uuid/a3f9c2d1e0b4a5c6#20261105-134500";

    public static IEnumerable<object[]> ArchivNachrichten()
    {
        static object[] Case(string json, bool valid) => [json, valid];
        // ohne Felder
        foreach (var t in new[] { "archive-open", "archive-ready", "archive-pack-cancel", "archive-packed-list",
                     "archive-close-packed", "archive-locations", "archive-rebuild" })
        {
            yield return Case("{\"type\":\"" + t + "\"}", true);
            yield return Case("{\"type\":\"" + t + "\",\"term\":7,\"x\":1}", true);
        }
        // archive-search
        yield return Case("""{"type":"archive-search","query":"Fisch"}""", true);
        yield return Case("""{"type":"archive-search","query":"ab"}""", true);   // Länge 1–2 bleibt gültig: den Hinweis gibt der Host
        yield return Case("""{"type":"archive-search","query":"Fisch","project":"F--Meine-Projekte-Mein-Projekt","from":"2026-10-01","to":"2026-10-31","cursor":"123;456;3,1,7;2"}""", true);
        yield return Case("""{"type":"archive-search","query":"x","project":null,"from":null,"to":null,"cursor":null}""", true);
        yield return Case("""{"type":"archive-search","query":"x","from":"2026-10-31","to":"2026-10-31"}""", true);
        yield return Case("""{"type":"archive-search"}""", false);
        yield return Case("""{"type":"archive-search","query":""}""", false);
        yield return Case("""{"type":"archive-search","query":5}""", false);
        yield return Case("{\"type\":\"archive-search\",\"query\":\"" + new string('q', 200) + "\"}", true);
        yield return Case("{\"type\":\"archive-search\",\"query\":\"" + new string('q', 201) + "\"}", false);
        yield return Case("""{"type":"archive-search","query":"x","from":"2026-11-01","to":"2026-10-31"}""", false);   // from > to
        yield return Case("""{"type":"archive-search","query":"x","from":"2026-10-1"}""", false);
        yield return Case("""{"type":"archive-search","query":"x","from":"2026-02-30"}""", false);
        yield return Case("""{"type":"archive-search","query":"x","from":"2026-10-01T00:00:00"}""", false);
        yield return Case("""{"type":"archive-search","query":"x","to":20261031}""", false);
        yield return Case("""{"type":"archive-search","query":"x","project":""}""", false);
        yield return Case("""{"type":"archive-search","query":"x","project":"a b"}""", false);
        yield return Case("""{"type":"archive-search","query":"x","project":"a/b"}""", false);
        yield return Case("""{"type":"archive-search","query":"x","project":".."}""", false);
        yield return Case("{\"type\":\"archive-search\",\"query\":\"x\",\"project\":\"" + new string('p', 256) + "\"}", false);
        yield return Case("{\"type\":\"archive-search\",\"query\":\"x\",\"project\":\"" + new string('p', 255) + "\"}", true);
        yield return Case("""{"type":"archive-search","query":"x","cursor":""}""", false);
        yield return Case("""{"type":"archive-search","query":"x","cursor":"a b"}""", false);
        yield return Case("""{"type":"archive-search","query":"x","cursor":"ä"}""", false);
        yield return Case("{\"type\":\"archive-search\",\"query\":\"x\",\"cursor\":\"" + new string('c', 65_536) + "\"}", true);
        yield return Case("{\"type\":\"archive-search\",\"query\":\"x\",\"cursor\":\"" + new string('c', 65_537) + "\"}", false);
        yield return Case("""{"type":"archive-search","query":"x","cursor":"638|0b1c-uuid"}""", true);
        // archive-sessions
        yield return Case("""{"type":"archive-sessions"}""", true);
        yield return Case("""{"type":"archive-sessions","project":"p","from":"2026-10-01","cursor":"1|2"}""", true);
        yield return Case("""{"type":"archive-sessions","from":"2026-10-01","to":"2026-09-30"}""", false);
        yield return Case("""{"type":"archive-sessions","cursor":"a b"}""", false);
        // archive-agent
        yield return Case("{\"type\":\"archive-agent\",\"key\":\"" + AKey + "\"}", true);
        yield return Case("""{"type":"archive-agent","key":"0b1c-uuid/main","query":"Fisch"}""", true);
        yield return Case("""{"type":"archive-agent","key":"0b1c-uuid/main","query":null}""", true);
        yield return Case("""{"type":"archive-agent","key":"0b1c-uuid/main","query":""}""", false);
        yield return Case("""{"type":"archive-agent"}""", false);
        yield return Case("""{"type":"archive-agent","key":""}""", false);
        yield return Case("""{"type":"archive-agent","key":"a b"}""", false);
        yield return Case("""{"type":"archive-agent","key":"a\\b"}""", false);
        yield return Case("""{"type":"archive-agent","key":7}""", false);
        yield return Case("{\"type\":\"archive-agent\",\"key\":\"" + new string('k', 200) + "\"}", true);
        yield return Case("{\"type\":\"archive-agent\",\"key\":\"" + new string('k', 201) + "\"}", false);
        // archive-counts
        yield return Case("""{"type":"archive-counts","keys":["a/main","b/c1#20261105-134500"],"query":"x"}""", true);
        yield return Case("""{"type":"archive-counts","keys":["a/main"]}""", false);
        yield return Case("""{"type":"archive-counts","keys":[],"query":"x"}""", false);
        yield return Case("""{"type":"archive-counts","keys":"a/main","query":"x"}""", false);
        yield return Case("""{"type":"archive-counts","keys":["a/main",7],"query":"x"}""", false);
        yield return Case("""{"type":"archive-counts","keys":["a b"],"query":"x"}""", false);
        yield return Case("{\"type\":\"archive-counts\",\"query\":\"x\",\"keys\":[" + string.Join(",", Enumerable.Range(0, 200).Select(i => $"\"s{i}/main\"")) + "]}", true);
        yield return Case("{\"type\":\"archive-counts\",\"query\":\"x\",\"keys\":[" + string.Join(",", Enumerable.Range(0, 201).Select(i => $"\"s{i}/main\"")) + "]}", false);
        // archive-raw
        yield return Case("""{"type":"archive-raw","key":"a/main","item":0}""", true);
        yield return Case("""{"type":"archive-raw","key":"a/main","item":12345}""", true);
        yield return Case("""{"type":"archive-raw","key":"a/main","item":-1}""", false);
        yield return Case("""{"type":"archive-raw","key":"a/main","item":1.5}""", false);
        yield return Case("""{"type":"archive-raw","key":"a/main","item":"3"}""", false);
        yield return Case("""{"type":"archive-raw","key":"a/main"}""", false);
        yield return Case("""{"type":"archive-raw","item":3}""", false);
        // archive-pack-preview / archive-pack: beide Daten Pflicht
        foreach (var t in new[] { "archive-pack-preview", "archive-pack" })
        {
            var head = "{\"type\":\"" + t + "\",";
            yield return Case(head + "\"from\":\"2026-10-01\",\"to\":\"2026-10-31\"}", true);
            yield return Case(head + "\"from\":\"2026-10-05\",\"to\":\"2026-10-05\"}", true);
            yield return Case(head + "\"from\":\"2026-10-01\"}", false);
            yield return Case(head + "\"to\":\"2026-10-31\"}", false);
            yield return Case(head + "\"from\":null,\"to\":\"2026-10-31\"}", false);
            yield return Case(head + "\"from\":\"2026-11-01\",\"to\":\"2026-10-31\"}", false);
            yield return Case(head + "\"from\":\"01.10.2026\",\"to\":\"2026-10-31\"}", false);
        }
        // archive-open-packed
        yield return Case("""{"type":"archive-open-packed"}""", true);
        yield return Case("""{"type":"archive-open-packed","path":null}""", true);
        yield return Case("""{"type":"archive-open-packed","path":"C:\\a\\gepackt\\archiv-2026-10-01_2026-10-31.zip"}""", true);
        yield return Case("""{"type":"archive-open-packed","path":""}""", false);
        yield return Case("""{"type":"archive-open-packed","path":5}""", false);
        yield return Case("""{"type":"archive-open-packed","path":"C:\\a\u0000b"}""", false);
        // archive-choose-folder
        yield return Case("""{"type":"archive-choose-folder","target":"default"}""", true);
        yield return Case("""{"type":"archive-choose-folder","target":"project-new"}""", true);
        yield return Case("""{"type":"archive-choose-folder","target":"default","project":null}""", true);
        yield return Case("""{"type":"archive-choose-folder","target":"project","project":"C:\\proj"}""", true);
        yield return Case("""{"type":"archive-choose-folder","target":"project"}""", false);
        yield return Case("""{"type":"archive-choose-folder","target":"project","project":""}""", false);
        yield return Case("""{"type":"archive-choose-folder","target":"default","project":"C:\\proj"}""", false);
        yield return Case("""{"type":"archive-choose-folder","target":"project-new","project":"C:\\proj"}""", false);
        yield return Case("""{"type":"archive-choose-folder","target":"other"}""", false);
        yield return Case("""{"type":"archive-choose-folder","target":"Default"}""", false);
        yield return Case("""{"type":"archive-choose-folder"}""", false);
        yield return Case("""{"type":"archive-choose-folder","target":"default","move":"ja"}""", true);   // move wird überlesen
        // archive-folder-answer
        yield return Case("""{"type":"archive-folder-answer","id":1,"choice":"move"}""", true);
        yield return Case("""{"type":"archive-folder-answer","id":1,"choice":"yes"}""", false);
        yield return Case("""{"type":"archive-folder-answer","id":0,"choice":"keep"}""", false);
        // archive-remove-project / archive-move
        yield return Case("""{"type":"archive-remove-project","path":"C:\\proj"}""", true);
        yield return Case("""{"type":"archive-remove-project"}""", false);
        yield return Case("""{"type":"archive-remove-project","path":""}""", false);
        yield return Case("""{"type":"archive-move","from":"C:\\alt","to":"D:\\neu"}""", true);
        yield return Case("""{"type":"archive-move","from":"C:\\alt"}""", false);
        yield return Case("""{"type":"archive-move","to":"D:\\neu"}""", false);
        yield return Case("""{"type":"archive-move","from":"","to":"D:\\neu"}""", false);
        yield return Case("""{"type":"archive-move","from":"C:\\alt","to":7}""", false);
    }

    [Theory, MemberData(nameof(ArchivNachrichten))]
    public void Archivnachrichten_werden_streng_gelesen(string json, bool gueltig)
    {
        var parsed = P(json);
        if (!gueltig) { Assert.Null(parsed); return; }
        Assert.NotNull(parsed);
        Assert.False(WebMessageParser.IsTerminalMessage(parsed));
        Assert.StartsWith("archive-", WebMessageParser.TypeName(parsed), StringComparison.Ordinal);
    }

    [Fact]
    public void Archivnachrichten_tragen_ihre_Felder()
    {
        Assert.Equal(new ArchiveOpenMessage(), P("""{"type":"archive-open"}"""));
        Assert.Equal(new ArchiveReadyMessage(), P("""{"type":"archive-ready"}"""));
        Assert.Equal(new ArchiveSearchRequest("Fisch", null, null, null, null), P("""{"type":"archive-search","query":"Fisch"}"""));
        Assert.Equal(new ArchiveSearchRequest("Fisch", "F--p", new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), "1;2;3,1;2"),
            P("""{"type":"archive-search","query":"Fisch","project":"F--p","from":"2026-10-01","to":"2026-10-31","cursor":"1;2;3,1;2"}"""));
        Assert.Equal(new ArchiveSessionsRequest("p", new DateOnly(2026, 10, 1), null, "c1"),
            P("""{"type":"archive-sessions","project":"p","from":"2026-10-01","cursor":"c1"}"""));
        Assert.Equal(new ArchiveAgentRequest(AKey, null), P("{\"type\":\"archive-agent\",\"key\":\"" + AKey + "\"}"));
        Assert.Equal(new ArchiveAgentRequest("s/main", "Fisch"), P("""{"type":"archive-agent","key":"s/main","query":"Fisch"}"""));
        var counts = Assert.IsType<ArchiveCountsRequest>(P("""{"type":"archive-counts","keys":["a/main","b/c1"],"query":"x"}"""));
        Assert.Equal(["a/main", "b/c1"], counts.Keys);
        Assert.Equal("x", counts.Query);
        Assert.Equal(new ArchiveRawRequest("a/main", 4), P("""{"type":"archive-raw","key":"a/main","item":4}"""));
        Assert.Equal(new ArchivePackPreviewRequest(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)),
            P("""{"type":"archive-pack-preview","from":"2026-10-01","to":"2026-10-31"}"""));
        Assert.Equal(new ArchivePackRequest(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)),
            P("""{"type":"archive-pack","from":"2026-10-01","to":"2026-10-31"}"""));
        Assert.Equal(new ArchiveOpenPackedMessage(null), P("""{"type":"archive-open-packed"}"""));
        Assert.Equal(new ArchiveOpenPackedMessage(@"C:\a.zip"), P("""{"type":"archive-open-packed","path":"C:\\a.zip"}"""));
        Assert.Equal(new ArchiveChooseFolderMessage("default", null), P("""{"type":"archive-choose-folder","target":"default"}"""));
        Assert.Equal(new ArchiveChooseFolderMessage("project", @"C:\proj"), P("""{"type":"archive-choose-folder","target":"project","project":"C:\\proj"}"""));
        Assert.Equal(new ArchiveRemoveProjectMessage(@"C:\proj"), P("""{"type":"archive-remove-project","path":"C:\\proj"}"""));
        Assert.Equal(new ArchiveMoveMessage(@"C:\alt", @"D:\neu"), P("""{"type":"archive-move","from":"C:\\alt","to":"D:\\neu"}"""));
        Assert.Equal(new ArchiveRebuildMessage(), P("""{"type":"archive-rebuild"}"""));
        Assert.Equal(new ArchivePackCancelMessage(), P("""{"type":"archive-pack-cancel"}"""));
        Assert.Equal(new ArchivePackedListRequest(), P("""{"type":"archive-packed-list"}"""));
        Assert.Equal(new ArchiveClosePackedMessage(), P("""{"type":"archive-close-packed"}"""));
        Assert.Equal(new ArchiveLocationsRequest(), P("""{"type":"archive-locations"}"""));
        Assert.Equal(new ArchiveFolderAnswerMessage(4, "cancel"), P("""{"type":"archive-folder-answer","id":4,"choice":"cancel"}"""));
    }

    [Fact]
    public void Archivfenster_Nachricht_Host_an_Hauptseite()
    {
        Assert.Equal("""{"type":"archive-window","open":true}""", HostMessages.ArchiveWindowState(true));
        Assert.Equal("""{"type":"archive-window","open":false}""", HostMessages.ArchiveWindowState(false));
        Assert.Equal("https://cockpit.example/archive.html", CockpitOrigin.ArchivePage);
        Assert.True(CockpitOrigin.IsInternal(CockpitOrigin.ArchivePage));
    }

    [Fact]
    public void Archivstatus_an_die_Seite()
    {
        var status = new ArchiveStatus("copy", 5, 9, 0.5, new DateTimeOffset(2026, 11, 6, 14, 32, 0, TimeSpan.FromHours(1)),
            1136, 3_400_000_000, 2, 1_100_000_000, ArchiveSpaceState.Low, 8L << 30, "F:", null, [@"E:\weg"], 3, null, 1,
            [@"G:\fremd"]);

        Assert.Equal(
            """{"type":"archive-state","phase":"copy","done":5,"total":9,"completeness":0.5,"lastSync":"2026-11-06T14:32:00+01:00","sessions":1136,"bytes":3400000000,"packedCount":2,"packedBytes":1100000000,"space":"low","freeBytes":8589934592,"drive":"F:","room":null,"unreachable":["E:\\weg"],"skippedFiles":3,"invalidSource":null,"leftovers":1,"busy":["G:\\fremd"]}""",
            HostMessages.ArchiveState(status));
        Assert.Contains("\"space\":\"paused\"", HostMessages.ArchiveState(status with { Space = ArchiveSpaceState.Paused }));
        Assert.Contains("\"space\":\"ok\"", HostMessages.ArchiveState(status with { Space = ArchiveSpaceState.Ok }));
        Assert.Contains("\"lastSync\":null", HostMessages.ArchiveState(status with { LastSync = null }));
    }

    [Fact]
    public void ArchiveState_mit_room()
    {
        var room = new ArchiveRoom("C:", 6L << 30, ArchiveDefaultPlace.Estimate(4L << 30));
        var status = ArchiveStatus.Empty(true, null) with { Room = room, SetUpFolder = @"C:\U\AppData\Local\ClaudeCockpit\archiv" };

        var text = HostMessages.ArchiveState(status);
        using var doc = JsonDocument.Parse(text);
        var json = doc.RootElement;

        var r = json.GetProperty("room");
        Assert.Equal(["drive", "freeBytes", "neededBytes"], r.EnumerateObject().Select(p => p.Name));
        Assert.Equal("C:", r.GetProperty("drive").GetString());
        Assert.Equal(6L << 30, r.GetProperty("freeBytes").GetInt64());
        Assert.Equal(ArchiveDefaultPlace.Estimate(4L << 30) + ArchiveSpace.LowBytes, r.GetProperty("neededBytes").GetInt64());
        Assert.False(json.TryGetProperty("needsFolder", out _));   // entfällt
        Assert.False(json.TryGetProperty("setUpFolder", out _));   // nur Hinweisleiste des Hauptfensters, nie an die Seite
        Assert.DoesNotContain("ClaudeCockpit", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ArchiveState_ohne_room_null()
    {
        using var doc = JsonDocument.Parse(HostMessages.ArchiveState(ArchiveStatus.Empty(true, null)));
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("room").ValueKind);
        Assert.False(doc.RootElement.TryGetProperty("needsFolder", out _));
        Assert.False(doc.RootElement.TryGetProperty("setUpFolder", out _));
    }

    [Fact]
    public void CentralArchive_mit_room()   // Grund „zu wenig Platz“ für die Zentrale
    {
        var room = new StatusArchiveRoom("C:", 6L << 30, 17L << 30);
        Assert.Equal(
            """{"type":"central-archive","enabled":true,"readable":0,"places":0,"room":{"drive":"C:","freeBytes":6442450944,"neededBytes":18253611008}}""",
            HostMessages.CentralArchive(true, 0, 0, room));

        using var doc = JsonDocument.Parse(HostMessages.CentralArchive(true, 0, 2, room));
        var r = doc.RootElement.GetProperty("room");
        Assert.Equal(["drive", "freeBytes", "neededBytes"], r.EnumerateObject().Select(p => p.Name));   // wie archive-state.room

        // Aus einer fremden Datei: Laufwerk leer oder fehlend → null (die Seite sagt dann „dem Laufwerk“), Bytes nie negativ.
        Assert.Equal(
            """{"type":"central-archive","enabled":true,"readable":0,"places":0,"room":{"drive":null,"freeBytes":0,"neededBytes":0}}""",
            HostMessages.CentralArchive(true, 0, 0, new StatusArchiveRoom(" ", -1, -5)));
        Assert.Contains("\"drive\":null", HostMessages.CentralArchive(true, 0, 0, new StatusArchiveRoom(null!, 1, 2)), StringComparison.Ordinal);
    }

    [Fact]
    public void CentralArchive_ohne_room_null()
    {
        Assert.Equal("""{"type":"central-archive","enabled":true,"readable":2,"places":3,"room":null}""", HostMessages.CentralArchive(true, 2, 3));
        Assert.Equal("""{"type":"central-archive","enabled":false,"readable":0,"places":0,"room":null}""",
                     HostMessages.CentralArchive(false, 0, 0, null));
        using var doc = JsonDocument.Parse(HostMessages.CentralArchive(true, 1, 1));
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("room").ValueKind);
    }

    [Fact]
    public void Agentenfenster_verwirft_Archivnachrichten()
    {
        var archive = MessageTypes().Where(t => NameOf(t).StartsWith("archive-", StringComparison.Ordinal)).ToList();
        Assert.Equal(19, archive.Count);
        foreach (var type in archive)
        {
            var message = (WebMessage)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
            Assert.False(AgentWindowMessages.Accepts(message, out var reason), NameOf(type));
            Assert.Equal("nur im Hauptfenster", reason);
        }
    }

    [Fact]
    public void Agentenfenster_verwirft_Terminal_Nachrichten_mit_Grund_kein_Terminal()
    {
        WebMessage[] terminal =
        [
            new InputMessage("main", "x"), new BinaryMessage("main", "x"), new ResizeMessage("main", 80, 24),
            new PasteRequestMessage("main"), new ReadyMessage("main", 80, 24), new BellMessage("main"),
            new ProgramStatusMessage("main", "state=idle"),   // nur das Hauptfenster
        ];
        foreach (var message in terminal)
        {
            Assert.False(AgentWindowMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("kein Terminal", reason);
        }
        Assert.True(AgentWindowMessages.Accepts(new OpenLinkMessage("https://x"), out var r2));
        Assert.Equal("", r2);
        Assert.False(AgentWindowMessages.Accepts(new InputMessage("main", "x"), out _));   // input bleibt verworfen
        Assert.False(AgentWindowMessages.Accepts(new AgentWindowOpenMessage("run-1", null), out var r3));
        Assert.Equal("nur im Hauptfenster", r3);
    }

    // ---- Nachrichten des Vorschaufensters; Pflicht ist nur tab (bei preview-undock auch
    //      path), jedes andere fehlende oder ungültige Feld bekommt seinen Standardwert.

    [Fact]
    public void Parse_preview_undock_mit_Zustand()
    {
        var json = """{"type":"preview-undock","tab":"p3","path":"C:\\w\\a.md","kind":"doc","state":{"view":"changes","diffSource":"head","top":120,"left":4,"query":"Zeile"}}""";
        var message = Assert.IsType<PreviewUndockMessage>(P(json));
        Assert.Equal("p3", message.Tab);
        Assert.Equal(@"C:\w\a.md", message.Path);
        Assert.Equal("doc", message.Kind);
        Assert.Equal(new PreviewViewState("changes", "head", null, 0, 120, 4, false, null, "Zeile"), message.State);
        var bare = Assert.IsType<PreviewUndockMessage>(P("""{"type":"preview-undock","tab":"p3","path":"C:\\w\\a.md"}"""));
        Assert.Null(bare.Kind);
        Assert.Equal(PreviewViewState.Default, bare.State);
        var full = Assert.IsType<PreviewUndockMessage>(P(
            """{"type":"preview-undock","tab":"p3","path":"C:\\w\\a.md","kind":"program","state":{"view":"preview","diffSource":"session","line":40,"offset":5,"top":0,"left":0,"end":true,"anchor":"abschnitt-2","query":"x"}}"""));
        Assert.Equal(new PreviewViewState("preview", "session", 40, 5, 0, 0, true, "abschnitt-2", "x"), full.State);
        foreach (var kind in new[] { "doc", "text", "program", "unknown" })
            Assert.Equal(kind, Assert.IsType<PreviewUndockMessage>(P(Msg("preview-undock", [.. RequiredFields("preview-undock"), ("kind", Quoted(kind))]))).Kind);
    }

    public static TheoryData<string, string> UngueltigeUndockFelder() => new()
    {
        { "kind", "\"exe\"" }, { "kind", "\"Doc\"" }, { "kind", "5" },
        { "state", "\"x\"" }, { "state", "[]" }, { "state", "null" },
        { "state.view", "\"editor\"" }, { "state.view", "\"Preview\"" },
        { "state.diffSource", "\"HEAD\"" }, { "state.diffSource", "5" },
        { "state.line", "0" }, { "state.line", "1.5" }, { "state.line", "10000001" }, { "state.line", "\"5\"" },
        { "state.offset", "100001" }, { "state.offset", "-1" },
        { "state.top", "-1" }, { "state.top", "10000001" },
        { "state.left", "10000001" }, { "state.left", "-2" },
        { "state.end", "\"ja\"" }, { "state.end", "1" },
        { "state.anchor", "\"a\\nb\"" }, { "state.anchor", Quoted(new string('a', 201)) }, { "state.anchor", "\"\"" },
        { "state.query", Quoted(new string('q', 201)) }, { "state.query", "\"\"" }, { "state.query", "5" },
    };

    [Theory]
    [MemberData(nameof(UngueltigeUndockFelder))]
    public void Parse_preview_undock_ungueltige_Felder_bekommen_Standardwerte(string field, string json)
    {
        var extra = field.StartsWith("state.", StringComparison.Ordinal)
            ? ("state", "{\"" + field[6..] + "\":" + json + "}")
            : (field, json);
        var message = Assert.IsType<PreviewUndockMessage>(P(Msg("preview-undock", [.. RequiredFields("preview-undock"), extra])));
        Assert.Null(message.Kind);
        Assert.Equal(PreviewViewState.Default, message.State);
        Assert.Equal("t1", message.Tab);
    }

    [Fact]
    public void Parse_preview_undock_ohne_Kennung_oder_Pfad_verworfen()
    {
        Assert.NotNull(P(Msg("preview-undock", RequiredFields("preview-undock"))));
        Assert.Null(P(MsgWith("preview-undock", "tab", null)));
        Assert.Null(P(MsgWith("preview-undock", "tab", "\"a b\"")));
        Assert.Null(P(MsgWith("preview-undock", "tab", "\"\"")));
        Assert.Null(P(MsgWith("preview-undock", "path", null)));
        Assert.Null(P(MsgWith("preview-undock", "path", "1")));
    }

    [Fact]
    public void Parse_preview_reveal()
    {
        var all = Assert.IsType<PreviewRevealRequest>(P(
            """{"type":"preview-reveal","tab":"p3","view":"changes","line":12,"query":"x","anchor":"s-1","diffSource":"head"}"""));
        Assert.Equal(new PreviewRevealRequest("p3", "changes", 12, "x", "s-1", "head"), all);
        Assert.Equal(new PreviewRevealRequest("p3", null, null, null, null, null), P("""{"type":"preview-reveal","tab":"p3"}"""));
        Assert.Equal(new PreviewRevealRequest("p3", null, null, null, null, null),
            P("""{"type":"preview-reveal","tab":"p3","view":"x","line":0,"query":"","anchor":"a\nb","diffSource":"HEAD"}"""));
        Assert.Equal(new PreviewRevealRequest("p3", "preview", null, null, null, "session"),
            P("""{"type":"preview-reveal","tab":"p3","view":"preview","line":1.5,"diffSource":"session"}"""));
        var longAnchor = Assert.IsType<PreviewRevealRequest>(P(Msg("preview-reveal", [("tab", "\"p3\""), ("anchor", Quoted(new string('a', 201))), ("query", Quoted(new string('q', 201)))])));
        Assert.Null(longAnchor.Anchor);
        Assert.Null(longAnchor.Query);
        Assert.Equal(200, Assert.IsType<PreviewRevealRequest>(P(Msg("preview-reveal", [("tab", "\"p3\""), ("anchor", Quoted(new string('a', 200)))]))).Anchor!.Length);
        Assert.Null(P("""{"type":"preview-reveal"}"""));
        Assert.Null(P("""{"type":"preview-reveal","tab":"a b"}"""));
    }

    [Fact]
    public void Parse_preview_ready_und_dock()
    {
        Assert.IsType<PreviewReadyMessage>(P("""{"type":"preview-ready"}"""));
        var dock = Assert.IsType<PreviewDockMessage>(P("""{"type":"preview-dock","tab":"p3","state":{"line":40,"offset":5}}"""));
        Assert.Equal("p3", dock.Tab);
        Assert.Equal(PreviewViewState.Default with { Line = 40, Offset = 5 }, dock.State);
        Assert.Equal(PreviewViewState.Default, Assert.IsType<PreviewDockMessage>(P("""{"type":"preview-dock","tab":"p3"}""")).State);
        Assert.Null(P("""{"type":"preview-dock"}"""));
        Assert.Null(P("""{"type":"preview-dock","tab":""}"""));
    }

    [Fact]
    public void Parse_show_in_main_mit_Sprungmarke()
    {
        Assert.Equal(new ShowInMainMessage(@"C:\p\plan.md", null, null, "abschnitt-2"),
            P("""{"type":"show-in-main","path":"C:\\p\\plan.md","anchor":"abschnitt-2"}"""));
        Assert.Equal(new ShowInMainMessage(@"C:\p\plan.md", null, null), P("""{"type":"show-in-main","path":"C:\\p\\plan.md","anchor":"a\nb"}"""));
        var longAnchor = Assert.IsType<ShowInMainMessage>(P(Msg("show-in-main", [.. RequiredFields("show-in-main"), ("anchor", Quoted(new string('a', 201)))])));
        Assert.Null(longAnchor.Anchor);
        Assert.Null(Assert.IsType<ShowInMainMessage>(P(MsgWith("show-in-main", "anchor", "5"))).Anchor);
    }

    [Fact]
    public void Host_Nachrichten_des_Vorschaufensters()
    {
        var entry = new PreviewWindowEntry("p3", @"C:\w\a.md", "doc", PreviewViewState.Default);
        const string state = """{"view":"preview","diffSource":"session","line":null,"offset":0,"top":null,"left":0,"end":false,"anchor":null,"query":null}""";
        Assert.Equal("""{"type":"preview-windows","tabs":[{"tab":"p3","path":"C:\\w\\a.md"}]}""", HostMessages.PreviewWindows([entry]));
        Assert.Equal("""{"type":"preview-windows","tabs":[]}""", HostMessages.PreviewWindows([]));
        Assert.Equal("""{"type":"preview-init","tab":"p3","path":"C:\\w\\a.md","kind":"doc","state":""" + state + "}", HostMessages.PreviewInit(entry));
        Assert.Equal("""{"type":"preview-docked","tab":"p3","path":"C:\\w\\a.md","kind":"doc","state":""" + state + "}", HostMessages.PreviewDocked(entry));
        Assert.Equal("""{"type":"preview-init","tab":"p3","path":"C:\\w\\a.md","kind":null,"state":{"view":"changes","diffSource":"head","line":7,"offset":2,"top":9,"left":1,"end":true,"anchor":"s","query":"q"}}""",
            HostMessages.PreviewInit(new("p3", @"C:\w\a.md", null, new("changes", "head", 7, 2, 9, 1, true, "s", "q"))));
        Assert.Equal("""{"type":"preview-reveal","tab":"p3","view":"preview","line":3,"query":"x","anchor":null,"diffSource":null}""",
            HostMessages.PreviewReveal(new("p3", "preview", 3, "x", null, null)));
        Assert.Equal("""{"type":"preview-show","path":"C:\\w\\a.md","line":3,"query":null,"anchor":"s"}""",
            HostMessages.PreviewShow(@"C:\w\a.md", 3, null, "s"));
        Assert.Equal("""{"type":"preview-show","path":"C:\\w\\a.md","line":null,"query":null,"anchor":null}""",
            HostMessages.PreviewShow(@"C:\w\a.md", null, null));
    }

    [Fact]
    public void Agent_detail_ohne_id_schließt()
    {
        // id "" = Detailansicht geschlossen, keine Aktualisierungen mehr.
        Assert.Equal(new AgentDetailRequest(""), WebMessageParser.Parse("""{"type":"agent-detail"}"""));
        Assert.Equal(new AgentDetailRequest(""), WebMessageParser.Parse("""{"type":"agent-detail","id":""}"""));
    }


    private static WebMessage? P(string json) => WebMessageParser.Parse(json);

    private static readonly string[] FileMessageTypes =
        ["open-file", "reveal-file", "file-changes", "git-diff", "preview-open", "preview-close", "preview-image", "search", "editor-chosen", "show-in-main"];

    /// <summary>Die Nachrichten mit <c>path</c>.</summary>
    private static readonly string[] PathMessageTypes =
        ["open-file", "reveal-file", "file-changes", "git-diff", "preview-open", "preview-image", "show-in-main", "preview-undock"];

    private const string APath = @"""C:\\a.md""";   // JSON-Text für C:\a.md

    /// <summary>Pflichtfelder je Typname als rohe JSON-Werte (Typname-Test, Tests der einzelnen Felder).</summary>
    private static (string Name, string? Json)[] RequiredFields(string type) => type switch
    {
        "open-file" or "reveal-file" or "file-changes" or "git-diff" or "show-in-main" => [("path", APath)],
        "preview-open" => [("tab", "\"t1\""), ("path", APath)],
        "preview-close" or "preview-reveal" or "preview-dock" => [("tab", "\"t1\"")],
        "preview-undock" => [("tab", "\"t1\""), ("path", APath)],
        "preview-image" => [("tab", "\"t1\""), ("id", "\"img-1\""), ("path", APath)],
        "search" => [("id", "1"), ("query", "\"\"")],
        "editor-chosen" => [("request", "1"), ("choice", "\"\"")],
        "close-background-chosen" => [("request", "1"), ("choice", "\"keep\"")],
        "update-auto-check" => [("on", "true")],
        "update-dialog" => [("open", "true")],
        "set-theme" => [("theme", "\"dark\"")],
        "set-term-scheme" => [("scheme", "\"windows\"")],
        "link-check" => [("id", "1"), ("items", "[\"a\"]")],
        "terminal-link-open" => [("path", "\"a\"")],
        "archive-search" => [("query", "\"x\"")],
        "archive-agent" or "archive-raw" => [("key", "\"s/main\""), ("item", "0")],
        "archive-counts" => [("keys", "[\"s/main\"]"), ("query", "\"x\"")],
        "archive-pack-preview" or "archive-pack" => [("from", "\"2026-10-01\""), ("to", "\"2026-10-31\"")],
        "archive-choose-folder" => [("target", "\"default\"")],
        "archive-folder-answer" => [("id", "1"), ("choice", "\"keep\"")],
        "session-switch-report" => [("id", "1"), ("result", "\"ok\"")],
        "session-switch-action" => [("action", "\"now\"")],
        "archive-remove-project" => [("path", APath)],
        "archive-move" => [("from", APath), ("to", APath)],
        "artifact-seen" => [("key", "\"k1\"")],
        "artifact-view-open" or "artifact-open-browser" => [("key", "\"k1\"")],
        "artifact-tab" => [("action", "\"select\""), ("key", "\"k1\"")],
        "artifact-view-bounds" => [("visible", "true"), ("x", "0"), ("y", "0"), ("width", "10"), ("height", "10")],
        "artifacts-in-app" or "tasks-mcp" or "stats-mcp" or "focus-view" => [("on", "true")],
        "voice-button-mode" => [("mode", "\"hold\"")],
        "guide-request" => [("known", "[{\"id\":\"central.projects\",\"v\":1}]")],
        "guide-seen" => [("items", "[]")],
        "guide-offer" => [("action", "\"shown\""), ("v", "1")],
        "guide-reset" => [("ids", "[]")],
        "guide-enabled" => [("on", "true")],
        "artifacts-project-visible" => [("visible", "true")],
        "artifacts-project-prefs" => [("sort", "\"recent\""), ("open", "false")],
        // Kennungen streng (AutoTask.IsValidId, AutoTaskRunFolders.IsRunId).
        "task-run-now" or "task-delete" or "task-open-folder" => [("taskId", "\"0000000a\"")],
        "task-stop" or "task-seen" or "task-detail" or "task-continue" or "central-task-continue" => [("taskId", "\"0000000a\""), ("runId", "\"20261117-080000\"")],
        "task-set-active" => [("taskId", "\"0000000a\""), ("active", "true")],
        "task-allow" => [("taskId", "\"0000000a\""), ("rules", "[\"WebSearch\"]")],
        "task-review" => [("taskId", "\"0000000a\""), ("action", "\"revert\"")],
        "task-rule-check" => [("rules", "[]")],
        "task-save" => [("task", "{}")],   // Formfehler je Feld, die Nachricht bleibt (TasksWindowMessagesTests)
        "task-preview" => [("schedule", "{\"kind\":\"manual\"}")],
        // nur bekannte Aktionen, data eine Kennung des Hosts.
        "banner-action" => [("id", "\"keep-cron\""), ("data", "\"cron-1\"")],
        // Kennungen streng (HandoffArguments.IsSessionId, HookOrigin.IsValidJobId).
        "central-select" => [("scope", "\"all\"")],
        "central-front" => [("pid", "4711")],
        "central-resume" or "central-copy-id" or "central-messages" => [("sessionId", "\"0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e\"")],
        "central-new" or "central-continue-last" or "central-hide" or "central-unhide" or "central-reveal" => [("cwd", APath)],
        "central-attach" => [("backgroundId", "\"ab12cd34\""), ("cwd", APath)],
        "central-prefs" => [("listMode", "\"project\""), ("period", "\"30d\""), ("onlyActive", "false")],
        // Nachrichten des Rahmens (central-side-front, central-side-end, frame-release, frame-request ohne Pflichtfeld).
        "central-frame-bounds" => [("x", "0"), ("y", "0"), ("width", "800"), ("height", "600")],
        "central-side-toggle" => [("sessionId", "\"0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e\""), ("raise", "true")],
        "central-release" or "central-reframe" => [("sessionId", "\"0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e\"")],
        "central-side-with" => [("sessionId", "\"0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e\""), ("withPid", "4712")],
        "central-area" => [("area", "\"files\"")],
        "central-stats-hint" => [("n", "1"), ("action", "\"seen\""), ("items", "[{\"key\":\"k\",\"level\":\"info\"}]")],
        _ => [],
    };

    /// <summary>JSON einer Nachricht: <c>type</c>, dann die Felder als rohe JSON-Werte; Wert null = Feld fehlt.</summary>
    private static string Msg(string type, params (string Name, string? Json)[] fields)
    {
        var json = new StringBuilder("{\"type\":\"").Append(type).Append('"');
        foreach (var (name, value) in fields)
        {
            if (value is not null) json.Append(",\"").Append(name).Append("\":").Append(value);
        }
        return json.Append('}').ToString();
    }

    /// <summary>Nachricht mit ihren Pflichtfeldern, ein Feld ersetzt bzw. ergänzt (<paramref name="json"/> null = fehlt).</summary>
    private static string MsgWith(string type, string name, string? json) =>
        Msg(type, [.. RequiredFields(type).Where(f => f.Name != name), (name, json)]);

    /// <summary>JSON-Text aus ASCII-Zeichen ohne Anführungszeichen und Backslash.</summary>
    private static string Quoted(string ascii) => "\"" + ascii + "\"";

    /// <summary>JSON-Text eines Pfads mit genau <paramref name="length"/> Zeichen (<c>C:/aaa…</c>).</summary>
    private static string PathOfLength(int length) => Quoted("C:/" + new string('a', length - 3));

    [Fact]
    public void Datei_Nachrichten_werden_erkannt()
    {
        Assert.Equal(new OpenFileMessage(@"C:\p\a.cs", 12, 3), P("""{"type":"open-file","path":"C:\\p\\a.cs","line":12,"column":3}"""));
        Assert.Equal(new OpenFileMessage(@"C:\p\a.cs", 1, 1), P("""{"type":"open-file","path":"C:\\p\\a.cs"}"""));
        Assert.Equal(new RevealFileMessage(@"C:\p\a.cs"), P("""{"type":"reveal-file","path":"C:\\p\\a.cs"}"""));
        Assert.Equal(new FileChangesRequest(@"C:\p\a.cs"), P("""{"type":"file-changes","path":"C:\\p\\a.cs"}"""));
        Assert.Equal(new GitDiffRequest(@"C:\p\a.cs"), P("""{"type":"git-diff","path":"C:\\p\\a.cs"}"""));
        Assert.Equal(new PreviewOpenMessage("tab-1", @"C:\p\plan.md"), P("""{"type":"preview-open","tab":"tab-1","path":"C:\\p\\plan.md"}"""));
        Assert.Equal(new PreviewCloseMessage("tab-1"), P("""{"type":"preview-close","tab":"tab-1"}"""));
        Assert.Equal(new PreviewImageRequest("tab-1", "img-3", @"C:\p\b.png"), P("""{"type":"preview-image","tab":"tab-1","id":"img-3","path":"C:\\p\\b.png"}"""));
        Assert.Equal(new SearchRequest(7, "runbook"), P("""{"type":"search","id":7,"query":"runbook"}"""));
        Assert.Equal(new SearchRequest(8, ""), P("""{"type":"search","id":8,"query":""}"""));   // "" = abbrechen
        Assert.Equal(new EditorChosenMessage(2, "vscode"), P("""{"type":"editor-chosen","request":2,"choice":"vscode"}"""));
        Assert.Equal(new EditorChosenMessage(2, ""), P("""{"type":"editor-chosen","request":2,"choice":""}"""));
        Assert.Equal(new ShowInMainMessage(@"C:\p\plan.md", 40, "Gate"), P("""{"type":"show-in-main","path":"C:\\p\\plan.md","line":40,"query":"Gate"}"""));
        Assert.Equal(new ShowInMainMessage(@"C:\p\plan.md", null, null), P("""{"type":"show-in-main","path":"C:\\p\\plan.md"}"""));

        // Der Parser prüft nur Form und Länge; ob der Pfad erlaubt ist, entscheidet der Host danach (Pfadregel, 13.6).
        Assert.Equal(new RevealFileMessage(@"\\server\x"), P("""{"type":"reveal-file","path":"\\\\server\\x"}"""));
        Assert.Equal(new RevealFileMessage("  "), P("""{"type":"reveal-file","path":"  "}"""));
    }

    public static TheoryData<string, string> InvalidPathCases()
    {
        var data = new TheoryData<string, string>();
        foreach (var type in PathMessageTypes)
        {
            foreach (var value in new[] { "fehlt", "null", "Zahl", "leer", "Ersatzzeichen", "NUL", "32768 Zeichen" })
                data.Add(type, value);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(InvalidPathCases))]
    public void Ungültiger_Pfad_verwirft_die_Nachricht(string type, string pathCase)
    {
        // NUL und einsames Ersatzzeichen als Escape im JSON-Text: Ein echtes NUL bzw. Ersatzzeichen im C#-Text ließe
        // schon JsonDocument.Parse scheitern, der Test prüfte den Leser des Pfads dann nicht.
        var json = pathCase switch
        {
            "fehlt" => null,
            "null" => "null",
            "Zahl" => "5",
            "leer" => "\"\"",
            "Ersatzzeichen" => @"""C:\\a\ud800.md""",
            "NUL" => @"""C:\\a\u0000.md""",
            "32768 Zeichen" => PathOfLength(32_768),
            _ => throw new ArgumentOutOfRangeException(nameof(pathCase)),
        };
        Assert.NotNull(P(MsgWith(type, "path", APath)));   // Gegenprobe: mit gültigem Pfad erkannt
        Assert.Null(P(MsgWith(type, "path", json)));
    }

    [Fact]
    public void Pfad_mit_32767_Zeichen_wird_erkannt()
    {
        var path = "C:/" + new string('a', 32_764);
        Assert.Equal(32_767, path.Length);
        foreach (var type in PathMessageTypes)
        {
            WebMessage expected = type switch
            {
                "open-file" => new OpenFileMessage(path, 1, 1),
                "reveal-file" => new RevealFileMessage(path),
                "file-changes" => new FileChangesRequest(path),
                "git-diff" => new GitDiffRequest(path),
                "preview-open" => new PreviewOpenMessage("t1", path),
                "preview-image" => new PreviewImageRequest("t1", "img-1", path),
                "preview-undock" => new PreviewUndockMessage("t1", path, null, PreviewViewState.Default),
                _ => new ShowInMainMessage(path, null, null),
            };
            Assert.Equal(expected, P(MsgWith(type, "path", Quoted(path))));
        }
    }

    public static TheoryData<string, string, int> Positions()
    {
        // JSON-Wert von line bzw. column und die erwartete Zahl: fehlend oder ungültig 1, höchstens 10 000 000.
        (string Json, int Expected)[] values =
        [
            ("7", 7), ("0", 1), ("-5", 1), ("-99999999999", 1), ("1.5", 1), ("\"7\"", 1), ("null", 1), ("true", 1),
            ("10000000", 10_000_000), ("10000001", 10_000_000), ("99999999999", 10_000_000),
        ];
        var data = new TheoryData<string, string, int>();
        foreach (var field in new[] { "line", "column" })
        {
            foreach (var (json, expected) in values) data.Add(field, json, expected);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Positions))]
    public void Zeile_und_Spalte_fehlend_oder_ungültig_ergeben_1(string field, string json, int expected)
    {
        var message = Assert.IsType<OpenFileMessage>(P(MsgWith("open-file", field, json)));
        Assert.Equal(expected, field == "line" ? message.Line : message.Column);
        Assert.Equal(1, field == "line" ? message.Column : message.Line);
    }

    [Fact]
    public void show_in_main_ungültige_Zeile_und_Suche_ergeben_null()
    {
        static ShowInMainMessage Show(string field, string json) =>
            Assert.IsType<ShowInMainMessage>(P(MsgWith("show-in-main", field, json)));

        Assert.Equal(40, Show("line", "40").Line);
        foreach (var bad in new[] { "0", "-1", "1.5", "\"7\"", "null", "true" })
            Assert.Null(Show("line", bad).Line);
        Assert.Equal(10_000_000, Show("line", "10000001").Line);      // geklemmt wie bei open-file
        Assert.Equal(10_000_000, Show("line", "99999999999").Line);

        // Die Nachricht bleibt, nur query wird null.
        foreach (var bad in new[] { "\"\"", "5", "null", Quoted(new string('q', 201)) })
            Assert.Equal(new ShowInMainMessage(@"C:\a.md", null, null), Show("query", bad));
        var longest = new string('q', 200);
        Assert.Equal(longest, Show("query", Quoted(longest)).Query);
        Assert.Equal("a\uFFFDb", Show("query", @"""a\ud800b""").Query);   // Freitext: ersetzend
    }

    public static TheoryData<string, string?> InvalidTabs()
    {
        // JSON-Wert von tab; null = Feld fehlt. Anders als term gilt "" nicht als „main“.
        string?[] values = [null, "null", "\"\"", "5", "\"a b\"", Quoted(new string('t', 41)), "\"t1\\n\"", @"""\ud800""", "\"ä\""];
        var data = new TheoryData<string, string?>();
        foreach (var type in new[] { "preview-open", "preview-close", "preview-image" })
        {
            foreach (var value in values) data.Add(type, value);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(InvalidTabs))]
    public void Ungültiger_Reiter_verwirft_die_Nachricht(string type, string? tabJson)
    {
        Assert.Null(P(MsgWith(type, "tab", tabJson)));
    }

    [Fact]
    public void Ungültige_Bild_Kennung_verwirft_die_Nachricht()
    {
        foreach (var bad in new[] { null, "null", "\"\"", "5", "\"a/b\"", Quoted(new string('i', 41)), "\"img\\n\"" })
            Assert.Null(P(MsgWith("preview-image", "id", bad)));

        var longest = new string('k', 40);
        Assert.Equal(new PreviewImageRequest("t1", longest, @"C:\a.md"), P(MsgWith("preview-image", "id", Quoted(longest))));
        Assert.Equal(new PreviewCloseMessage(longest), P(MsgWith("preview-close", "tab", Quoted(longest))));
    }

    [Fact]
    public void Ungültige_Suche_verwirft_die_Nachricht()
    {
        foreach (var bad in new[] { null, "null", "0", "-1", "1.5", "\"7\"", "2147483648" })
            Assert.Null(P(MsgWith("search", "id", bad)));
        foreach (var bad in new[] { null, "null", "5", Quoted(new string('q', 201)) })
            Assert.Null(P(MsgWith("search", "query", bad)));

        Assert.Equal(new SearchRequest(int.MaxValue, ""), P(MsgWith("search", "id", "2147483647")));
        var longest = new string('q', 200);
        Assert.Equal(new SearchRequest(1, longest), P(MsgWith("search", "query", Quoted(longest))));
        Assert.Equal(new SearchRequest(1, "a\uFFFD"), P(MsgWith("search", "query", @"""a\ud800""")));   // Freitext: ersetzend
    }

    [Fact]
    public void Ungültige_Editor_Wahl_verwirft_die_Nachricht()
    {
        foreach (var bad in new[] { null, "null", "0", "-2", "1.5", "\"2\"" })
            Assert.Null(P(MsgWith("editor-chosen", "request", bad)));
        foreach (var bad in new[] { null, "null", "5", "\"VSCode\"", "\"a b\"", "\"a_b\"", Quoted(new string('e', 41)), "\"vscode\\n\"", @"""\ud800""" })
            Assert.Null(P(MsgWith("editor-chosen", "choice", bad)));

        // Ob die Kennung ein Editor ist, prüft erst der Host.
        foreach (var good in new[] { "other", "vscode-insiders", "notepadpp", "x9", new string('e', 40) })
            Assert.Equal(new EditorChosenMessage(1, good), P(MsgWith("editor-chosen", "choice", Quoted(good))));
    }

    [Fact]
    public void Neue_Nachrichten_lesen_kein_term()
    {
        Assert.Equal(new OpenFileMessage(@"C:\a.md", 1, 1), P("""{"type":"open-file","term":"x y","path":"C:\\a.md"}"""));
        foreach (var type in FileMessageTypes)
        {
            var parsed = P(Msg(type, [("term", "\"x y\""), .. RequiredFields(type)]));
            Assert.NotNull(parsed);
            Assert.Equal(type, WebMessageParser.TypeName(parsed));
        }
    }

    // ---- JS → Host: Farbschema und Einstellungsdatei

    [Fact]
    public void Farbschema_und_Einstellungsdatei_werden_erkannt()
    {
        foreach (var theme in new[] { "dark", "system", "light" })
        {
            Assert.Equal(new SetThemeMessage(theme), P(Msg("set-theme", ("theme", Quoted(theme)))));
            // Ohne Terminalbezug: term wird nicht gelesen, fremde Felder stören nicht.
            Assert.Equal(new SetThemeMessage(theme), P(Msg("set-theme", ("term", "\"x y\""), ("theme", Quoted(theme)), ("extra", "[1, {}]"))));
        }
        Assert.Equal(new OpenConfigMessage(), P("""{"type":"open-config"}"""));
        Assert.Equal(new OpenConfigMessage(), P("""{"type":"open-config","term":"x y","path":"C:\\x.json"}"""));
        Assert.Equal("set-theme", WebMessageParser.TypeName(new SetThemeMessage("dark")));
        Assert.Equal("open-config", WebMessageParser.TypeName(new OpenConfigMessage()));
    }


    [Fact]
    public void Nachrichten_Anfrage_hat_keine_Felder()   // die Runden eines Agenten reisen im agent-detail
    {
        Assert.Equal(new MessagesRequest(), P("""{"type":"messages-request"}"""));
        // Weder agentId noch term wird gelesen – auch ungültig stören sie nicht.
        Assert.Equal(new MessagesRequest(), P("""{"type":"messages-request","agentId":"a1","term":"x y"}"""));
        Assert.Equal(new MessagesRequest(), P("""{"type":"messages-request","agentId":"\ud800","term":7}"""));
        Assert.Equal("messages-request", WebMessageParser.TypeName(new MessagesRequest()));
        Assert.False(WebMessageParser.IsTerminalMessage(new MessagesRequest()));
    }

    // ---- JS → Host: Verlauf

    [Fact]
    public void Agentenfenster_nimmt_history_request_an()
    {
        Assert.Equal(new HistoryRequest(), P("""{"type":"history-request"}"""));
        // Ohne Felder: weder term noch sonst etwas wird gelesen – auch ungültig stören sie nicht.
        Assert.Equal(new HistoryRequest(), P("""{"type":"history-request","term":7,"version":"x"}"""));
        Assert.Equal(new HistoryRequest(), P("""{"type":"history-request","agentId":"\ud800"}"""));
        Assert.Equal("history-request", WebMessageParser.TypeName(new HistoryRequest()));
        Assert.False(WebMessageParser.IsTerminalMessage(new HistoryRequest()));
        Assert.True(AgentWindowMessages.Accepts(new HistoryRequest(), out var reason));
        Assert.Equal("", reason);
    }

    // ---- Dialog beim Schließen mit Hintergrund-Sitzungen

    [Fact]
    public void Close_background_chosen_wird_erkannt()
    {
        Assert.Equal(new CloseBackgroundChosenMessage(1, "keep"), P("""{"type":"close-background-chosen","request":1,"choice":"keep"}"""));
        Assert.Equal(new CloseBackgroundChosenMessage(7, "stop"), P("""{"type":"close-background-chosen","request":7,"choice":"stop"}"""));
        Assert.Equal(new CloseBackgroundChosenMessage(2, "cancel"), P("""{"type":"close-background-chosen","request":2,"choice":"cancel"}"""));
        // Ohne Terminalbezug: term wird nicht gelesen, auch ungültig nicht.
        Assert.Equal(new CloseBackgroundChosenMessage(3, "keep"), P("""{"type":"close-background-chosen","request":3,"choice":"keep","term":7}"""));
        Assert.Equal("close-background-chosen", WebMessageParser.TypeName(new CloseBackgroundChosenMessage(1, "keep")));
        Assert.False(WebMessageParser.IsTerminalMessage(new CloseBackgroundChosenMessage(1, "keep")));
    }

    [Fact]
    public void Close_background_chosen_streng()
    {
        // JSON-Werte; null = Feld fehlt. choice genau keep, stop oder cancel (ordinal), request ganze Zahl ≥ 1.
        foreach (var bad in new[] { null, "null", "\"\"", "\"Keep\"", "\"keep \"", "\"abbrechen\"", "1", "true", @"""\ud800""" })
            Assert.Null(P(MsgWith("close-background-chosen", "choice", bad)));
        foreach (var bad in new[] { null, "null", "0", "-1", "1.5", "\"1\"", "2147483648" })
            Assert.Null(P(MsgWith("close-background-chosen", "request", bad)));
    }

    [Fact]
    public void Close_background_chosen_nur_im_Hauptfenster()
    {
        var message = new CloseBackgroundChosenMessage(1, "stop");
        Assert.False(AgentWindowMessages.Accepts(message, out var reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(ArchiveWindowMessages.Accepts(message, out reason));
        Assert.Equal("nur im Hauptfenster", reason);
    }

    [Fact]
    public void Host_Nachricht_close_background_in_genauer_Form()
    {
        Assert.Equal(
            """{"type":"close-background","request":3,"sessions":[{"jobId":"e111df78","state":"working"},{"jobId":null,"state":"waiting"}],"canStop":true}""",
            HostMessages.CloseBackground(3, [new CloseItem("e111df78", "working"), new CloseItem(null, "waiting")], canStop: true));
        Assert.Equal("""{"type":"close-background","request":1,"sessions":[],"canStop":false}""",
            HostMessages.CloseBackground(1, [], canStop: false));
        Assert.Throws<ArgumentNullException>(() => HostMessages.CloseBackground(1, null!, canStop: false));
    }

    [Fact]
    public void Ungültiges_Farbschema_verwirft_die_Nachricht()
    {
        // JSON-Wert von theme; null = Feld fehlt. Nur genau system, dark oder light (ordinal), nur als echter JSON-Text.
        foreach (var bad in new[] { null, "null", "1", "\"\"", "\"Dark\"", "\"auto\"", "\"dark \"", @"""\ud800""" })
            Assert.Null(P(MsgWith("set-theme", "theme", bad)));
    }

    [Fact]
    public void Hinweise_zum_Farbschema_und_zur_Einstellungsdatei()
    {
        Assert.Equal("Das Farbschema wurde nicht gespeichert (config.json: kein Zugriff).", HostTexts.ThemeNotSaved("config.json: kein Zugriff"));
        Assert.Equal("Die Einstellungsdatei wurde nicht angelegt (ein anderes Cockpit schreibt gerade).",
            HostTexts.ConfigNotCreated("ein anderes Cockpit schreibt gerade"));
    }

    // ---- JS → Host: Agentenfenster

    /// <summary>JSON-Text mit einem einsamen Ersatzzeichen als Escape (Backslash, „ud800“).</summary>
    private const string LoneSurrogate = "\"\\" + "ud800\"";

    [Fact]
    public void Agentenfenster_öffnen_ohne_Ziel_mit_Lauf_und_mit_Agent()
    {
        Assert.Equal(new AgentWindowOpenMessage(null, null), P("""{"type":"agent-window-open"}"""));
        Assert.Equal(new AgentWindowOpenMessage("w1", null), P("""{"type":"agent-window-open","runKey":"w1"}"""));
        Assert.Equal(new AgentWindowOpenMessage(null, "a1"), P("""{"type":"agent-window-open","agentId":"a1"}"""));
        // JSON null gilt wie „fehlt“; beide Ziele zusammen; ohne Terminalbezug: term wird nicht gelesen.
        Assert.Equal(new AgentWindowOpenMessage(null, null), P("""{"type":"agent-window-open","runKey":null,"agentId":null}"""));
        Assert.Equal(new AgentWindowOpenMessage("wf_1-a:b", "aalpha-5432171543994897"),
            P("""{"type":"agent-window-open","term":"x y","runKey":"wf_1-a:b","agentId":"aalpha-5432171543994897"}"""));
        // agentId: Text aus 1–200 Zeichen ohne Steuerzeichen, sonst frei (Umlaut, Leerzeichen, @).
        var longest = new string('a', 200);
        Assert.Equal(new AgentWindowOpenMessage(null, longest), P(Msg("agent-window-open", ("agentId", Quoted(longest)))));
        Assert.Equal(new AgentWindowOpenMessage(null, "alpha@s-1 ä"), P("""{"type":"agent-window-open","agentId":"alpha@s-1 ä"}"""));
        Assert.Equal(new AgentWindowOpenMessage(new string('k', 80), null), P(Msg("agent-window-open", ("runKey", Quoted(new string('k', 80))))));
        Assert.False(WebMessageParser.IsTerminalMessage(new AgentWindowOpenMessage(null, null)));
    }

    [Fact]
    public void Agentenfenster_öffnen_mit_Rahmen_Hintergrund()
    {
        Assert.Equal(new AgentWindowOpenMessage(null, null, AgentWindowFrames.Background), P("""{"type":"agent-window-open","frame":"background"}"""));
        Assert.Equal(new AgentWindowOpenMessage(null, null), P("""{"type":"agent-window-open","frame":null}"""));
        Assert.Equal(new AgentWindowOpenMessage("w1", null, "background"), P("""{"type":"agent-window-open","runKey":"w1","frame":"background"}"""));
        Assert.Null(P("""{"type":"agent-window-open","frame":"x"}"""));
        Assert.Null(P("""{"type":"agent-window-open","frame":""}"""));
        Assert.Null(P("""{"type":"agent-window-open","frame":1}"""));
    }

    [Fact]
    public void Agentenfenster_öffnen_mit_ungültigem_Ziel_ist_ungültig()   // vorhanden, aber kein gültiger Wert
    {
        string[] badRunKeys = ["\"a b\"", "\"\"", "5", "true", "{}", "\"" + new string('k', 81) + "\"", "\"wf\\n\"", LoneSurrogate];
        foreach (var bad in badRunKeys)
        {
            Assert.Null(P(Msg("agent-window-open", ("runKey", bad))));
            Assert.Null(P(Msg("agent-window-open", ("runKey", bad), ("agentId", "\"a1\""))));   // ein gültiges agentId rettet nichts
        }
        string[] badAgentIds = ["\"\"", "\"a1\\n\"", "\"a\\tb\"", "\"a\\" + "u007f\"", "5", "false", "[]",
                                "\"" + new string('a', 201) + "\"", LoneSurrogate];
        foreach (var bad in badAgentIds)
        {
            Assert.Null(P(Msg("agent-window-open", ("agentId", bad))));
            Assert.Null(P(Msg("agent-window-open", ("runKey", "\"w1\""), ("agentId", bad))));
        }

        Assert.True(WebMessageParser.IsValidAgentId("a1"));
        Assert.True(WebMessageParser.IsValidAgentId(new string('a', 200)));
        Assert.False(WebMessageParser.IsValidAgentId(null));
        Assert.False(WebMessageParser.IsValidAgentId(""));
        Assert.False(WebMessageParser.IsValidAgentId(new string('a', 201)));
        Assert.False(WebMessageParser.IsValidAgentId("a" + (char)0x7F));   // DEL
        Assert.False(WebMessageParser.IsValidAgentId("a" + (char)0x85));   // C1 (NEL)
        Assert.False(WebMessageParser.IsValidAgentId("a" + (char)0x00));
    }

    [Fact]
    public void Agentenseite_bereit_und_Typnamen()
    {
        Assert.Equal(new AgentsReadyMessage(), P("""{"type":"agents-ready"}"""));
        // Ohne Felder: weder term noch runKey wird gelesen, auch ungültig stören sie nicht.
        Assert.Equal(new AgentsReadyMessage(), P("""{"type":"agents-ready","term":"x y","runKey":5}"""));
        Assert.Equal("agents-ready", WebMessageParser.TypeName(new AgentsReadyMessage()));
        Assert.Equal("agent-window-open", WebMessageParser.TypeName(new AgentWindowOpenMessage(null, null)));
        Assert.False(WebMessageParser.IsTerminalMessage(new AgentsReadyMessage()));
    }

    // ---- Host → JS ----

    [Fact]
    public void Ausgehende_Nachrichten_sind_camelCase()
    {
        using var doc = JsonDocument.Parse(HostMessages.Paste("main", "hallo", hasImage: false));
        Assert.Equal("paste", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal("main", doc.RootElement.GetProperty("term").GetString());
        Assert.False(doc.RootElement.GetProperty("hasImage").GetBoolean());
    }

    [Fact]
    public void Ausgehende_Nachrichten_tragen_die_Terminal_Kennung()
    {
        Assert.Equal("{\"type\":\"output\",\"term\":\"main\",\"data\":\"a\"}", HostMessages.Output("main", "a"));
        Assert.Equal("{\"type\":\"exit\",\"term\":\"main\",\"code\":-1}", HostMessages.Exit("main", -1));
        Assert.Equal("{\"type\":\"exit\",\"term\":\"main\",\"code\":1,\"hint\":\"no-conversation\"}", HostMessages.Exit("main", 1, "no-conversation"));
        Assert.Equal("{\"type\":\"exit\",\"term\":\"main\",\"code\":1}", HostMessages.Exit("main", 1, null));
        Assert.Equal("{\"type\":\"paste\",\"term\":\"tm-1\",\"text\":null,\"hasImage\":true}", HostMessages.Paste("tm-1", null, hasImage: true));
    }

    [Fact]
    public void Banner_trägt_scope_nur_wenn_angegeben()
    {
        Assert.Equal("{\"type\":\"banner\",\"level\":\"info\",\"text\":\"x\"}", HostMessages.Banner("info", "x"));
        Assert.Equal("{\"type\":\"banner\",\"level\":\"info\",\"text\":\"x\"}", HostMessages.Banner("info", "x", scope: null));
        Assert.Equal("{\"type\":\"banner\",\"level\":\"info\",\"text\":\"x\",\"scope\":\"session\"}",
                     HostMessages.Banner("info", "x", HostMessages.SessionScope));
    }

    [Fact]
    public void Banner_clear_nennt_nur_den_scope()
    {
        Assert.Equal("agents-wait", HostMessages.AgentsWaitScope);
        Assert.Equal("{\"type\":\"banner-clear\",\"scope\":\"agents-wait\"}", HostMessages.BannerClear(HostMessages.AgentsWaitScope));
        Assert.Equal("done", HostMessages.DoneScope);   // „Claude ist fertig“
        Assert.Equal("{\"type\":\"banner-clear\",\"scope\":\"done\"}", HostMessages.BannerClear(HostMessages.DoneScope));
        Assert.Equal("artifact-central-wait", HostMessages.ArtifactCentralWaitScope);   // Mehrfachklick, 2026-12-01: Hinweis des Wartefalls
    }

    [Fact]
    public void Keymap_hat_keine_Terminal_Kennung_und_keine_Nullwerte()
    {
        var json = HostMessages.Keymap(
            "00000407",
            new Dictionary<int, int> { [186] = 27, [49] = 0 },
            new Dictionary<int, int> { [189] = 31 });
        Assert.Equal("{\"type\":\"keymap\",\"layout\":\"00000407\",\"ctrl\":{\"186\":27},\"ctrlShift\":{\"189\":31}}", json);

        Assert.Equal(
            "{\"type\":\"keymap\",\"layout\":\"00000409\",\"ctrl\":{},\"ctrlShift\":{}}",
            HostMessages.Keymap("00000409", new Dictionary<int, int> { [65] = 0 }, new Dictionary<int, int>()));
    }


    private static readonly DateTimeOffset At = new(2026, 10, 19, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Attention_und_Sitzungszustand_haben_die_vereinbarte_Form()
    {
        var at = new DateTimeOffset(2026, 10, 19, 10, 0, 0, TimeSpan.Zero);
        Assert.Equal(
            """{"type":"attention","waiting":1,"items":[{"agentId":null,"name":"Hauptsitzung","kind":"permission","tool":"Bash","summary":"git status","since":"2026-10-19T10:00:00+00:00"}]}""",
            HostMessages.Attention(new AttentionSnapshot(1, [new AttentionItem(null, "Hauptsitzung", "permission", "Bash", "git status", at)])));
        Assert.Equal(
            """{"type":"session-state","model":null,"modelId":null,"effort":null,"ultracode":null,"permissionMode":null,"ready":false,"notReady":"working","hooks":"pending","turns":0}""",
            HostMessages.SessionState(new SessionStateDto(null, null, null, null, false, "working", "pending", 0)));
        Assert.EndsWith(""","hooks":"ok","turns":3}""",
            HostMessages.SessionState(new SessionStateDto("Opus 5.5", "claude-opus-5-5", "high", "default", true, null, "ok", 3)));
    }

    [Fact]   // Host → JS usage für die Balken, Felder wie UsageDtos.cs
    public void usage_Nachricht_camelCase()
    {
        var at = new DateTimeOffset(2026, 11, 10, 11, 43, 0, TimeSpan.Zero);
        var bars = new UsageBarsDto([new UsageWindowDto("seven_day", 58, at.AddDays(3), at, 54, at.AddHours(-1))],
            new UsageContextDto(57_000, 1_000_000, 5.7, at), Forwarding: false, ForwardingNote: "Hinweis");
        using var doc = JsonDocument.Parse(HostMessages.Usage(bars));
        var root = doc.RootElement;
        Assert.Equal(["type", "bars"], root.EnumerateObject().Select(p => p.Name));
        Assert.Equal("usage", root.GetProperty("type").GetString());
        var b = root.GetProperty("bars");
        Assert.Equal(["windows", "context", "forwarding", "forwardingNote"], b.EnumerateObject().Select(p => p.Name));
        var w = b.GetProperty("windows")[0];
        Assert.Equal(["name", "percent", "resetsAt", "at", "firstPercent", "firstAt"], w.EnumerateObject().Select(p => p.Name));
        Assert.Equal("seven_day", w.GetProperty("name").GetString());
        Assert.Equal(58, w.GetProperty("percent").GetDouble());
        Assert.Equal("2026-11-13T11:43:00+00:00", w.GetProperty("resetsAt").GetString());   // Zeiten als Text (wie attention)
        var c = b.GetProperty("context");
        Assert.Equal(["tokens", "windowSize", "percent", "at"], c.EnumerateObject().Select(p => p.Name));
        Assert.Equal(57_000, c.GetProperty("tokens").GetInt64());
        Assert.False(b.GetProperty("forwarding").GetBoolean());
        Assert.Equal("Hinweis", b.GetProperty("forwardingNote").GetString());

        // Fehlendes steht als null da (die Seite zeigt „–“), nie als 0.
        using var empty = JsonDocument.Parse(HostMessages.Usage(new UsageBarsDto([], new UsageContextDto(null, null, null, null), true, null)));
        var e = empty.RootElement.GetProperty("bars");
        Assert.Equal(0, e.GetProperty("windows").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, e.GetProperty("context").GetProperty("tokens").ValueKind);
        Assert.Equal(JsonValueKind.Null, e.GetProperty("forwardingNote").ValueKind);
    }

    // ---- Reiter „Nutzung“ (usage-open, usage-close, usage-report)

    [Fact]
    public void usage_open_mit_Abschnitt()
    {
        Assert.Equal(new UsageOpenMessage("top"), P("""{"type":"usage-open","section":"top"}"""));
        Assert.Equal(new UsageOpenMessage("context"), P("""{"type":"usage-open","section":"context"}"""));
        // Ohne oder mit unbekanntem Abschnitt bleibt die Nachricht gültig, nur ohne Ziel (streng: genau „top“ oder „context“).
        Assert.Equal(new UsageOpenMessage(null), P("""{"type":"usage-open"}"""));
        Assert.Equal(new UsageOpenMessage(null), P("""{"type":"usage-open","section":null}"""));
        Assert.Equal(new UsageOpenMessage(null), P("""{"type":"usage-open","section":"Context"}"""));
        Assert.Equal(new UsageOpenMessage(null), P("""{"type":"usage-open","section":1}"""));
        Assert.Equal(new UsageOpenMessage(null), P("""{"type":"usage-open","section":"\ud800"}"""));
        Assert.Equal("usage-open", WebMessageParser.TypeName(new UsageOpenMessage("top")));
        Assert.False(WebMessageParser.IsTerminalMessage(new UsageOpenMessage(null)));
    }

    [Fact]
    public void usage_close()
    {
        Assert.IsType<UsageCloseMessage>(P("""{"type":"usage-close"}"""));
        Assert.IsType<UsageCloseMessage>(P("""{"type":"usage-close","term":"x y","section":"top"}"""));   // Felder werden nicht gelesen
        Assert.Equal("usage-close", WebMessageParser.TypeName(new UsageCloseMessage()));
        Assert.False(WebMessageParser.IsTerminalMessage(new UsageCloseMessage()));
    }

    [Fact]
    public void usage_report_Nachricht_camelCase()
    {
        var at = new DateTimeOffset(2026, 11, 10, 11, 43, 0, TimeSpan.Zero);
        var file = new FileRow(@"C:\p\CLAUDE.md", 2, [new CountBy("Hauptsitzung", 2, ActorKind.Main)], ["Start", "Agent Explore"], 554, false, false,
            ["Project"], [@"C:\p\unter\notiz.txt"], [new ReasonItem("Start", null, ActorKind.Subagent, "start"), new ReasonItem(null, "Explore", ActorKind.Subagent)]);
        var report = new UsageReport(
            [new TopItem("instruction", "CLAUDE.md", @"C:\p\CLAUDE.md", 1108, 554, 2, false, false)],
            [
                new AgentRow("Hauptsitzung", ActorKind.Main, 1, ["claude-opus-5-5"], 900, 50_000, 0.9),
                new AgentRow("Explore", ActorKind.Subagent, 2, [], 60, 0, 0.06),
                new AgentRow("kai", ActorKind.Teammate, 1, [], 30, 0, 0.03),
                new AgentRow("review-branch", ActorKind.WorkflowAgent, 1, [], 10, 0, 0.01),
            ],
            [file], [],
            new ContextSection(new ContextReport("m", 57_300, 1_000_000, [], [new NamedTokens(@"C:\p\CLAUDE.md", "Project", 554, false)], [], [], []),
                at, ["dataviz"], []),
            1.968, true, false);
        using var doc = JsonDocument.Parse(HostMessages.UsageReport(report, backfilling: true));
        var root = doc.RootElement;
        Assert.Equal(["type", "report", "backfilling"], root.EnumerateObject().Select(p => p.Name));
        Assert.Equal("usage-report", root.GetProperty("type").GetString());
        Assert.True(root.GetProperty("backfilling").GetBoolean());
        var r = root.GetProperty("report");
        Assert.Equal(["top", "agents", "instructions", "reads", "context", "charsPerToken", "calibrated", "hookFallback"],
            r.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["kind", "name", "path", "totalTokens", "tokensPerLoad", "count", "big", "approx"],
            r.GetProperty("top")[0].EnumerateObject().Select(p => p.Name));
        var agents = r.GetProperty("agents");
        Assert.Equal(["group", "kind", "runs", "models", "new", "cached", "share"], agents[0].EnumerateObject().Select(p => p.Name));
        // Art als Text wie AgentSummary.kind, dazu „main“ (keine Zahl des enum)
        Assert.Equal(["main", "subagent", "teammate", "workflow-agent"], agents.EnumerateArray().Select(a => a.GetProperty("kind").GetString()));
        Assert.Equal(["path", "count", "by", "reasons", "tokensPerLoad", "approx", "big", "kinds", "triggers", "reasonItems"],
            r.GetProperty("instructions")[0].EnumerateObject().Select(p => p.Name));
        // Art der Gruppe und Agent-Gründe als Bedeutung statt fertigem Text
        var by = r.GetProperty("instructions")[0].GetProperty("by")[0];
        Assert.Equal(["group", "count", "kind"], by.EnumerateObject().Select(p => p.Name));
        Assert.Equal("main", by.GetProperty("kind").GetString());
        var items = r.GetProperty("instructions")[0].GetProperty("reasonItems");
        Assert.Equal("Start", items[0].GetProperty("text").GetString());
        Assert.Equal("start", items[0].GetProperty("code").GetString());
        Assert.Equal(("Explore", "subagent"), (items[1].GetProperty("agent").GetString(), items[1].GetProperty("kind").GetString()));
        // Art roh und Auslöser
        Assert.Equal("Project", r.GetProperty("instructions")[0].GetProperty("kinds")[0].GetString());
        Assert.Equal(@"C:\p\unter\notiz.txt", r.GetProperty("instructions")[0].GetProperty("triggers")[0].GetString());
        var context = r.GetProperty("context");
        Assert.Equal(["last", "lastAt", "skillNames", "mcpServerNames"], context.EnumerateObject().Select(p => p.Name));
        Assert.Equal("2026-11-10T11:43:00+00:00", context.GetProperty("lastAt").GetString());   // Zeiten als Text
        Assert.Equal(57_300, context.GetProperty("last").GetProperty("usedTokens").GetInt64());
        Assert.Equal(554, context.GetProperty("last").GetProperty("memoryFiles")[0].GetProperty("tokens").GetInt64());
        Assert.Equal(JsonValueKind.Null, context.GetProperty("last").GetProperty("memoryFiles")[0].GetProperty("more").ValueKind); // Feld der Sammelzeile

        // Ohne /context: last und lastAt null
        var empty = new UsageReport([], [], [], [], new ContextSection(null, null, [], []), 2.0, false, true);
        using var e = JsonDocument.Parse(HostMessages.UsageReport(empty, backfilling: false));
        Assert.Equal(JsonValueKind.Null, e.RootElement.GetProperty("report").GetProperty("context").GetProperty("last").ValueKind);
        Assert.False(e.RootElement.GetProperty("backfilling").GetBoolean());
        Assert.True(e.RootElement.GetProperty("report").GetProperty("hookFallback").GetBoolean());
    }

    // ---- Reiter „Nutzung“ abdocken und andocken

    [Fact]
    public void usage_undock_und_usage_dock_mit_Abschnitt()
    {
        Assert.Equal(new UsageUndockMessage("top"), P("""{"type":"usage-undock","section":"top"}"""));
        Assert.Equal(new UsageUndockMessage("context"), P("""{"type":"usage-undock","section":"context"}"""));
        Assert.Equal(new UsageDockMessage("context"), P("""{"type":"usage-dock","section":"context"}"""));
        // Ungültiger oder fehlender Abschnitt: kein Ziel, die Nachricht bleibt gültig (wie usage-open).
        foreach (var bad in new[] { "", ",\"section\":null", ",\"section\":\"Top\"", ",\"section\":1", ",\"section\":\"\\ud800\"" })
        {
            Assert.Equal(new UsageUndockMessage(null), P("{\"type\":\"usage-undock\"" + bad + "}"));
            Assert.Equal(new UsageDockMessage(null), P("{\"type\":\"usage-dock\"" + bad + "}"));
        }
        Assert.Equal("usage-undock", WebMessageParser.TypeName(new UsageUndockMessage("top")));
        Assert.Equal("usage-dock", WebMessageParser.TypeName(new UsageDockMessage(null)));
        Assert.False(WebMessageParser.IsTerminalMessage(new UsageUndockMessage("top")));
        Assert.False(WebMessageParser.IsTerminalMessage(new UsageDockMessage("top")));
    }


    [Fact]
    public void Artifacts_Nachricht_camelCase_mit_Enums_als_Text()
    {
        var at = new DateTimeOffset(2026, 11, 11, 10, 0, 0, TimeSpan.Zero);
        var entry = new ClaudeCockpit.Core.Artifacts.ArtifactEntry(
            "k1", "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv", "Prüfung", ClaudeCockpit.Core.Artifacts.ArtifactKind.Markdown,
            null, 2, ClaudeCockpit.Core.Artifacts.ArtifactChange.Updated, at, ClaudeCockpit.Core.Artifacts.ArtifactWhoKind.Background,
            "Hintergrund", CurrentSession: true, Unseen: true, Backfilled: false, Deleted: false);
        using var doc = JsonDocument.Parse(HostMessages.Artifacts(new ClaudeCockpit.Core.Artifacts.ArtifactSnapshot([entry], 7, at)));
        var root = doc.RootElement;
        Assert.Equal("artifacts", root.GetProperty("type").GetString());
        var snapshot = root.GetProperty("snapshot");
        Assert.Equal(7, snapshot.GetProperty("version").GetInt32());
        var e = Assert.Single(snapshot.GetProperty("artifacts").EnumerateArray());
        Assert.Equal("k1", e.GetProperty("key").GetString());
        Assert.Equal("markdown", e.GetProperty("kind").GetString());
        Assert.Equal("updated", e.GetProperty("change").GetString());
        Assert.Equal("background", e.GetProperty("whoKind").GetString());
        Assert.Equal("Hintergrund", e.GetProperty("whoName").GetString());
        Assert.True(e.GetProperty("currentSession").GetBoolean());
        Assert.True(e.GetProperty("unseen").GetBoolean());
        Assert.False(e.GetProperty("backfilled").GetBoolean());
        Assert.False(e.GetProperty("deleted").GetBoolean());
        Assert.False(e.GetProperty("titleWeak").GetBoolean());
        Assert.Equal(JsonValueKind.Null, e.GetProperty("typeTitle").ValueKind);
        // titleWeak = der Titel ist nur der Linktext einer Nennung Claudes
        using var weak = JsonDocument.Parse(HostMessages.Artifacts(new ClaudeCockpit.Core.Artifacts.ArtifactSnapshot([entry with { TitleWeak = true }], 8, at)));
        Assert.True(Assert.Single(weak.RootElement.GetProperty("snapshot").GetProperty("artifacts").EnumerateArray()).GetProperty("titleWeak").GetBoolean());
    }

    [Fact]
    public void Parser_artifact_seen()
    {
        Assert.Equal(new ArtifactSeenMessage("k1"), P("""{"type":"artifact-seen","key":"k1"}"""));
        var link = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv";   // der Schlüssel kann auch ein Link sein
        Assert.Equal(new ArtifactSeenMessage(link), P($$"""{"type":"artifact-seen","key":"{{link}}"}"""));
        // Fehlt, leer, null, keine Zeichenkette, NUL, einsames Ersatzzeichen, zu lang: ungültig (verworfen).
        foreach (var bad in new[] { "", ",\"key\":null", ",\"key\":\"\"", ",\"key\":1", ",\"key\":\"a\\u0000b\"", ",\"key\":\"\\ud800\"",
                     ",\"key\":\"" + new string('a', 2049) + "\"" })
            Assert.Null(P("{\"type\":\"artifact-seen\"" + bad + "}"));
        Assert.Equal("artifact-seen", WebMessageParser.TypeName(new ArtifactSeenMessage("k1")));
        Assert.False(WebMessageParser.IsTerminalMessage(new ArtifactSeenMessage("k1")));
    }

    // ---- Nachrichten der Anzeige claude.ai

    [Fact]
    public void Parser_artifact_view_ohne_Felder()
    {
        var expected = new (string Type, Type Record)[]
        {
            ("artifact-view-close", typeof(ArtifactViewCloseMessage)), ("artifact-view-consent", typeof(ArtifactViewConsentMessage)),
            ("artifact-view-browser", typeof(ArtifactViewBrowserMessage)), ("artifact-view-reload", typeof(ArtifactViewReloadMessage)),
            ("artifact-view-undock", typeof(ArtifactViewUndockMessage)), ("artifact-view-dock", typeof(ArtifactViewDockMessage)),
            ("artifact-view-signout", typeof(ArtifactViewSignOutMessage)), ("artifact-window-ready", typeof(ArtifactWindowReadyMessage)),
        };
        foreach (var (type, record) in expected)
        {
            var message = P($$"""{"type":"{{type}}"}""");
            Assert.IsType(record, message);
            Assert.IsType(record, P($$"""{"type":"{{type}}","uri":"https://claude.ai/artifact/x","term":"x y"}"""));   // Felder werden nicht gelesen
            Assert.Equal(type, WebMessageParser.TypeName(message!));
            Assert.False(WebMessageParser.IsTerminalMessage(message!));
        }
    }


    [Fact]
    public void Parser_artifact_tab_jede_Aktion()
    {
        foreach (var action in new[] { "select", "load", "reload", "browser", "close", "close-others", "to-central" })
            Assert.Equal(new ArtifactTabMessage(action, "k1"), P($$"""{"type":"artifact-tab","action":"{{action}}","key":"k1"}"""));
        // window braucht keinen Schlüssel; ein mitgeschickter wird ignoriert.
        Assert.Equal(new ArtifactTabMessage("window", null), P("""{"type":"artifact-tab","action":"window"}"""));
        Assert.Equal(new ArtifactTabMessage("window", null), P("""{"type":"artifact-tab","action":"window","key":"k1"}"""));
        Assert.Equal(new ArtifactTabMessage("select", new string('k', 1024)),
                     P($$"""{"type":"artifact-tab","action":"select","key":"{{new string('k', 1024)}}"}"""));
        Assert.Equal(["select", "load", "reload", "browser", "close", "close-others", "window", "to-central", "menu-open", "menu-close"],
                     ArtifactTabActions.All);
        Assert.Equal("artifact-tab", WebMessageParser.TypeName(new ArtifactTabMessage("select", "k1")));
        Assert.False(WebMessageParser.IsTerminalMessage(new ArtifactTabMessage("select", "k1")));
    }

    [Fact]
    public void Parser_artifact_tab_menu_open_und_menu_close_ohne_key()
    {
        foreach (var action in new[] { "menu-open", "menu-close" })
        {
            Assert.Equal(new ArtifactTabMessage(action, null), P($$"""{"type":"artifact-tab","action":"{{action}}"}"""));
            Assert.Equal(new ArtifactTabMessage(action, null), P($$"""{"type":"artifact-tab","action":"{{action}}","key":"k1"}"""));   // key verworfen
            Assert.Equal(new ArtifactTabMessage(action, null), P($$"""{"type":"artifact-tab","action":"{{action}}","key":1}"""));
        }
    }

    [Fact]
    public void Parser_artifact_tab_verwirft_Ungueltiges()
    {
        // key fehlt (außer bei window), leer, über 1024 Zeichen, Steuerzeichen, kein Text.
        foreach (var bad in new[] { "", ",\"key\":null", ",\"key\":\"\"", ",\"key\":1", ",\"key\":\"" + new string('k', 1025) + "\"", ",\"key\":\"a\nb\"" })
            Assert.Null(P("{\"type\":\"artifact-tab\",\"action\":\"select\"" + bad + "}"));
        // Aktion fehlt, unbekannt, falsche Schreibweise, kein Text.
        foreach (var bad in new[] { "", ",\"action\":null", ",\"action\":\"\"", ",\"action\":\"open\"", ",\"action\":\"Select\"", ",\"action\":1" })
            Assert.Null(P("{\"type\":\"artifact-tab\"" + bad + ",\"key\":\"k1\"}"));
    }

    [Fact]
    public void Host_artifact_tabs_ohne_Adresse_und_mit_Kleinbuchstaben_Phasen()
    {
        var view = new ArtifactTabsView(
        [
            new ArtifactTabState("k1", "Eins", ArtifactTabPhase.NotLoaded, null),
            new ArtifactTabState("k2", "Zwei", ArtifactTabPhase.Consent, null),
            new ArtifactTabState("k3", "Drei", ArtifactTabPhase.Loading, null),
            new ArtifactTabState("k4", "Vier", ArtifactTabPhase.Shown, null),
            new ArtifactTabState("k5", "Fünf", ArtifactTabPhase.Failed, "crashed"),
            new ArtifactTabState("k6", "Sechs", ArtifactTabPhase.Blocked, "guard"),
        ], "k4");
        var json = HostMessages.ArtifactTabs(view);
        Assert.DoesNotContain("url", json, StringComparison.OrdinalIgnoreCase);   // nie die Adresse, auch nicht als null
        Assert.DoesNotContain("https", json, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("artifact-tabs", root.GetProperty("type").GetString());
        Assert.Equal("k4", root.GetProperty("front").GetString());
        var tabs = root.GetProperty("tabs").EnumerateArray().ToList();
        Assert.Equal(["not-loaded", "consent", "loading", "shown", "failed", "blocked"], tabs.Select(t => t.GetProperty("phase").GetString()));
        Assert.Equal(["key", "title", "phase", "reason"], tabs[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(JsonValueKind.Null, tabs[0].GetProperty("reason").ValueKind);
        Assert.Equal("crashed", tabs[4].GetProperty("reason").GetString());
        Assert.Equal("""{"type":"artifact-tabs","front":null,"tabs":[]}""", HostMessages.ArtifactTabs(new ArtifactTabsView([], null)));
    }

    [Fact]
    public void Host_central_artifact_tabs_zaehlt()
    {
        Assert.Equal("""{"type":"central-artifact-tabs","count":3}""", HostMessages.CentralArtifactTabs(3));
        Assert.Equal("""{"type":"central-artifact-tabs","count":0}""", HostMessages.CentralArtifactTabs(0));
    }
    [Fact]
    public void Parser_artifact_view_open()
    {
        Assert.Equal(new ArtifactViewOpenMessage("k1"), P("""{"type":"artifact-view-open","key":"k1"}"""));
        Assert.Equal(new ArtifactViewOpenMessage("link:226b164273abe775"), P("""{"type":"artifact-view-open","key":"link:226b164273abe775"}"""));
        var link = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv";   // Schlüssel eines Eintrags ohne artifact_id ist der Link
        Assert.Equal(new ArtifactViewOpenMessage(link), P($$"""{"type":"artifact-view-open","key":"{{link}}"}"""));
        var longest = new string('k', 1024);                           // Grenze 1024 (artifact_id ohne Längengrenze)
        Assert.Equal(new ArtifactViewOpenMessage(longest), P($$"""{"type":"artifact-view-open","key":"{{longest}}"}"""));
        // Fehlt, null, leer, keine Zeichenkette, über 1024 Zeichen, Steuerzeichen, einsames Ersatzzeichen: ungültig (verworfen).
        foreach (var bad in new[] { "", ",\"key\":null", ",\"key\":\"\"", ",\"key\":1", ",\"key\":[\"k1\"]", ",\"key\":\"" + new string('k', 1025) + "\"",
                     ",\"key\":\"a\\u0000b\"", ",\"key\":\"a\\nb\"", ",\"key\":\"a\\u0085b\"", ",\"key\":\"\\ud800\"" })
            Assert.Null(P("{\"type\":\"artifact-view-open\"" + bad + "}"));
        Assert.Equal("artifact-view-open", WebMessageParser.TypeName(new ArtifactViewOpenMessage("k1")));
        Assert.False(WebMessageParser.IsTerminalMessage(new ArtifactViewOpenMessage("k1")));
    }

    [Fact]
    public void Parser_artifact_open_browser()   // derselbe Schlüssel wie bei artifact-view-open
    {
        Assert.Equal(new ArtifactOpenBrowserMessage("k1"), P("""{"type":"artifact-open-browser","key":"k1"}"""));
        Assert.Equal(new ArtifactOpenBrowserMessage("link:226b164273abe775"), P("""{"type":"artifact-open-browser","key":"link:226b164273abe775"}"""));
        var longest = new string('k', 1024);
        Assert.Equal(new ArtifactOpenBrowserMessage(longest), P($$"""{"type":"artifact-open-browser","key":"{{longest}}"}"""));
        foreach (var bad in new[] { "", ",\"key\":null", ",\"key\":\"\"", ",\"key\":1", ",\"key\":[\"k1\"]", ",\"key\":\"" + new string('k', 1025) + "\"",
                     ",\"key\":\"a\\u0000b\"", ",\"key\":\"a\\nb\"", ",\"key\":\"a\\u0085b\"", ",\"key\":\"\\ud800\"", ",\"uri\":\"https://claude.ai/artifact/x\"" })
            Assert.Null(P("{\"type\":\"artifact-open-browser\"" + bad + "}"));
        // Ein Link als eigenes Feld wird nicht gelesen: nur der Schlüssel zählt.
        Assert.Equal(new ArtifactOpenBrowserMessage("k1"), P("""{"type":"artifact-open-browser","key":"k1","uri":"https://example.com"}"""));
        Assert.Equal("artifact-open-browser", WebMessageParser.TypeName(new ArtifactOpenBrowserMessage("k1")));
        Assert.False(WebMessageParser.IsTerminalMessage(new ArtifactOpenBrowserMessage("k1")));
    }

    [Fact]
    public void Parser_artifact_view_bounds()
    {
        Assert.Equal(new ArtifactViewBoundsMessage(true, 1.5, 40, 600, 700.25),
            P("""{"type":"artifact-view-bounds","visible":true,"x":1.5,"y":40,"width":600,"height":700.25}"""));
        Assert.Equal(new ArtifactViewBoundsMessage(true, 0, 0, 100_000, 100_000),
            P("""{"type":"artifact-view-bounds","visible":true,"x":0,"y":0,"width":100000,"height":1e5}"""));
        // Sichtbar: jeder Wert eine endliche JSON-Zahl von 0 bis 100 000, sonst ungültig.
        string Bounds(string x) => $$"""{"type":"artifact-view-bounds","visible":true,"x":{{x}},"y":0,"width":10,"height":10}""";
        foreach (var bad in new[] { "-1", "-0.5", "100000.5", "1e999", "-1e999", "\"NaN\"", "\"Infinity\"", "\"5\"", "null", "true", "[1]" })
            Assert.Null(P(Bounds(bad)));
        foreach (var field in new[] { "x", "y", "width", "height" })
        {
            Assert.Null(P(MsgWith("artifact-view-bounds", field, null)));         // fehlt
            Assert.Null(P(MsgWith("artifact-view-bounds", field, "100001")));     // zu groß
            Assert.Null(P(MsgWith("artifact-view-bounds", field, "-3")));         // negativ
        }
        // visible muss ein JSON-Wahrheitswert sein.
        foreach (var bad in new[] { null, "null", "\"true\"", "1" })
            Assert.Null(P(MsgWith("artifact-view-bounds", "visible", bad)));
        // „Unsichtbar“ kommt immer durch (sonst bliebe die Anzeige über einem Menü stehen); das Rechteck zählt dann nicht.
        Assert.Equal(new ArtifactViewBoundsMessage(false, 0, 0, 0, 0), P("""{"type":"artifact-view-bounds","visible":false}"""));
        Assert.Equal(new ArtifactViewBoundsMessage(false, 0, 0, 0, 0),
            P("""{"type":"artifact-view-bounds","visible":false,"x":-5,"y":null,"width":"NaN","height":1e999}"""));
        Assert.Equal(new ArtifactViewBoundsMessage(false, 0, 0, 0, 0),
            P("""{"type":"artifact-view-bounds","visible":false,"x":12,"y":40,"width":600,"height":700}"""));
        Assert.Equal("artifact-view-bounds", WebMessageParser.TypeName(new ArtifactViewBoundsMessage(true, 0, 0, 1, 1)));
        Assert.False(WebMessageParser.IsTerminalMessage(new ArtifactViewBoundsMessage(true, 0, 0, 1, 1)));
    }

    [Fact]
    public void Parser_artifacts_in_app()
    {
        Assert.Equal(new ArtifactsInAppMessage(true), P("""{"type":"artifacts-in-app","on":true}"""));
        Assert.Equal(new ArtifactsInAppMessage(false), P("""{"type":"artifacts-in-app","on":false}"""));
        foreach (var bad in new[] { "", ",\"on\":null", ",\"on\":\"true\"", ",\"on\":1", ",\"on\":0" })
            Assert.Null(P("{\"type\":\"artifacts-in-app\"" + bad + "}"));
        Assert.Equal("artifacts-in-app", WebMessageParser.TypeName(new ArtifactsInAppMessage(true)));
        Assert.False(WebMessageParser.IsTerminalMessage(new ArtifactsInAppMessage(true)));
    }

    [Fact]   // Menü ⚙ „Aufgaben für Claude freigeben (MCP)“ (tasks.mcp)
    public void Parser_tasks_mcp()
    {
        Assert.Equal(new TasksMcpMessage(true), P("""{"type":"tasks-mcp","on":true}"""));
        Assert.Equal(new TasksMcpMessage(false), P("""{"type":"tasks-mcp","on":false}"""));
        foreach (var bad in new[] { "", ",\"on\":null", ",\"on\":\"true\"", ",\"on\":1", ",\"on\":0" })
            Assert.Null(P("{\"type\":\"tasks-mcp\"" + bad + "}"));
        Assert.Equal("tasks-mcp", WebMessageParser.TypeName(new TasksMcpMessage(true)));
        Assert.False(WebMessageParser.IsTerminalMessage(new TasksMcpMessage(true)));
        // Nebenfenster nehmen sie nicht an (nur die Hauptseite hat das Menü ⚙).
        Assert.False(AgentWindowMessages.Accepts(new TasksMcpMessage(true), out var reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(TasksWindowMessages.Accepts(new TasksMcpMessage(true), out reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(ArtifactWindowMessages.Accepts(new TasksMcpMessage(true)));
        Assert.Equal("Die Einstellung „Aufgaben für Claude freigeben“ wurde nicht gespeichert (Datei gesperrt).",
            HostTexts.TasksMcpNotSaved("Datei gesperrt"));
    }

    [Fact]   // Menü ⚙ „Statistik für Claude freigeben (MCP)“ (stats.mcp)
    public void Parser_stats_mcp()
    {
        Assert.Equal(new StatsMcpMessage(true), P("""{"type":"stats-mcp","on":true}"""));
        Assert.Equal(new StatsMcpMessage(false), P("""{"type":"stats-mcp","on":false}"""));
        foreach (var bad in new[] { "", ",\"on\":null", ",\"on\":\"true\"", ",\"on\":1", ",\"on\":0" })
            Assert.Null(P("{\"type\":\"stats-mcp\"" + bad + "}"));
        Assert.Equal("stats-mcp", WebMessageParser.TypeName(new StatsMcpMessage(true)));
        Assert.False(WebMessageParser.IsTerminalMessage(new StatsMcpMessage(true)));
        // Nebenfenster nehmen sie nicht an (nur Hauptseite und Zentrale haben das Menü ⚙).
        Assert.False(AgentWindowMessages.Accepts(new StatsMcpMessage(true), out var reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(TasksWindowMessages.Accepts(new StatsMcpMessage(true), out reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(ArtifactWindowMessages.Accepts(new StatsMcpMessage(true)));
        Assert.True(CentralMessages.Accepts(new StatsMcpMessage(true), out reason));
        Assert.Equal("Die Einstellung „Statistik für Claude freigeben“ wurde nicht gespeichert (Datei gesperrt).",
            HostTexts.StatsMcpNotSaved("Datei gesperrt"));
    }

    // ---- fünf Nachrichten JS → Host, `guide-state` Host → JS

    [Fact]
    public void Parser_guide_request()
    {
        var m = Assert.IsType<GuideRequestMessage>(P("""{"type":"guide-request","known":[{"id":"central.projects","v":1},{"id":"agents.views","v":2}],"series":"agents","force":true}"""));
        Assert.Equal([new GuideItem("central.projects", 1), new GuideItem("agents.views", 2)], m.Known);
        Assert.Equal("agents", m.Series);
        Assert.True(m.Force);
        var plain = Assert.IsType<GuideRequestMessage>(P("""{"type":"guide-request","known":[{"id":"central.projects","v":1}]}"""));
        Assert.Null(plain.Series);
        Assert.False(plain.Force);
        foreach (var s in new[] { "central", "cockpit", "agents" })
            Assert.IsType<GuideRequestMessage>(P("{\"type\":\"guide-request\",\"known\":[{\"id\":\"a.b\",\"v\":1}],\"series\":\"" + s + "\"}"));
        foreach (var bad in new[]
        {
            ",\"series\":\"x\"", ",\"series\":\"Central\"", ",\"series\":1", ",\"force\":\"true\"", ",\"force\":1", ",\"force\":null",
        })
            Assert.Null(P("{\"type\":\"guide-request\",\"known\":[{\"id\":\"a.b\",\"v\":1}]" + bad + "}"));
        foreach (var bad in new[] { "", ",\"known\":[]", ",\"known\":null", ",\"known\":{}", ",\"known\":\"x\"", ",\"known\":[\"central.projects\"]" })
            Assert.Null(P("{\"type\":\"guide-request\"" + bad + "}"));
        Assert.Null(P("{\"type\":\"guide-request\",\"known\":[" + string.Join(",", Enumerable.Repeat("{\"id\":\"a.b\",\"v\":1}", 65)) + "]}"));
        Assert.IsType<GuideRequestMessage>(P("{\"type\":\"guide-request\",\"known\":[" + string.Join(",", Enumerable.Repeat("{\"id\":\"a.b\",\"v\":1}", 64)) + "]}"));
        Assert.Equal("guide-request", WebMessageParser.TypeName(m));
        Assert.False(WebMessageParser.IsTerminalMessage(m));
    }

    [Fact]   // die ganze Nachricht fällt weg, wenn auch nur ein Eintrag Unsinn ist
    public void Parser_guide_seen_verwirft_ungueltige_Kennungen()
    {
        var ok = Assert.IsType<GuideSeenMessage>(P("""{"type":"guide-seen","items":[{"id":"central.add","v":1}]}"""));
        Assert.Equal([new GuideItem("central.add", 1)], ok.Items);
        Assert.False(ok.Release);
        foreach (var item in new[]
        {
            "{\"id\":\"Hallo Welt\",\"v\":1}", "{\"id\":\"central.add\",\"v\":0}", "{\"id\":\"central.add\",\"v\":10000}",
            "{\"id\":\"central.add\",\"v\":\"1\"}", "{\"id\":\"central.add\",\"v\":1.5}", "{\"id\":\"central.add\",\"v\":-1}",
            "{\"id\":\"central\",\"v\":1}", "{\"id\":\"Central.add\",\"v\":1}", "{\"id\":\"a.b.c.d.e\",\"v\":1}", "{\"id\":7,\"v\":1}",
            "{\"id\":null,\"v\":1}", "{\"v\":1}", "{\"id\":\"central.add\"}", "\"central.add\"", "7", "null", "[]",
        })
        {
            // auch neben einem gültigen Eintrag: ganze Nachricht verworfen, nie ein Teil übernommen
            Assert.Null(P("{\"type\":\"guide-seen\",\"items\":[" + item + "]}"));
            Assert.Null(P("{\"type\":\"guide-seen\",\"items\":[{\"id\":\"central.add\",\"v\":1}," + item + "],\"release\":true}"));
        }
        Assert.Null(P("{\"type\":\"guide-seen\",\"items\":[" + string.Join(",", Enumerable.Repeat("{\"id\":\"a.b\",\"v\":1}", 65)) + "]}"));
        Assert.IsType<GuideSeenMessage>(P("{\"type\":\"guide-seen\",\"items\":[" + string.Join(",", Enumerable.Repeat("{\"id\":\"a.b\",\"v\":1}", 64)) + "]}"));
        var release = Assert.IsType<GuideSeenMessage>(P("""{"type":"guide-seen","items":[],"release":true}"""));
        Assert.Empty(release.Items);
        Assert.True(release.Release);
        foreach (var bad in new[] { "", ",\"items\":null", ",\"items\":{}", ",\"items\":\"x\"", ",\"items\":[],\"release\":\"true\"", ",\"items\":[],\"release\":1" })
            Assert.Null(P("{\"type\":\"guide-seen\"" + bad + "}"));
        Assert.Equal("guide-seen", WebMessageParser.TypeName(ok));
    }

    [Fact]
    public void Parser_guide_offer()
    {
        Assert.Equal(new GuideOfferMessage("shown", 1), P("""{"type":"guide-offer","action":"shown","v":1}"""));
        Assert.Equal(new GuideOfferMessage("accepted", 999), P("""{"type":"guide-offer","action":"accepted","v":999}"""));
        foreach (var bad in new[]
        {
            ",\"action\":\"maybe\",\"v\":1", ",\"action\":\"Shown\",\"v\":1", ",\"action\":\"shown\"", ",\"v\":1", ",\"action\":\"shown\",\"v\":0",
            ",\"action\":\"shown\",\"v\":1000", ",\"action\":\"shown\",\"v\":\"1\"", ",\"action\":null,\"v\":1", ",\"action\":1,\"v\":1",
        })
            Assert.Null(P("{\"type\":\"guide-offer\"" + bad + "}"));
        Assert.Equal("guide-offer", WebMessageParser.TypeName(new GuideOfferMessage("shown", 1)));
    }

    [Fact]
    public void Parser_guide_reset()
    {
        Assert.Empty(Assert.IsType<GuideResetMessage>(P("""{"type":"guide-reset","ids":[]}""")).Ids);
        Assert.Equal(["agents.views"], Assert.IsType<GuideResetMessage>(P("""{"type":"guide-reset","ids":["agents.views"]}""")).Ids);
        foreach (var bad in new[] { "", ",\"ids\":null", ",\"ids\":\"agents.views\"", ",\"ids\":[\"\"]", ",\"ids\":[\"Hallo Welt\"]", ",\"ids\":[\"agents.views\",\"x\"]", ",\"ids\":[1]", ",\"ids\":[null]", ",\"ids\":[{\"id\":\"a.b\"}]" })
            Assert.Null(P("{\"type\":\"guide-reset\"" + bad + "}"));
        Assert.Null(P("{\"type\":\"guide-reset\",\"ids\":[" + string.Join(",", Enumerable.Repeat("\"a.b\"", 65)) + "]}"));
        Assert.IsType<GuideResetMessage>(P("{\"type\":\"guide-reset\",\"ids\":[" + string.Join(",", Enumerable.Repeat("\"a.b\"", 64)) + "]}"));
        Assert.Equal("guide-reset", WebMessageParser.TypeName(new GuideResetMessage([])));
    }

    [Fact]
    public void Parser_guide_enabled()
    {
        Assert.Equal(new GuideEnabledMessage(true), P("""{"type":"guide-enabled","on":true}"""));
        Assert.Equal(new GuideEnabledMessage(false), P("""{"type":"guide-enabled","on":false}"""));
        foreach (var bad in new[] { "", ",\"on\":null", ",\"on\":\"true\"", ",\"on\":1", ",\"on\":0" })
            Assert.Null(P("{\"type\":\"guide-enabled\"" + bad + "}"));
        Assert.Equal("guide-enabled", WebMessageParser.TypeName(new GuideEnabledMessage(true)));
    }

    [Fact]
    public void Guide_Nachrichten_nehmen_nur_Hauptseite_Zentrale_und_Agentenfenster_an()
    {
        WebMessage[] four = [new GuideRequestMessage([new GuideItem("a.b", 1)], null, false), new GuideSeenMessage([], false), new GuideResetMessage([]), new GuideEnabledMessage(true)];
        foreach (var m in four)
        {
            Assert.True(CentralMessages.Accepts(m, out var reason), m.GetType().Name);
            Assert.Equal("", reason);
            Assert.True(AgentWindowMessages.Accepts(m, out reason), m.GetType().Name);
            Assert.False(TasksWindowMessages.Accepts(m, out reason));
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(ArtifactWindowMessages.Accepts(m));
        }
        var offer = new GuideOfferMessage("shown", 1);   // Angebot gibt es nur im Sitzungs-Cockpit
        Assert.False(CentralMessages.Accepts(offer, out var r2));
        Assert.Equal("nur im Hauptfenster", r2);
        Assert.False(AgentWindowMessages.Accepts(offer, out r2));
        Assert.Equal("nur im Hauptfenster", r2);
        Assert.False(TasksWindowMessages.Accepts(offer, out _));
        Assert.False(ArtifactWindowMessages.Accepts(offer));
    }

    [Fact]
    public void HostMessages_GuideState_Form()
    {
        var state = new GuideState(GuideInstall.Existing, true,
            new Dictionary<string, GuideSeen> { ["central.projects"] = new(1, "2026-12-04") }, 2, true);
        using var doc = System.Text.Json.JsonDocument.Parse(HostMessages.GuideState(state, true));
        var root = doc.RootElement;
        Assert.Equal("guide-state", root.GetProperty("type").GetString());
        Assert.False(root.GetProperty("error").GetBoolean());
        Assert.Equal("existing", root.GetProperty("install").GetString());
        Assert.Equal(1, root.GetProperty("seen").GetProperty("central.projects").GetProperty("v").GetInt32());
        Assert.Equal("2026-12-04", root.GetProperty("seen").GetProperty("central.projects").GetProperty("at").GetString());
        Assert.Equal(2, root.GetProperty("offer").GetProperty("starts").GetInt32());
        Assert.True(root.GetProperty("offer").GetProperty("accepted").GetBoolean());
        Assert.True(root.GetProperty("granted").GetBoolean());

        using var neu = System.Text.Json.JsonDocument.Parse(HostMessages.GuideState(state with { Install = GuideInstall.New }, false));
        Assert.Equal("new", neu.RootElement.GetProperty("install").GetString());
        Assert.False(neu.RootElement.GetProperty("granted").GetBoolean());

        using var none = System.Text.Json.JsonDocument.Parse(HostMessages.GuideState(null, true));
        Assert.True(none.RootElement.GetProperty("error").GetBoolean());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, none.RootElement.GetProperty("install").ValueKind);
        Assert.Empty(none.RootElement.GetProperty("seen").EnumerateObject());
        Assert.False(none.RootElement.GetProperty("granted").GetBoolean());   // auch bei granted = true: ohne Zustand keine Freigabe
    }

    [Fact]   // Menü ⚙ „Farben des Terminals“ und „Fokus-Ansicht“
    public void Parser_terminal_aussehen()
    {
        Assert.Equal(new SetTermSchemeMessage("werkbank"), P("""{"type":"set-term-scheme","scheme":"werkbank"}"""));
        Assert.Equal(new SetTermSchemeMessage("windows"), P("""{"type":"set-term-scheme","scheme":"windows","x":[1]}"""));
        foreach (var bad in new[] { "", ",\"scheme\":null", ",\"scheme\":\"Windows\"", ",\"scheme\":\"xyz\"", ",\"scheme\":\"windows \"", ",\"scheme\":1", ",\"scheme\":\"\"" })
            Assert.Null(P("{\"type\":\"set-term-scheme\"" + bad + "}"));

        Assert.Equal(new FocusViewMessage(true), P("""{"type":"focus-view","on":true}"""));
        Assert.Equal(new FocusViewMessage(false), P("""{"type":"focus-view","on":false}"""));
        foreach (var bad in new[] { "", ",\"on\":null", ",\"on\":\"true\"", ",\"on\":1", ",\"on\":0" })
            Assert.Null(P("{\"type\":\"focus-view\"" + bad + "}"));

        Assert.Equal(new FocusViewHintOffMessage(), P("""{"type":"focus-view-hint-off"}"""));
        Assert.Equal("Das Aussehen des Terminals ließ sich nicht speichern (Datei gesperrt).", HostTexts.TerminalLookNotSaved("Datei gesperrt"));

        Assert.Equal("set-term-scheme", WebMessageParser.TypeName(new SetTermSchemeMessage("werkbank")));
        Assert.Equal("focus-view", WebMessageParser.TypeName(new FocusViewMessage(true)));
        Assert.Equal("focus-view-hint-off", WebMessageParser.TypeName(new FocusViewHintOffMessage()));
        WebMessage[] all = [new SetTermSchemeMessage("windows"), new FocusViewMessage(true), new FocusViewHintOffMessage()];
        foreach (var message in all)
        {
            Assert.False(WebMessageParser.IsTerminalMessage(message));
            // Nur die Hauptseite hat das Menü ⚙: Nebenfenster und die Zentrale nehmen sie nicht an.
            Assert.False(AgentWindowMessages.Accepts(message, out var reason));
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(TasksWindowMessages.Accepts(message, out reason));
            Assert.False(ArtifactWindowMessages.Accepts(message));
            Assert.False(CentralMessages.Accepts(message, out _));
        }
    }

    [Fact]   // Modus des Diktat-Knopfs (voice.buttonMode)
    public void Parser_voice_button_mode()
    {
        Assert.Equal(new VoiceButtonModeMessage("hold"), P("""{"type":"voice-button-mode","mode":"hold"}"""));
        Assert.Equal(new VoiceButtonModeMessage("toggle"), P("""{"type":"voice-button-mode","mode":"toggle","x":1}"""));
        foreach (var bad in new[] { "", ",\"mode\":null", ",\"mode\":\"\"", ",\"mode\":\"x\"", ",\"mode\":\"Hold\"", ",\"mode\":\"hold \"",
                                    ",\"mode\":1", ",\"mode\":true", ",\"mode\":[\"hold\"]" })
            Assert.Null(P("{\"type\":\"voice-button-mode\"" + bad + "}"));
        Assert.Equal("voice-button-mode", WebMessageParser.TypeName(new VoiceButtonModeMessage("hold")));
        Assert.False(WebMessageParser.IsTerminalMessage(new VoiceButtonModeMessage("hold")));
        // Nebenfenster nehmen sie nicht an (nur die Hauptseite hat den Knopf).
        var message = new VoiceButtonModeMessage("toggle");
        Assert.False(AgentWindowMessages.Accepts(message, out var reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(TasksWindowMessages.Accepts(message, out reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(ArtifactWindowMessages.Accepts(message));
        Assert.Equal("Der Modus des Diktat-Knopfs ließ sich nicht speichern (Datei gesperrt).",
            HostTexts.VoiceButtonModeNotSaved("Datei gesperrt"));
    }

    [Fact]
    public void Banner_mit_showArtifact()
    {
        Assert.Equal("""{"type":"banner","level":"info","text":"x","scope":"session","showArtifact":"k1"}""",
            HostMessages.Banner("info", "x", HostMessages.SessionScope, showArtifact: "k1"));
        Assert.Equal("""{"type":"banner","level":"info","text":"x","showArtifact":"k1"}""",
            HostMessages.Banner("info", "x", showArtifact: "k1"));
        // Ohne showArtifact fehlt das Feld (die bisherigen Aufrufe bleiben gleich).
        Assert.Equal("""{"type":"banner","level":"info","text":"x","scope":"session"}""",
            HostMessages.Banner("info", "x", HostMessages.SessionScope, showArtifact: null));
        Assert.Equal("""{"type":"banner","level":"info","text":"x"}""", HostMessages.Banner("info", "x", null, null));
        Assert.DoesNotContain("showArtifact", HostMessages.Banner("info", "x", HostMessages.SessionScope));
    }

    // ---- Aktionsknöpfe der Hinweisleiste, banner-action, task-prefill mit note

    [Fact]
    public void Banner_mit_actions()
    {
        BannerAction keep = new(BannerActions.KeepCron, "Als Aufgabe behalten", "cron-1");
        Assert.Equal("""{"type":"banner","level":"info","text":"x","scope":"session","actions":[{"id":"keep-cron","label":"Als Aufgabe behalten","data":"cron-1"}]}""",
            HostMessages.Banner("info", "x", HostMessages.SessionScope, actions: [keep]));
        Assert.Equal("""{"type":"banner","level":"warn","text":"x","actions":[{"id":"keep-cron","label":"Als Aufgabe behalten","data":"cron-1"},{"id":"keep-cron","label":"Zwei","data":"cron-2"}]}""",
            HostMessages.Banner("warn", "x", actions: [keep, keep with { Label = "Zwei", Data = "cron-2" }]));
        Assert.Equal("""{"type":"banner","level":"info","text":"x","scope":"session","showArtifact":"k1","actions":[{"id":"keep-cron","label":"Als Aufgabe behalten","data":"cron-1"}]}""",
            HostMessages.Banner("info", "x", HostMessages.SessionScope, "k1", [keep]));
        // Ohne Aktionen (null oder leer) fehlt das Feld; die bisherigen Nachrichten bleiben gleich.
        Assert.Equal("""{"type":"banner","level":"info","text":"x","scope":"session"}""",
            HostMessages.Banner("info", "x", HostMessages.SessionScope, actions: []));
        Assert.Equal("""{"type":"banner","level":"info","text":"x"}""", HostMessages.Banner("info", "x", actions: null));
        // Texte aus Claudes Daten wie jedes Feld kodiert (Standard-Encoder: Nicht-ASCII als \uXXXX).
        using var doc = JsonDocument.Parse(HostMessages.Banner("info", "Hinweis „a“", actions: [keep with { Label = "Behalten „ä“" }]));
        Assert.Equal("Hinweis „a“", doc.RootElement.GetProperty("text").GetString());
        Assert.Equal("Behalten „ä“", doc.RootElement.GetProperty("actions")[0].GetProperty("label").GetString());
    }

    [Fact]
    public void Parser_banner_action()
    {
        Assert.Equal(new BannerActionMessage("keep-cron", "cron-1"), P("""{"type":"banner-action","id":"keep-cron","data":"cron-1"}"""));
        Assert.Equal(new BannerActionMessage("keep-cron", "A_b-9"), P("""{"type":"banner-action","id":"keep-cron","data":"A_b-9","x":1}"""));
        Assert.Equal(new BannerActionMessage("keep-cron", new string('k', 40)), P(Msg("banner-action", ("id", "\"keep-cron\""), ("data", Quoted(new string('k', 40))))));
        // Nur bekannte Aktionen; data nur in der Form einer Kennung des Hosts (nie ein Text aus der Seite).
        foreach (var id in new[] { null, "\"\"", "\"Keep-Cron\"", "\"delete\"", "\"keep-cron \"", "5", "null", "true" })
            Assert.Null(P(Msg("banner-action", ("id", id), ("data", "\"cron-1\""))));
        foreach (var data in new[] { null, "\"\"", "\"cron 1\"", "\"cron/1\"", "\"cron-1\\n\"", Quoted(new string('k', 41)), "1", "null", "[\"cron-1\"]", "\"Prüfe\"" })
            Assert.Null(P(Msg("banner-action", ("id", "\"keep-cron\""), ("data", data))));
        Assert.Equal("banner-action", WebMessageParser.TypeName(new BannerActionMessage("keep-cron", "cron-1")));
        Assert.False(WebMessageParser.IsTerminalMessage(new BannerActionMessage("keep-cron", "cron-1")));
        // Nebenfenster nehmen sie nicht an (nur die Hauptseite hat Aktionsknöpfe).
        Assert.False(AgentWindowMessages.Accepts(new BannerActionMessage("keep-cron", "cron-1"), out var reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(TasksWindowMessages.Accepts(new BannerActionMessage("keep-cron", "cron-1"), out reason));
        Assert.Equal("nur im Hauptfenster", reason);
    }

    [Fact]   // Knopf „Ordner wählen …“ der Hinweisleiste „zu wenig Platz“
    public void BannerAction_archive_folder_nur_default()
    {
        Assert.Equal("archive-folder", BannerActions.ArchiveFolder);
        Assert.Equal(new BannerActionMessage(BannerActions.ArchiveFolder, "default"), P("""{"type":"banner-action","id":"archive-folder","data":"default"}"""));
        // Nur genau „default“ (der Standardort) – keine andere Kennung, auch keine in der Form einer Kennung des Hosts.
        foreach (var data in new[] { "\"x\"", "\"Default\"", "\"default \"", "\"project\"", "\"cron-1\"", "\"\"", "null", "1" })
            Assert.Null(P(Msg("banner-action", ("id", "\"archive-folder\""), ("data", data))));
        Assert.Null(P("""{"type":"banner-action","id":"archive-folder"}"""));
        Assert.Null(P("""{"type":"banner-action","id":"Archive-Folder","data":"default"}"""));
        // keep-cron unverändert: jede Kennung des Hosts in der Form von term, auch „default“.
        Assert.Equal(new BannerActionMessage("keep-cron", "cron-1"), P("""{"type":"banner-action","id":"keep-cron","data":"cron-1"}"""));
        Assert.Equal(new BannerActionMessage("keep-cron", "default"), P("""{"type":"banner-action","id":"keep-cron","data":"default"}"""));
        Assert.Null(P("""{"type":"banner-action","id":"keep-cron","data":"cron 1"}"""));
    }

    [Fact]
    public void Task_prefill_mit_note()
    {
        var task = ClaudeCockpit.Core.AutoTasks.AutoTaskDrafts.FromCron(new ClaudeCockpit.Core.Hooks.SessionCron("c1", "*/5 * * * *", true, "Zähle bis drei bitte."),
                                                                         @"C:\p", null, new DateTimeOffset(2026, 11, 17, 10, 0, 0, TimeSpan.FromHours(1)), out var warning);
        using (var doc = JsonDocument.Parse(HostMessages.TaskPrefill(task, warning)))
        {
            var root = doc.RootElement;
            Assert.Equal("task-prefill", root.GetProperty("type").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("task").GetProperty("id").ValueKind);
            Assert.Equal("Zähle bis drei bitte.", root.GetProperty("task").GetProperty("prompt").GetString());
            Assert.Equal("everyHours", root.GetProperty("task").GetProperty("schedule").GetProperty("kind").GetString());
            Assert.Equal(ClaudeCockpit.Core.AutoTasks.AutoTaskDrafts.TooFrequent, root.GetProperty("note").GetString());
        }
        // Ohne Hinweis fehlt note.
        using (var doc = JsonDocument.Parse(HostMessages.TaskPrefill(task)))
            Assert.False(doc.RootElement.TryGetProperty("note", out _));
        using (var doc = JsonDocument.Parse(HostMessages.TaskPrefill(task, null)))
            Assert.False(doc.RootElement.TryGetProperty("note", out _));
    }

    [Fact]
    public void ArtifactView_traegt_nie_den_Link()
    {
        const string link = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv";
        var session = new ArtifactViewSession();
        Assert.Equal("""{"type":"artifact-view","phase":"closed","key":null,"title":null,"detached":false,"reason":null}""",
            HostMessages.ArtifactView(session.Status));
        Assert.False(session.Request("k1", link, "Seite", dataFolderExists: false));
        Assert.Equal("""{"type":"artifact-view","phase":"consent","key":"k1","title":"Seite","detached":false,"reason":null}""",
            HostMessages.ArtifactView(session.Status));
        Assert.True(session.Consent());
        Assert.Equal("""{"type":"artifact-view","phase":"loading","key":"k1","title":"Seite","detached":false,"reason":null}""",
            HostMessages.ArtifactView(session.Status));
        session.Loaded();
        Assert.True(session.Undock());                                // lädt im Fenster neu
        Assert.Equal("""{"type":"artifact-view","phase":"loading","key":"k1","title":"Seite","detached":true,"reason":null}""",
            HostMessages.ArtifactView(session.Status));
        session.Loaded();
        var shown = HostMessages.ArtifactView(session.Status);
        Assert.Equal("""{"type":"artifact-view","phase":"shown","key":"k1","title":"Seite","detached":true,"reason":null}""", shown);
        Assert.DoesNotContain("claude.ai", shown);                    // Schlüssel ohne Linkform: keine Adresse im JSON
        Assert.DoesNotContain("https:", shown);
        session.Failed(ArtifactViewReasons.Crashed);
        Assert.Equal("""{"type":"artifact-view","phase":"failed","key":"k1","title":"Seite","detached":true,"reason":"crashed"}""",
            HostMessages.ArtifactView(session.Status));
        Assert.True(session.Request("k1", link, "Seite", dataFolderExists: true));
        session.Blocked(ArtifactViewReasons.Folder);
        Assert.Equal("""{"type":"artifact-view","phase":"blocked","key":"k1","title":"Seite","detached":true,"reason":"folder"}""",
            HostMessages.ArtifactView(session.Status));
        // Kein eigenes Feld für die Adresse der Anzeige: Der Record hat keins, das JSON genau diese Felder.
        Assert.DoesNotContain(typeof(ArtifactViewStatus).GetProperties(), p => p.Name.Contains("Url", StringComparison.OrdinalIgnoreCase)
                                                                                || p.Name.Contains("Link", StringComparison.OrdinalIgnoreCase));
        using (var doc = JsonDocument.Parse(HostMessages.ArtifactView(session.Status)))
            Assert.Equal(["type", "phase", "key", "title", "detached", "reason"], doc.RootElement.EnumerateObject().Select(p => p.Name));
        // Ein Tracker-Schlüssel in Linkform (Eintrag ohne artifact_id) steht nur in key: Die Seite kennt
        // ihn aus artifacts, artifact-view-open schlägt nur im Tracker nach.
        var linkKeyed = new ArtifactViewSession();
        Assert.True(linkKeyed.Request(link, link, null, dataFolderExists: true));
        using (var doc = JsonDocument.Parse(HostMessages.ArtifactView(linkKeyed.Status)))
        {
            Assert.Equal(link, doc.RootElement.GetProperty("key").GetString());
            Assert.Single(doc.RootElement.EnumerateObject(), p => p.Value.ValueKind == JsonValueKind.String && p.Value.GetString()!.Contains("claude.ai", StringComparison.Ordinal));
        }
        Assert.Throws<ArgumentNullException>(() => HostMessages.ArtifactView(null!));
    }

    [Fact]
    public void ArtifactViewFocus_nur_head_back_oder_reveal()
    {
        Assert.Equal("""{"type":"artifact-view-focus","target":"head"}""", HostMessages.ArtifactViewFocus(ArtifactViewFocusTargets.Head));
        Assert.Equal("""{"type":"artifact-view-focus","target":"back"}""", HostMessages.ArtifactViewFocus(ArtifactViewFocusTargets.Back));
        // Mehrfachklick, 2026-12-01: Schublade auf, Reiter „Artefakte“ vorn, Kopf leuchtet kurz auf, der Fokus bleibt.
        Assert.Equal("reveal", ArtifactViewFocusTargets.Reveal);
        Assert.Equal("""{"type":"artifact-view-focus","target":"reveal"}""", HostMessages.ArtifactViewFocus(ArtifactViewFocusTargets.Reveal));
        foreach (var bad in new[] { "", "Head", "Reveal", "list", "terminal", null })
            Assert.Throws<ArgumentOutOfRangeException>(() => HostMessages.ArtifactViewFocus(bad!));
    }

    [Fact]
    public void usage_ready()
    {
        Assert.IsType<UsageReadyMessage>(P("""{"type":"usage-ready"}"""));
        Assert.IsType<UsageReadyMessage>(P("""{"type":"usage-ready","term":"x y"}"""));   // Felder werden nicht gelesen
        Assert.Equal("usage-ready", WebMessageParser.TypeName(new UsageReadyMessage()));
        Assert.False(WebMessageParser.IsTerminalMessage(new UsageReadyMessage()));
    }

    [Fact]
    public void Nutzungsfenster_Nachrichten_vom_Host()
    {
        Assert.Equal("""{"type":"usage-docked-out"}""", HostMessages.UsageDockedOut());
        Assert.Equal("""{"type":"usage-window-closed"}""", HostMessages.UsageWindowClosed());
        Assert.Equal("""{"type":"usage-docked-in","section":"context"}""", HostMessages.UsageDockedIn("context"));
        Assert.Equal("""{"type":"usage-docked-in","section":"top"}""", HostMessages.UsageDockedIn("top"));
        Assert.Equal("""{"type":"usage-init","section":"context"}""", HostMessages.UsageInit("context"));
        // Ohne gültigen Abschnitt „top“: Die Seite bekommt nie etwas anderes als top oder context.
        foreach (var bad in new[] { null, "", "Context", "x" })
        {
            Assert.Equal("""{"type":"usage-docked-in","section":"top"}""", HostMessages.UsageDockedIn(bad));
            Assert.Equal("""{"type":"usage-init","section":"top"}""", HostMessages.UsageInit(bad));
        }
        Assert.Equal("https://cockpit.example/usage.html", CockpitOrigin.UsagePage);
        Assert.True(CockpitOrigin.IsInternal(CockpitOrigin.UsagePage));
        Assert.Equal("Nutzung – Claude Cockpit", HostTexts.UsageWindowTitle(null));
    }

    private static readonly string[] AgentSummaryNames =
    [
        "id", "kind", "name", "agentType", "description", "task", "model", "state", "attention", "background",
        "contextTokens", "outputTokens", "tools", "pendingTools", "started", "finished", "lastTool", "lastText", "recent",
        "workflowKey", "phase", "teamName", "color", "worktreeBranch", "cwd", "sessionId", "currentSession", "hasTranscript",
        "changedFiles", "readFiles", "round", "teamKey", "callerId", "messageCount", "version",
    ];

    private static readonly string[] WorkflowSummaryNames =
    [
        "key", "name", "runId", "taskId", "state", "agentCount", "doneCount", "started", "finished", "doneReason", "gates",
        "totalTokens", "totalToolCalls", "durationMs", "sessionId", "currentSession", "version",
    ];

    private static readonly string[] GateSummaryNames = ["index", "title", "detail", "state", "total", "done", "agentIds"];

    private static AgentSummary FullAgent(string id, AttentionInfo? attention, IReadOnlyList<string> recent) => new(
        Id: id, Kind: "subagent", Name: "reviewer", AgentType: "general-purpose", Description: "Code pruefen",
        Task: "Pruefe den Branch", Model: "Opus 5.5", State: attention is null ? "running" : "waiting", Attention: attention,
        Background: true, ContextTokens: 1200, OutputTokens: 30, Tools: 3, PendingTools: 1, Started: At,
        Finished: At.AddMinutes(2), LastTool: "Bash ls", LastText: "fertig", Recent: recent, WorkflowKey: "wf_1",
        Phase: "Pruefen", TeamName: "team", Color: "blue", WorktreeBranch: "feat/x", Cwd: @"C:\x", SessionId: "sess-1",
        CurrentSession: true, HasTranscript: true, ChangedFiles: 2, ReadFiles: 1, Round: 2, TeamKey: "session-2ccd1790#1",
        CallerId: "a0", MessageCount: 5, Version: 4);

    private static void AssertNames(JsonElement e, params string[] expected) =>
        Assert.Equal(expected, e.EnumerateObject().Select(p => p.Name).ToArray());

    [Fact]
    public void Agents_traegt_background()
    {
        var ready = new BackgroundSessionDto("e111df78", "e111df78", "ready", 0, At, At.AddMinutes(1), null);
        var waiting = new BackgroundSessionDto("s:bg-2", null, "waiting", 2, At, At, new AttentionInfo("permission", "Bash", "ls", At));
        var snapshot = new TrackerSnapshot("sess-1", null, [], [], 0, 1, 3, At, new BackgroundSnapshotDto([ready, waiting], "e111df78"));

        var json = HostMessages.Agents(snapshot);

        Assert.EndsWith(
            """
            "at":"2026-10-19T10:00:00+00:00","background":{"sessions":[{"key":"e111df78","jobId":"e111df78","state":"ready","agents":0,"since":"2026-10-19T10:00:00+00:00","lastActivity":"2026-10-19T10:01:00+00:00","attention":null},{"key":"s:bg-2","jobId":null,"state":"waiting","agents":2,"since":"2026-10-19T10:00:00+00:00","lastActivity":"2026-10-19T10:00:00+00:00","attention":{"kind":"permission","tool":"Bash","summary":"ls","since":"2026-10-19T10:00:00+00:00"}}],"movedTo":"e111df78"}}}
            """, json);
        Assert.Equal("""{"sessions":[],"movedTo":null}""",
                     JsonDocument.Parse(HostMessages.Agents(snapshot with { Background = BackgroundSnapshotDto.Empty }))
                                 .RootElement.GetProperty("snapshot").GetProperty("background").GetRawText());
        Assert.Equal("bg:", BackgroundSessionDto.AttentionPrefix);
    }

    [Fact]
    public void Feldnamen_der_Agenten_Typen()
    {
        var waiting = FullAgent("a1", new AttentionInfo("permission", "Bash", "git status", At), ["Bash ls", "Read a.txt"]);
        var plain = FullAgent("a2", null, []);
        var gate = new GateSummary(0, "Pruefen", "Alle Dateien", "running", 2, 1, ["a1", "a2"]);
        var run = new WorkflowSummary("wf_1", "review-branch", "run1", "task1", "running", 2, 1, At, At.AddMinutes(1), "fertig",
            [gate], 1234, 5, 60000, "sess-1", true, 3);
        var snapshot = new TrackerSnapshot("sess-1", @"C:\x", [waiting, plain], [run], 2, 1, 7, At);
        var entry = new AgentEntryDto(1, "tool", "Edit", "a.txt", "alt -> neu", "content", "ok", "ok", "Edit", @"C:\a.txt", 12,
            [new DiffLine("@", "@@ -1 +1 @@"), new DiffLine("-", "alt"), new DiffLine("+", "neu")], null);
        var detail = new AgentDetail(waiting, "Auftrag", "Ergebnis", [entry], [FullFile()],
            [new RoundDto(1, "2026-10-19T10:00:00.000Z", null, [FullItem()])]);

        // agents
        using var agents = JsonDocument.Parse(HostMessages.Agents(snapshot));
        AssertNames(agents.RootElement, "type", "snapshot");
        var snap = agents.RootElement.GetProperty("snapshot");
        AssertNames(snap, "sessionId", "cwd", "agents", "workflows", "activeCount", "waitingCount", "version", "at", "background");
        Assert.Equal("null", snap.GetProperty("background").GetRawText());
        AssertNames(snap.GetProperty("agents")[0], AgentSummaryNames);
        AssertNames(snap.GetProperty("agents")[0].GetProperty("attention"), "kind", "tool", "summary", "since");
        AssertNames(snap.GetProperty("workflows")[0], WorkflowSummaryNames);
        AssertNames(snap.GetProperty("workflows")[0].GetProperty("gates")[0], GateSummaryNames);
        var second = snap.GetProperty("agents")[1];
        AssertNames(second, AgentSummaryNames);
        Assert.Equal("null", second.GetProperty("attention").GetRawText());
        Assert.Equal("[]", second.GetProperty("recent").GetRawText());
        // Runde und Team-Rahmen je Agent.
        Assert.Equal(2, second.GetProperty("round").GetInt32());
        Assert.Equal("session-2ccd1790#1", second.GetProperty("teamKey").GetString());
        // Aufrufer und Zahl der Nachrichten je Agent.
        Assert.Equal(("a0", 5), (second.GetProperty("callerId").GetString(), second.GetProperty("messageCount").GetInt32()));
        // Zeiten wie bisher (Json.Web): ISO 8601 mit Versatz, „+“ ohne Escape.
        Assert.Equal("\"2026-10-19T10:00:00+00:00\"", snap.GetProperty("at").GetRawText());
        Assert.Equal("\"2026-10-19T10:00:00+00:00\"", snap.GetProperty("agents")[0].GetProperty("attention").GetProperty("since").GetRawText());

        // agent-detail
        using var det = JsonDocument.Parse(HostMessages.Detail(detail, "a1"));
        AssertNames(det.RootElement, "type", "id", "detail");
        AssertNames(det.RootElement.GetProperty("detail"), "summary", "briefing", "result", "entries", "files", "rounds");
        // Runden des Agenten für den Reiter „Nachrichten“.
        var rounds = det.RootElement.GetProperty("detail").GetProperty("rounds");
        AssertNames(rounds[0], "number", "started", "ended", "items");
        AssertNames(rounds[0].GetProperty("items")[0], MessageItemNames);
        AssertNames(rounds[0].GetProperty("items")[0].GetProperty("from"), "key", "name", "color");
        AssertNames(rounds[0].GetProperty("items")[0].GetProperty("to"), "key", "name", "color");
        AssertNames(det.RootElement.GetProperty("detail").GetProperty("summary"), AgentSummaryNames);
        AssertNames(det.RootElement.GetProperty("detail").GetProperty("files")[0], WorkFileEntryNames);
        AssertNames(det.RootElement.GetProperty("detail").GetProperty("files")[0].GetProperty("touches")[0], WorkFileTouchNames);
        var e = det.RootElement.GetProperty("detail").GetProperty("entries")[0];
        AssertNames(e, "seq", "kind", "title", "text", "detail", "detailStyle", "output", "status", "tool", "path", "line", "diff",
            "spawnedId");
        Assert.Equal("null", e.GetProperty("spawnedId").GetRawText());
        Assert.Equal(12, e.GetProperty("line").GetInt32());
        AssertNames(e.GetProperty("diff")[0], "op", "text");
        // Werte über JsonElement.DeepEquals: Der Standard-Encoder schreibt „+“ als \u002B.
        using var diff = JsonDocument.Parse("""[{"op":"@","text":"@@ -1 +1 @@"},{"op":"-","text":"alt"},{"op":"+","text":"neu"}]""");
        Assert.True(JsonElement.DeepEquals(diff.RootElement, e.GetProperty("diff")), e.GetProperty("diff").GetRawText());
        Assert.Equal("\"C:\\\\a.txt\"", e.GetProperty("path").GetRawText());

        // messages und team
        using var msgs = JsonDocument.Parse(HostMessages.Messages(new MessageTimelineDto([FullItem()], 0, 1)));
        AssertNames(msgs.RootElement, "type", "items", "dropped", "version");
        AssertNames(msgs.RootElement.GetProperty("items")[0], MessageItemNames);
        var task = new TaskItemDto("2", "Pruefen", "in_progress", "alpha", "blue", ["1"]);
        var member = new TeamMemberDto("aalpha-1", "alpha", "blue", "2026-10-19T10:00:00.000Z");
        var team = new TeamDto("session-2ccd1790#1", "session-2ccd1790", [member], new TaskListDto([task], false, 1), false, true);
        using var teams = JsonDocument.Parse(HostMessages.Team(new TeamSnapshotDto([team], new TaskListDto([task], false, 1), 2)));
        AssertNames(teams.RootElement, "type", "teams", "sessionTasks", "version");
        var t = teams.RootElement.GetProperty("teams")[0];
        AssertNames(t, "key", "name", "members", "tasks", "ended", "currentSession");
        AssertNames(t.GetProperty("members")[0], "agentId", "name", "color", "joined");
        AssertNames(t.GetProperty("tasks"), "items", "allDone", "total");
        AssertNames(t.GetProperty("tasks").GetProperty("items")[0], "id", "subject", "status", "owner", "ownerColor", "blockedBy");
        AssertNames(teams.RootElement.GetProperty("sessionTasks"), "items", "allDone", "total");
    }


    private static readonly string[] WorkFileEntryNames =
    [
        "path", "relPath", "kind", "first", "last", "lastChanged", "count", "added", "removed", "line", "hasChanges",
        "currentSession", "touches",
    ];

    private static readonly string[] WorkFileTouchNames =
    [
        "agentId", "name", "kind", "first", "last", "count", "added", "removed", "line", "sessionId", "currentSession",
    ];

    private static WorkFileEntry FullFile() => new(
        Path: @"C:\p\a.cs", RelPath: "a.cs", Kind: "modified", First: At, Last: At.AddMinutes(2), LastChanged: At.AddMinutes(1),
        Count: 3, Added: 5, Removed: 1, Line: 12, HasChanges: true, CurrentSession: true,
        Touches: [new WorkFileTouch("a1", "reviewer", "modified", At, At.AddMinutes(1), 2, 5, 1, 12, "sess-1", true)]);

    [Fact]
    public void Datei_Nachrichten_Host_haben_die_vereinbarte_Form()
    {
        // Genaue Texte nur mit ASCII: Der Standard-Encoder von Json.Web schreibt „+“ und Umlaute als \uXXXX.
        Assert.Equal("""{"type":"git-diff","path":"C:\\a.cs","lines":[],"added":0,"removed":0,"error":"git fehlt"}""",
            HostMessages.GitDiff(@"C:\a.cs", null, "git fehlt"));
        Assert.Equal("""{"type":"git-diff","path":"C:\\a.cs","lines":[{"op":" ","text":"x"}],"added":0,"removed":0,"error":null}""",
            HostMessages.GitDiff(@"C:\a.cs", new GitDiffResult([new DiffLine(" ", "x")], 0, 0), null));
        Assert.Equal("""{"type":"git-diff","path":"C:\\a.cs","lines":[],"added":400,"removed":7,"error":null}""",
            HostMessages.GitDiff(@"C:\a.cs", new GitDiffResult([], 400, 7), null));

        // file-changes: immer der angefragte Pfad; ohne Änderungen leere Liste.
        Assert.Equal("""{"type":"file-changes","path":"C:\\a.cs","changes":[],"truncated":false}""",
            HostMessages.FileChanges(@"C:\a.cs", null));
        Assert.Equal("""{"type":"file-changes","path":"C:\\a.cs","changes":[],"truncated":true}""",
            HostMessages.FileChanges(@"C:\a.cs", new FileChanges(@"c:\A.cs", [], true)));

        // preview: alle Felder, ohne Inhalt die Ausgangswerte.
        Assert.Equal(
            """{"type":"preview","tab":"t1","path":"C:\\a.md","relPath":null,"state":"missing","text":null,"binary":false,"truncated":false,"totalBytes":0,"firstLine":1,"encoding":null,"reason":null}""",
            HostMessages.Preview("t1", @"C:\a.md", null, "missing", null, null));
        Assert.Equal(
            """{"type":"preview","tab":"t1","path":"C:\\p\\a.md","relPath":"a.md","state":"ok","text":"x","binary":false,"truncated":true,"totalBytes":3000000,"firstLine":19516,"encoding":"utf-8","reason":null}""",
            HostMessages.Preview("t1", @"C:\p\a.md", "a.md", "ok", new PreviewText("x", false, true, 3_000_000, 19516, "utf-8"), null));
        Assert.Equal(
            """{"type":"preview","tab":"t1","path":"C:\\x\\a.md","relPath":null,"state":"denied","text":null,"binary":false,"truncated":false,"totalBytes":0,"firstLine":1,"encoding":null,"reason":"Pfad gesperrt"}""",
            HostMessages.Preview("t1", @"C:\x\a.md", null, "denied", null, "Pfad gesperrt"));

        // search-results: flach aus SearchBatch.
        var name = new SearchFileHit(@"C:\p\docs\runbooks\release.md", @"docs\runbooks\release.md", true, 1, 0, []);
        var content = new SearchFileHit(@"C:\p\a.md", "a.md", false, 0, 1, [new LineHit(3, "runbook lesen", 0, 7)]);
        Assert.Equal(
            """{"type":"search-results","id":7,"names":[{"path":"C:\\p\\docs\\runbooks\\release.md","relPath":"docs\\runbooks\\release.md","inSession":true,"nameRank":1,"hitCount":0,"hits":[]}],"content":[{"path":"C:\\p\\a.md","relPath":"a.md","inSession":false,"nameRank":0,"hitCount":1,"hits":[{"line":3,"snippet":"runbook lesen","matchStart":0,"matchLength":7}]}],"done":false,"truncated":false,"scanned":120,"error":null}""",
            HostMessages.SearchResults(new SearchBatch(7, [name], [content], false, false, 120, null)));
        Assert.Equal("""{"type":"search-results","id":8,"names":[],"content":[],"done":true,"truncated":true,"scanned":0,"error":"nicht lesbar"}""",
            HostMessages.SearchResults(new SearchBatch(8, [], [], true, true, 0, "nicht lesbar")));

        // editor-choice: nur Kennung und Name, nie Pfade.
        Assert.Equal("""{"type":"editor-choice","request":2,"editors":[{"id":"vscode","name":"Visual Studio Code"}]}""",
            HostMessages.EditorChoice(2, [new EditorOption("vscode", "Visual Studio Code")]));
        Assert.Equal("""{"type":"editor-choice","request":3,"editors":[]}""", HostMessages.EditorChoice(3, []));

        Assert.Equal("""{"type":"preview-show","path":"C:\\p\\plan.md","line":40,"query":null,"anchor":null}""",
            HostMessages.PreviewShow(@"C:\p\plan.md", 40, null));
        Assert.Equal("""{"type":"preview-show","path":"C:\\p\\plan.md","line":null,"query":"Gate","anchor":null}""",
            HostMessages.PreviewShow(@"C:\p\plan.md", null, "Gate"));

        Assert.Equal("""{"type":"preview-image","tab":"t1","id":"img-3","state":"ok","mime":"image/png","data":"iVBORw0KGgo"}""",
            HostMessages.PreviewImage("t1", "img-3", "ok", "image/png", "iVBORw0KGgo"));
        Assert.Equal("""{"type":"preview-image","tab":"t1","id":"img-4","state":"too-large","mime":null,"data":null}""",
            HostMessages.PreviewImage("t1", "img-4", "too-large", null, null));
    }

    [Fact]
    public void Feldnamen_der_Datei_und_Git_Typen()
    {
        // files
        using var files = JsonDocument.Parse(HostMessages.Files(new WorkFileSnapshot(@"C:\p", [FullFile()], 3, At)));
        AssertNames(files.RootElement, "type", "snapshot");
        Assert.Equal("files", files.RootElement.GetProperty("type").GetString());
        var snap = files.RootElement.GetProperty("snapshot");
        AssertNames(snap, "root", "files", "version", "at");
        AssertNames(snap.GetProperty("files")[0], WorkFileEntryNames);
        AssertNames(snap.GetProperty("files")[0].GetProperty("touches")[0], WorkFileTouchNames);
        Assert.Equal("\"2026-10-19T10:00:00+00:00\"", snap.GetProperty("at").GetRawText());

        // file-changes
        var change = new FileChange("a1", "reviewer", "modified", At, 5, 1, 12, [new DiffLine("-", "alt")]);
        using var changes = JsonDocument.Parse(HostMessages.FileChanges(@"C:\p\a.cs", new FileChanges(@"C:\p\a.cs", [change], false)));
        AssertNames(changes.RootElement, "type", "path", "changes", "truncated");
        AssertNames(changes.RootElement.GetProperty("changes")[0], "agentId", "name", "kind", "at", "added", "removed", "line", "diff");
        AssertNames(changes.RootElement.GetProperty("changes")[0].GetProperty("diff")[0], "op", "text");

        // git
        var gitChange = new GitChange(@"C:\p\b.cs", "b.cs", "renamed", @"C:\p\c.cs", true, false, ["reviewer"]);
        var git = new GitSnapshot("ok", null, "main", "abc1234", "origin/main", 1, 0, [gitChange], 1,
            [new GitCommit("abc1234", "feat: x")], 2, At);
        using var gitDoc = JsonDocument.Parse(HostMessages.Git(git));
        AssertNames(gitDoc.RootElement, "type", "snapshot");
        Assert.Equal("git", gitDoc.RootElement.GetProperty("type").GetString());
        var gitSnap = gitDoc.RootElement.GetProperty("snapshot");
        AssertNames(gitSnap, "state", "hint", "branch", "head", "upstream", "ahead", "behind", "changed", "changedTotal", "commits",
            "version", "at");
        AssertNames(gitSnap.GetProperty("changed")[0], "path", "relPath", "kind", "origPath", "staged", "unstaged", "agents");
        AssertNames(gitSnap.GetProperty("commits")[0], "hash", "subject");
        Assert.Equal("[\"reviewer\"]", gitSnap.GetProperty("changed")[0].GetProperty("agents").GetRawText());
    }


    private static readonly string[] MessageItemNames =
    [
        "id", "kind", "at", "from", "to", "summary", "text", "truncated", "control", "delivery", "deliveredAt", "round",
        "roundState", "runKey", "sessionId", "currentSession",
    ];

    private static MessageItemDto FullItem() => new(
        Id: "m1", Kind: "follow-up", At: "2026-10-19T10:00:00.000Z",
        From: new MessagePartyDto("main", "Haupt", null), To: new MessagePartyDto("a1", "alpha", "blue"),
        Summary: "Zusatzauftrag", Text: "Also write extra.txt", Truncated: false, Control: null,
        Delivery: "delivered", DeliveredAt: "2026-10-19T10:00:03.000Z", Round: 2, RoundState: "running",
        RunKey: null, SessionId: "sess-1", CurrentSession: true);

    [Fact]
    public void Nachrichten_und_Team_haben_die_vereinbarte_Form()
    {
        Assert.Equal(
            """{"type":"messages","items":[{"id":"m1","kind":"follow-up","at":"2026-10-19T10:00:00.000Z","from":{"key":"main","name":"Haupt","color":null},"to":{"key":"a1","name":"alpha","color":"blue"},"summary":"Zusatzauftrag","text":"Also write extra.txt","truncated":false,"control":null,"delivery":"delivered","deliveredAt":"2026-10-19T10:00:03.000Z","round":2,"roundState":"running","runKey":null,"sessionId":"sess-1","currentSession":true}],"dropped":0,"version":5}""",
            HostMessages.Messages(new MessageTimelineDto([FullItem()], 0, 5)));
        Assert.Equal("""{"type":"messages","items":[],"dropped":12,"version":0}""",
            HostMessages.Messages(new MessageTimelineDto([], 12, 0)));

        var open = new TaskListDto([new TaskItemDto("3", "Abschluss pruefen", "pending", null, null, ["2"])], AllDone: false, Total: 1);
        var team = new TeamDto("session-2ccd1790#1", "session-2ccd1790",
            [new TeamMemberDto("aalpha-1", "alpha", "blue", "2026-10-19T10:00:00.000Z")], open, Ended: false, CurrentSession: true);
        Assert.Equal(
            """{"type":"team","teams":[{"key":"session-2ccd1790#1","name":"session-2ccd1790","members":[{"agentId":"aalpha-1","name":"alpha","color":"blue","joined":"2026-10-19T10:00:00.000Z"}],"tasks":{"items":[{"id":"3","subject":"Abschluss pruefen","status":"pending","owner":null,"ownerColor":null,"blockedBy":["2"]}],"allDone":false,"total":1},"ended":false,"currentSession":true}],"sessionTasks":null,"version":3}""",
            HostMessages.Team(new TeamSnapshotDto([team], null, 3)));
        var held = new TaskListDto([new TaskItemDto("1", "a", "completed", "alpha", "blue", [])], AllDone: true, Total: 1);
        Assert.Equal(
            """{"type":"team","teams":[],"sessionTasks":{"items":[{"id":"1","subject":"a","status":"completed","owner":"alpha","ownerColor":"blue","blockedBy":[]}],"allDone":true,"total":1},"version":4}""",
            HostMessages.Team(new TeamSnapshotDto([], held, 4)));

        Assert.Throws<ArgumentNullException>(() => HostMessages.Messages(null!));
        Assert.Throws<ArgumentNullException>(() => HostMessages.Team(null!));
    }

    // ---- Host → JS: Agentenfenster ----

    [Fact]
    public void Zustand_und_Ziel_des_Agentenfensters_als_JSON()
    {
        Assert.Equal("""{"type":"agent-window","open":true}""", HostMessages.AgentWindowState(true));
        Assert.Equal("""{"type":"agent-window","open":false}""", HostMessages.AgentWindowState(false));
        // Ziel: jedes Feld wird geschrieben, ein fehlendes als null; focus immer, am Ende.
        Assert.Equal("""{"type":"agent-window-target","runKey":null,"agentId":null,"focus":true,"frame":null}""", HostMessages.AgentWindowTarget(null, null));
        Assert.Equal("""{"type":"agent-window-target","runKey":"w1","agentId":null,"focus":true,"frame":null}""", HostMessages.AgentWindowTarget("w1", null));
        Assert.Equal("""{"type":"agent-window-target","runKey":null,"agentId":"a1","focus":true,"frame":null}""", HostMessages.AgentWindowTarget(null, "a1"));
        // Ziel der Automatik bei offenem Fenster: rollt nur, Auswahl, Ansicht und Fokus der Seite bleiben.
        Assert.Equal("""{"type":"agent-window-target","runKey":"w2","agentId":null,"focus":false,"frame":null}""", HostMessages.AgentWindowTarget("w2", null, focus: false));
        // Rahmen: immer geschrieben, am Ende.
        Assert.Equal("""{"type":"agent-window-target","runKey":null,"agentId":null,"focus":true,"frame":"background"}""", HostMessages.AgentWindowTarget(null, null, true, "background"));
    }

    [Fact]
    public void Verlauf_hat_die_vereinbarte_Form()   // flach wie messages
    {
        var item = new HistoryItemDto(
            Id: 7, At: new DateTimeOffset(2026, 11, 3, 9, 15, 0, TimeSpan.FromHours(1)), Kind: "wait", AgentId: null,
            Name: "Hauptsitzung", AgentKind: null, State: null, RunKey: null, RunName: null, GateIndex: null, GateTitle: null,
            Done: null, Total: null, WaitKind: "permission", Tool: "Bash", Summary: "echo 1",
            EndedAt: new DateTimeOffset(2026, 11, 3, 9, 15, 4, 500, TimeSpan.FromHours(1)), DurationMs: 4500, Reason: null);
        Assert.Equal(
            """{"type":"history","items":[{"id":7,"at":"2026-11-03T09:15:00+01:00","kind":"wait","agentId":null,"name":"Hauptsitzung","agentKind":null,"state":null,"runKey":null,"runName":null,"gateIndex":null,"gateTitle":null,"done":null,"total":null,"waitKind":"permission","tool":"Bash","summary":"echo 1","endedAt":"2026-11-03T09:15:04.5+01:00","durationMs":4500,"reason":null}],"dropped":3,"version":9}""",
            HostMessages.History(new HistoryDto([item], 3, 9)));
        Assert.Equal("""{"type":"history","items":[],"dropped":0,"version":0}""", HostMessages.History(new SessionEventLog().Snapshot()));
        Assert.Throws<ArgumentNullException>(() => HostMessages.History(null!));
    }

    [Fact]
    public void Config_trägt_die_Kachelgröße_des_Agentenfensters()
    {
        var standard = JsonDocument.Parse(HostMessages.Config(CockpitConfig.Default)).RootElement;
        AssertNames(standard, "type", "terminal", "sidebar", "agents", "agentWindow", "voice", "central", "guide");
        var view = standard.GetProperty("agentWindow");
        AssertNames(view, "tileMinWidth", "tileMinHeight");
        Assert.Equal((340, 200), (view.GetProperty("tileMinWidth").GetInt32(), view.GetProperty("tileMinHeight").GetInt32()));

        var own = HostMessages.Config(CockpitConfig.Default with { AgentWindowTileMinWidth = 500, AgentWindowTileMinHeight = 300 });
        Assert.EndsWith(""","agentWindow":{"tileMinWidth":500,"tileMinHeight":300},"voice":{"buttonMode":"hold"},"central":{"listMode":"project","period":"30d","onlyActive":false,"agentsPoll":60,"artifactsSort":"recent"},"guide":{"enabled":true}}""", own);
    }

    [Fact]
    public void Zeiten_der_2c_als_Text_in_UTC()
    {
        var local = new DateTimeOffset(2026, 10, 27, 10, 45, 4, 516, TimeSpan.FromHours(1));
        var text = IsoTime.Format(local);
        Assert.Equal("2026-10-27T09:45:04.516Z", text);
        Assert.Equal(local, DateTimeOffset.Parse(text, CultureInfo.InvariantCulture));   // derselbe Zeitpunkt
        Assert.Equal("2026-10-19T10:00:00.000Z", IsoTime.Format(new DateTimeOffset(2026, 10, 19, 10, 0, 0, TimeSpan.Zero)));
        // Unter einer Millisekunde wird abgeschnitten, nicht gerundet; die Kultur des Threads zählt nicht.
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("th-TH");   // buddhistischer Kalender (Jahr 2569)
            Assert.Equal("2026-10-19T10:00:00.999Z", IsoTime.Format(At.AddTicks(9_999_999)));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    // ---- Link-Regeln ----

    [Theory]
    [InlineData("https://github.com/a/b/pull/1", LinkKind.Browser, "https://github.com/a/b/pull/1")]
    [InlineData("mailto:a@b.de", LinkKind.Browser, "mailto:a@b.de")]
    [InlineData("file:///C:/a%20b/c.txt", LinkKind.File, @"C:\a b\c.txt")]
    [InlineData("file:///C:/x/setup.exe", LinkKind.File, @"C:\x\setup.exe")]   // nur Datei-Aktion, nie Ausführen
    [InlineData("file://server/share/x.txt", LinkKind.Denied, null)]
    [InlineData("file:////server/share/x.txt", LinkKind.Denied, null)]
    [InlineData(@"C:\x\y.txt", LinkKind.Denied, null)]                          // ohne Schema kein Link
    [InlineData("vscode://file/c:/x.txt", LinkKind.Denied, null)]
    [InlineData("javascript:alert(1)", LinkKind.Denied, null)]
    [InlineData("", LinkKind.Denied, null)]
    public void Links_werden_nach_Regel_eingeordnet(string uri, LinkKind kind, string? target)
    {
        Assert.Equal(new LinkAction(kind, target), UrlPolicy.Classify(uri));
    }

    [Fact]
    public void Nur_sichere_Links_werden_geöffnet()
    {
        Assert.Equal(LinkKind.Browser, UrlPolicy.Classify("https://code.claude.com/docs").Kind);
        Assert.Equal(LinkKind.Browser, UrlPolicy.Classify("mailto:a@b.de").Kind);
        Assert.Equal(new LinkAction(LinkKind.File, @"C:\Windows\System32\calc.exe"), UrlPolicy.Classify("file:///C:/Windows/System32/calc.exe"));
        Assert.Equal(LinkKind.Denied, UrlPolicy.Classify("javascript:alert(1)").Kind);
        Assert.Equal(LinkKind.Denied, UrlPolicy.Classify("kein link").Kind);
        Assert.Equal(new LinkAction(LinkKind.Denied, null), UrlPolicy.Classify(null));
    }

    [Fact]
    public void Browser_Ziel_ist_die_escapte_Adresse()
    {
        // Target = Uri.AbsoluteUri (escaped, für ShellExecute sicherer).
        Assert.Equal(new LinkAction(LinkKind.Browser, "https://example.com/"), UrlPolicy.Classify("https://example.com"));
        Assert.Equal(new LinkAction(LinkKind.Browser, "https://a.de/%C3%A4%20b"), UrlPolicy.Classify("https://a.de/ä b"));
        Assert.Equal(new LinkAction(LinkKind.Browser, "https://a.de/"), UrlPolicy.Classify("HTTPS://A.DE"));
    }

    [Fact]
    public void Link_muss_mit_seinem_Schema_beginnen()
    {
        // Uri.TryCreate nimmt auch Pfade ohne Schema als file: an.
        Assert.Equal(LinkKind.Denied, UrlPolicy.Classify("C:/x/y.txt").Kind);
        Assert.Equal(LinkKind.Denied, UrlPolicy.Classify(@"\\server\share\x.txt").Kind);
        Assert.Equal(LinkKind.Denied, UrlPolicy.Classify(" https://a.de").Kind);
        Assert.Equal(LinkKind.Denied, UrlPolicy.Classify("file://localhost/C:/x.txt").Kind);           // nur leerer Host
        Assert.Equal(LinkKind.Denied, UrlPolicy.Classify("file:///%5C%5Cserver%5Cshare%5Cx.txt").Kind); // UNC im Pfad
        Assert.Equal(new LinkAction(LinkKind.File, @"C:\x.txt"), UrlPolicy.Classify("FILE:///C:/x.txt"));
    }

    // ---- Pfadregel ----

    [Theory]
    [InlineData(@"C:\x\y.txt", @"C:\x\y.txt")]
    [InlineData(@"C:\a\..\b", @"C:\b")]                                  // nach Normalisierung
    [InlineData("C:/x/y.txt", @"C:\x\y.txt")]
    [InlineData(@"Q:\gibt-es-nicht\x.txt", @"Q:\gibt-es-nicht\x.txt")]  // keine Existenzprüfung
    [InlineData(@"\\server\x", null)]
    [InlineData("//server/x", null)]
    [InlineData(@"\\wsl.localhost\Ubuntu\x", null)]                     // bekannte Grenze der Regel
    [InlineData(@"\\?\C:\x", null)]
    [InlineData(@"\\.\pipe\x", null)]
    [InlineData(@"\??\C:\x", null)]
    [InlineData(@"x\y", null)]
    [InlineData("C:foo", null)]
    [InlineData("", null)]
    [InlineData(@"C:\x\NUL", null)]  // besteht die erste Prüfung; GetFullPath deutet es zu \\.\NUL um → Sicherung
    // Gerätename erst nach der ersten Normalisierung am Ende: Ergebnis C:\x\NUL, die nächste (beim Öffnen) machte
    // \\.\NUL daraus – kein Fixpunkt, also gesperrt.
    [InlineData(@"C:\x\NUL\.", null)]
    [InlineData(@"C:\x\NUL\y\..", null)]
    [InlineData(@"C:\x\nul...\.", null)]
    [InlineData(@"C:\x\NUL .\.", null)]
    public void Nur_Laufwerkspfade_sind_erlaubt(string path, string? expected)
    {
        Assert.Equal(expected, UrlPolicy.CheckLocalPath(path));
    }

    [Theory]
    [InlineData(@"C:\x\a.md. ", @"C:\x\a.md")]         // Punkt und Leerzeichen am Ende
    [InlineData(@"C:\x.\a.md", @"C:\x\a.md")]          // Punkt am Ende eines Ordners
    [InlineData(@"C:\x\...", @"C:\x\")]                // Punkte am Ende des Pfads fallen weg, der Trenner bleibt
    [InlineData(@"C:\x\NUL\y.txt", @"C:\x\NUL\y.txt")] // „NUL“ als Ordner mitten im Pfad ist kein Gerät
    [InlineData(@"C:\x\NUL\..\y", @"C:\x\y")]
    [InlineData(@"C:\NUTZER~1\a\..\b", @"C:\NUTZER~1\b")]
    public void Ergebnis_der_Pfadregel_ist_ein_Fixpunkt(string path, string expected)
    {
        // Wächter für die Fixpunkt-Prüfung: Gewöhnliche Pfade, die die Normalisierung ändert, bleiben erlaubt, und ihr
        // Ergebnis besteht die Regel unverändert noch einmal.
        Assert.Equal(expected, UrlPolicy.CheckLocalPath(path));
        Assert.Equal(expected, UrlPolicy.CheckLocalPath(expected));
    }

    [Fact]
    public void Langer_Pfad_ist_ein_Fixpunkt()
    {
        var segment = new string('a', 200);
        var expected = $@"C:\{segment}\{segment}\x.md";                  // 409 Zeichen, über MAX_PATH
        Assert.Equal(expected, UrlPolicy.CheckLocalPath($@"C:\{segment}\{segment}\y\..\x.md. "));
        Assert.Equal(expected, UrlPolicy.CheckLocalPath(expected));
    }

    [Fact]
    public void Pfad_mit_Null_Zeichen_ist_gesperrt()
    {
        // GetFullPath wirft ArgumentException; die Regel sperrt den Pfad, statt zu werfen.
        Assert.Null(UrlPolicy.CheckLocalPath("C:\\x\0y"));
        Assert.Equal(LinkKind.Denied, UrlPolicy.Classify("file:///C:/x%00y").Kind);
    }

    [Fact]
    public void Pfadregel_greift_nicht_auf_das_Dateisystem_zu()
    {
        // Ohne Zeitmessung mit einem erfundenen UNC-Namen: Bei einem Rückfall auf einen Dateizugriff
        // löste gerade dieser Test eine Namensauflösung im lokalen Netz und womöglich eine SMB-Anmeldung aus.
        Assert.Null(UrlPolicy.CheckLocalPath(null));

        // 8.3-Kurznamen bleiben stehen: Path.GetFullPath allein löste „~“ über GetLongPathNameW
        // auf (Dateizugriff; gemessen: C:\PROGRA~1 → C:\Program Files).
        Assert.Equal(@"C:\PROGRA~1\x.txt", UrlPolicy.CheckLocalPath(@"C:\PROGRA~1\x.txt"));
        Assert.Equal(@"C:\NUTZER~1\b", UrlPolicy.CheckLocalPath(@"C:\NUTZER~1\a\..\b"));
        // „*“ ist der Platzhalter dafür und kommt in keinem Windows-Dateinamen vor → gesperrt.
        Assert.Null(UrlPolicy.CheckLocalPath(@"C:\x\*.txt"));
    }

    // ---- Drag & Drop ----

    [Fact]
    public void Abgelegte_Dateien_werden_wie_in_Windows_Terminal_eingefügt()
    {
        Assert.Equal(@"C:\a.txt", DropText.Format([@"C:\a.txt"]));
        Assert.Equal("\"C:\\a b\\c.txt\" D:\\x.png", DropText.Format([@"C:\a b\c.txt", @"D:\x.png"]));
        Assert.Equal("", DropText.Format([]));
    }
}
