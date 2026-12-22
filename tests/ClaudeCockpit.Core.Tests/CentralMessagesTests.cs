// CentralMessagesTests.cs – die feste Liste der Zentrale (CentralMessages.Accepts), der Parser ihrer Nachrichten (central-*)
//                           und die Host-Nachrichten central-state und central-messages
// Stand: 2026-12-22
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.StartPage;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class CentralMessagesTests
{
    private static List<Type> MessageTypes() => typeof(WebMessage).Assembly.GetTypes()
        .Where(t => t.IsSubclassOf(typeof(WebMessage)) && !t.IsAbstract)
        .ToList();

    private static WebMessage Blank(Type type) =>
        (WebMessage)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);

    /// <summary>Die Nachrichten der Seite der Zentrale.</summary>
    private static readonly string[] CentralTypes =
    [
        "central-ready", "central-select", "central-front", "central-resume", "central-new", "central-continue-last",
        "central-attach", "central-open-folder", "central-drop-folder", "central-reveal", "central-copy-id",
        "central-messages", "central-refresh", "central-prefs", "central-recheck",
        "central-frame-bounds", "central-side-toggle", "central-side-front", "central-side-end", "central-release",
        "central-reframe", "central-area", "central-side-with", "central-task-continue",
        "central-stats-hint",
        "central-hide", "central-unhide",
    ];

    /// <summary>Dateinachrichten des Bereichs „Dateien“.</summary>
    private static readonly string[] FileTypes =
    [
        "search", "preview-open", "preview-close", "preview-image", "git-diff", "open-file", "reveal-file", "editor-chosen",
        "clipboard-write",
    ];

    /// <summary>Nachrichten des Bereichs „Aufgaben“.</summary>
    private static readonly string[] TaskTypes =
    [
        "task-run-now", "task-stop", "task-set-active", "task-delete", "task-save", "task-preview", "task-allow", "task-seen",
        "task-detail", "task-open-folder", "task-review", "task-rule-check",
    ];

    /// <summary>Was die Zentrale annimmt; dazu command nur mit dem Namen close.</summary>
    private static readonly string[] Accepted =
    [
        .. CentralTypes, .. TaskTypes, "log", "set-theme", "open-config", "open-link", "tasks-mcp", "stats-mcp", "update-check-now", "update-auto-check", "update-open-notes", "update-install", "update-wait", "update-wait-cancel", "update-dialog", "update-idle-facts", "artifacts-in-app", "artifact-view-signout",
        .. FileTypes, "archive-search", "artifact-open-browser",   // Suche in Gesprächen, „Im Browser öffnen“
        "artifact-view-open", "archive-agent",   // Anzeige im Fenster, Sitzung des Archivs
        "artifact-tab",   // Reiter der Anzeige (die Aktionen prüft der Router)
        "guide-request", "guide-seen", "guide-reset", "guide-enabled",
    ];

    private const string Sid = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e";
    private const string APath = @"""C:\\proj""";   // JSON-Text für C:\proj

    private static WebMessage? P(string json) => WebMessageParser.Parse(json);

    // ---- feste Liste

    [Fact]
    public void Zentrale_nimmt_nur_die_feste_Liste_an()
    {
        var names = new HashSet<string>();
        foreach (var type in MessageTypes())
        {
            var message = Blank(type);
            var name = WebMessageParser.TypeName(message);
            names.Add(name);
            var accepted = CentralMessages.Accepts(message, out var reason);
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
        Assert.Equal(146, names.Count);   // ein neuer Typ muss hier bewusst eingeordnet werden
        // Die 26 der Seite der Zentrale und central-open der Hauptseite.
        Assert.Equal(28, names.Count(n => n.StartsWith("central-", StringComparison.Ordinal)));
        Assert.DoesNotContain("central-open", Accepted);
        // die Nachrichten des Rahmens der Hauptseite heißen bewusst nicht central-… (MessageRouter verwirft die).
        Assert.Contains("frame-release", names);
        Assert.Contains("frame-request", names);
        Assert.DoesNotContain("frame-release", Accepted);
        Assert.DoesNotContain("frame-request", Accepted);
    }

    [Fact]
    public void Zentrale_verwirft_Terminal_und_Nachrichten_anderer_Seiten_mit_Grund()
    {
        WebMessage[] terminal =
        [
            new InputMessage("main", "x"), new ResizeMessage("main", 80, 24), new BinaryMessage("main", "x"),
            new ReadyMessage("main", 80, 24), new PasteRequestMessage("main"),
            new DropFilesMessage("main"), new ProgramStatusMessage("main", "state=idle"),
        ];
        foreach (var message in terminal)
        {
            Assert.False(CentralMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("kein Terminal", reason);
        }
        WebMessage[] elsewhere =
        [
            new CentralOpenMessage(), new TasksOpenMessage(), new TasksReadyMessage(),
            new ArchiveOpenMessage(), new AgentWindowOpenMessage(null, null), new FileChangesRequest(@"C:\a.md"),
            new ShowInMainMessage(@"C:\a.md", null, null), new VoiceButtonModeMessage("hold"),
            new BannerActionMessage("keep-cron", "cron-1"), new TaskContinueMessage("0000000a", "20261117-080000"),
            new FrameReleaseMessage(), new FrameRequestMessage(), new PreviewUndockMessage("p1", @"C:\a.md", null, null!),
        ];
        foreach (var message in elsewhere)
        {
            Assert.False(CentralMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("nur im Hauptfenster", reason);
        }
        Assert.Throws<ArgumentNullException>(() => CentralMessages.Accepts(null!, out _));
    }


    [Fact]
    public void Zentrale_nimmt_task_Nachrichten_aber_nicht_tasks_ready_und_task_continue()
    {
        WebMessage[] tasks =
        [
            new TaskRunNowMessage("0000000a"), new TaskStopMessage("0000000a", "20261117-080000"),
            new TaskSetActiveMessage("0000000a", true, null), new TaskDeleteMessage("0000000a"),
            new TaskSeenMessage("0000000a", "20261117-080000"), new TaskDetailRequest("0000000a", "20261117-080000"),
            new TaskOpenFolderMessage("0000000a"), new CentralTaskContinueMessage("0000000a", "20261117-080000"),
            new TaskReviewMessage("0000000a", AutoTaskReviewAction.Revert), new TaskRuleCheckMessage(["Read(*)"]),
        ];
        foreach (var message in tasks)
        {
            Assert.True(CentralMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("", reason);
        }
        foreach (var message in new WebMessage[] { new TasksReadyMessage(), new TaskContinueMessage("0000000a", "20261117-080000") })
        {
            Assert.False(CentralMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("nur im Hauptfenster", reason);
        }
    }

    [Fact]
    public void central_task_continue_mit_falschen_Kennungen_verworfen()
    {
        Assert.Equal(new CentralTaskContinueMessage("0000000a", "20261117-080000"),
                     P("""{"type":"central-task-continue","taskId":"0000000a","runId":"20261117-080000"}"""));
        foreach (var json in new[]
                 {
                     """{"type":"central-task-continue"}""", """{"type":"central-task-continue","taskId":"0000000a"}""",
                     """{"type":"central-task-continue","runId":"20261117-080000"}""",
                     """{"type":"central-task-continue","taskId":"../x","runId":"20261117-080000"}""",
                     """{"type":"central-task-continue","taskId":"0000000a","runId":"../x"}""",
                     """{"type":"central-task-continue","taskId":5,"runId":"20261117-080000"}""",
                     """{"type":"central-task-continue","taskId":"0000000a","runId":null}""",
                 })
            Assert.Null(P(json));
    }

    [Fact]
    public void central_tasks_open_gibt_es_nicht_mehr()
    {
        Assert.Null(P("""{"type":"central-tasks-open"}"""));
        Assert.DoesNotContain(MessageTypes(), t => WebMessageParser.TypeName(Blank(t)) == "central-tasks-open");
    }
    [Fact]
    public void Zentrale_command_nur_close()
    {
        Assert.True(CentralMessages.Accepts(new CommandMessage("close"), out var reason));
        Assert.Equal("", reason);
        foreach (var name in new[] { "restart", "devtools", "Close", "" })
        {
            Assert.False(CentralMessages.Accepts(new CommandMessage(name), out reason), name);
            Assert.Equal("nur im Hauptfenster", reason);
        }
    }

    [Fact]
    public void Andere_Fenster_nehmen_keine_Nachricht_der_Zentrale_an()
    {
        foreach (var type in MessageTypes())
        {
            var message = Blank(type);
            var name = WebMessageParser.TypeName(message);
            // auch die Nachrichten des Rahmens der Hauptseite (frame-release, frame-request) nimmt kein Nebenfenster an.
            if (!name.StartsWith("central-", StringComparison.Ordinal) && !name.StartsWith("frame-", StringComparison.Ordinal)) continue;
            Assert.False(WebMessageParser.IsTerminalMessage(message), name);
            Assert.False(AgentWindowMessages.Accepts(message, out var reason), name);
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(ArchiveWindowMessages.Accepts(message, out reason), name);
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(UsageWindowMessages.Accepts(message, out reason), name);
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(PreviewWindowMessages.Accepts(message, "p1", out reason), name);
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(TasksWindowMessages.Accepts(message, out reason), name);
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(ArtifactWindowMessages.Accepts(message), name);
        }
    }

    [Fact]
    public void Seite_und_Titel_des_Fensters()
    {
        Assert.Equal("https://cockpit.example/central.html", CockpitOrigin.CentralPage);
        Assert.True(CockpitOrigin.IsInternal(CockpitOrigin.CentralPage));
        // Fester Titel ohne Ordner: Die Zentrale gehört keinem Arbeitsordner (Rauchtests suchen sie über ihre Adresse).
        Assert.Equal("Zentrale – Claude Cockpit", HostTexts.CentralWindowTitle);
        Assert.Equal("Diese Sitzung läuft schon in einem anderen Programm; die Zentrale startet sie nicht ein zweites Mal.",
            HostTexts.CentralSessionElsewhere);
        // Hosttexte zitieren Knöpfe ohne Zeichen, so wie sie in der Zentrale heißen.
        Assert.Equal("Diese Sitzung läuft im Hintergrund – „Anhängen“ statt „Fortsetzen“.", HostTexts.CentralSessionInBackground);
        Assert.Equal("Die Zentrale kennt den Ordner dieser Sitzung nicht und kann sie deshalb nicht fortsetzen. Eine neue Sitzung beginnst du mit „Ordner öffnen …“.",
            HostTexts.CentralSessionNoFolder);
        foreach (var text in new[]
                 {
                     HostTexts.CentralSessionElsewhere, HostTexts.CentralSessionInBackground, HostTexts.CentralSessionNoFolder,
                     HostTexts.CentralStartBusy, HostTexts.CentralRecoveryFailedText, HostTexts.CentralDisplayFailedText,
                     HostTexts.CentralPrefsNotSaved("Grund"),
                 })
            Assert.False(text.AsSpan().IndexOfAny("▶⧉⇢＋↻📁◈⏱⚙🔔") >= 0, $"Zeichen im Hosttext der Zentrale: „{text}“");   // Zeichen: Abwesenheit
    }

    // ---- Parser

    [Fact]
    public void Nachrichten_ohne_Felder()
    {
        Assert.Equal(new CentralReadyMessage(), P("""{"type":"central-ready"}"""));
        Assert.Equal(new CentralOpenFolderMessage(), P("""{"type":"central-open-folder"}"""));
        // Drop: die Pfade liegen in den AdditionalObjects (wie start-drop); ein Pfad aus der Seite zählt nicht.
        Assert.Equal(new CentralDropFolderMessage(), P("""{"type":"central-drop-folder","path":"C:\\Windows"}"""));
        Assert.Equal(new CentralRefreshMessage(), P("""{"type":"central-refresh"}"""));
        Assert.Equal(new CentralRecheckMessage(), P("""{"type":"central-recheck"}"""));
        // Ohne Terminalbezug: ein ungültiges term ändert nichts.
        Assert.Equal(new CentralReadyMessage(), P("""{"type":"central-ready","term":"../x"}"""));
        Assert.Null(P("""{"type":"central-unbekannt"}"""));
        Assert.Null(P("""{"type":"central"}"""));
    }

    [Fact]
    public void Typnamen_und_ohne_Terminal()
    {
        WebMessage[] all =
        [
            new CentralReadyMessage(), new CentralSelectMessage(CentralScopes.All, null), new CentralFrontMessage(Sid, null),
            new CentralResumeMessage(Sid), new CentralNewMessage(@"C:\p"), new CentralContinueLastMessage(@"C:\p"),
            new CentralAttachMessage("ab12cd34", @"C:\p"), new CentralOpenFolderMessage(), new CentralDropFolderMessage(),
            new CentralRevealMessage(@"C:\p"), new CentralCopyIdMessage(Sid),
            new CentralMessagesRequest(Sid), new CentralRefreshMessage(), new CentralPrefsMessage("project", "30d", false),
            new CentralRecheckMessage(),
            new CentralFrameBoundsMessage(0, 0, 800, 600), new CentralSideToggleMessage(Sid, null, false), new CentralSideFrontMessage(null, null),
            new CentralSideEndMessage(), new CentralReleaseMessage(null, 4711), new CentralReframeMessage(Sid, null),
            new CentralAreaMessage(CentralAreas.Files), new CentralSideWithMessage(Sid, null, null, 4712),
            new CentralTaskContinueMessage("0000000a", "20261117-080000"), new CentralStatsHintMessage(1, CentralStatsHintActions.Seen, [("k", "info")]),
            new CentralHideMessage(@"C:\p"), new CentralUnhideMessage(@"C:\p"),
        ];
        Assert.Equal(CentralTypes, all.Select(WebMessageParser.TypeName));
        Assert.All(all, m => Assert.False(WebMessageParser.IsTerminalMessage(m)));
        Assert.Equal("frame-release", WebMessageParser.TypeName(new FrameReleaseMessage()));
        Assert.Equal("frame-request", WebMessageParser.TypeName(new FrameRequestMessage()));
        Assert.False(WebMessageParser.IsTerminalMessage(new FrameReleaseMessage()));
        Assert.False(WebMessageParser.IsTerminalMessage(new FrameRequestMessage()));
    }

    [Fact]
    public void Zentrale_nimmt_die_Dateinachrichten_des_Bereichs_Dateien_an()
    {
        WebMessage[] files =
        [
            new SearchRequest(1, "x"), new PreviewOpenMessage("p1", @"C:\a.md"), new PreviewCloseMessage("p1"),
            new PreviewImageRequest("p1", "img-1", @"C:\a.png"), new GitDiffRequest(@"C:\a.md"), new OpenFileMessage(@"C:\a.md", 3, 1),
            new RevealFileMessage(@"C:\a.md"), new EditorChosenMessage(1, "vscode"),
            new ClipboardWriteMessage("main", @"C:\a.md"),   // „Pfad kopieren“; trägt term, ist hier aber keine Terminal-Eingabe
        ];
        Assert.Equal(FileTypes, files.Select(WebMessageParser.TypeName));
        foreach (var message in files)
        {
            Assert.True(CentralMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("", reason);
        }
        // Weiter verworfen: Änderungen einer Sitzung, „im Hauptfenster zeigen“ und die Abdock-Nachrichten der Vorschau.
        foreach (var message in new WebMessage[]
                 {
                     new FileChangesRequest(@"C:\a.md"), new ShowInMainMessage(@"C:\a.md", 3, null),
                     new PreviewUndockMessage("p1", @"C:\a.md", null, null!), new PreviewDockMessage("p1", null!), new PreviewReadyMessage(),
                 })
        {
            Assert.False(CentralMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("nur im Hauptfenster", reason);
        }
    }

    [Fact]
    public void frame_release_und_frame_request_der_Hauptseite()
    {
        Assert.Equal(new FrameReleaseMessage(), P("""{"type":"frame-release"}"""));
        Assert.Equal(new FrameRequestMessage(), P("""{"type":"frame-request"}"""));
        // Ohne Felder: term, Rechteck oder Nummer aus der Seite zählen nicht (der Host kennt seine Lage selbst).
        Assert.Equal(new FrameReleaseMessage(), P("""{"type":"frame-release","term":"../x","pid":4711}"""));
        Assert.Equal(new FrameRequestMessage(), P("""{"type":"frame-request","x":0,"y":0,"width":10,"height":10}"""));
        // frame-state geht nur Host → JS; andere Namen gibt es nicht.
        foreach (var json in new[] { """{"type":"frame-state","frame":"none","central":true}""", """{"type":"frame"}""", """{"type":"frame-"}""",
                                     """{"type":"Frame-release"}""", """{"type":"central-frame-release"}""" })
            Assert.Null(P(json));
    }

    [Fact]
    public void central_frame_bounds_vier_Zahlen_in_CSS_Pixeln()
    {
        Assert.Equal(new CentralFrameBoundsMessage(10, 20.5, 1400, 900),
                     P("""{"type":"central-frame-bounds","x":10,"y":20.5,"width":1400,"height":900}"""));
        // 0 ist gültig (Größe und Bildschirm prüft erst der Host, FrameLayout.Check); 100 000 die Grenze wie artifact-view-bounds.
        Assert.Equal(new CentralFrameBoundsMessage(0, 0, 0, 0), P("""{"type":"central-frame-bounds","x":0,"y":0,"width":0,"height":0}"""));
        Assert.Equal(new CentralFrameBoundsMessage(100_000, 100_000, 100_000, 100_000),
                     P("""{"type":"central-frame-bounds","x":100000,"y":100000,"width":100000,"height":100000}"""));
        foreach (var field in new[] { "x", "y", "width", "height" })
        {
            foreach (var bad in new[] { null, "null", "\"10\"", "-1", "100001", "true", "[]", "1e400" })
            {
                var fields = new Dictionary<string, string?> { ["x"] = "10", ["y"] = "20", ["width"] = "1400", ["height"] = "900" };
                fields[field] = bad;
                var json = "{\"type\":\"central-frame-bounds\"" + string.Concat(fields.Where(f => f.Value is not null).Select(f => ",\"" + f.Key + "\":" + f.Value)) + "}";
                Assert.Null(P(json));
            }
        }
    }

    [Fact]
    public void central_side_toggle_Zeile_wie_central_front_und_raise()
    {
        Assert.Equal(new CentralSideToggleMessage(Sid, null, true), P("{\"type\":\"central-side-toggle\",\"sessionId\":\"" + Sid + "\",\"raise\":true}"));
        Assert.Equal(new CentralSideToggleMessage(Sid, null, false), P("{\"type\":\"central-side-toggle\",\"sessionId\":\"" + Sid + "\",\"raise\":false}"));
        Assert.Equal(new CentralSideToggleMessage(Sid.ToUpperInvariant(), null, false),
                     P("{\"type\":\"central-side-toggle\",\"sessionId\":\"" + Sid.ToUpperInvariant() + "\",\"raise\":false}"));
        // Zeile ohne Kennung (pid:‹n›): die Nummer wie bei central-front.
        Assert.Equal(new CentralSideToggleMessage(null, 4711, true), P("""{"type":"central-side-toggle","pid":4711,"raise":true}"""));
        Assert.Equal(new CentralSideToggleMessage(null, 4711, false), P("""{"type":"central-side-toggle","sessionId":null,"pid":4711,"raise":false}"""));
        // raise Pflicht als Wahrheitswert (mit beiden Formen der Zeile).
        foreach (var target in new[] { "\"sessionId\":\"" + Sid + "\"", "\"pid\":4711" })
            foreach (var bad in new[] { null, "null", "\"true\"", "1", "0" })
            {
                var field = bad is null ? "" : ",\"raise\":" + bad;
                Assert.Null(P("{\"type\":\"central-side-toggle\"," + target + field + "}"));
            }
    }

    /// <summary>Gemeinsame Regel „Zeile wie bei central-front“: Fehlformen, die jede Nachricht mit Pflichtzeile
    /// verwirft; <paramref name="extra"/> = weitere Pflichtfelder als JSON-Teil (mit führendem Komma) oder leer.</summary>
    private static void RowTargetRejected(string type, string extra)
    {
        string[] bad =
        [
            "",                                                                // keins
            ",\"sessionId\":null,\"pid\":null",                                 // beide null = keins
            ",\"sessionId\":\"" + Sid + "\",\"pid\":4711",                      // beide gesetzt
            ",\"sessionId\":\"\"", ",\"sessionId\":\"s-1\"", ",\"sessionId\":\"pid:4711\"",   // pid:‹n› nur als Zahl im Feld pid
            ",\"sessionId\":5", ",\"sessionId\":\"" + Sid + " \"", ",\"sessionId\":\"\\ud800\"",
            ",\"pid\":0", ",\"pid\":-1", ",\"pid\":\"4711\"", ",\"pid\":1.5", ",\"pid\":2147483648", ",\"pid\":true",
            ",\"sessionId\":\"s-1\",\"pid\":4711",                              // ein ungültiges Feld verwirft auch mit gültigem
        ];
        foreach (var fields in bad)
            Assert.Null(P("{\"type\":\"" + type + "\"" + fields + extra + "}"));
    }

    [Fact]
    public void Nachrichten_des_Rahmens_verwerfen_Zeilen_wie_central_front()
    {
        RowTargetRejected("central-side-toggle", ",\"raise\":true");
        RowTargetRejected("central-release", "");
        RowTargetRejected("central-reframe", "");
        RowTargetRejected("central-front", "");
    }

    [Fact]
    public void central_side_front_hoechstens_eine_Zeile_sonst_keine_Fokusspalte()
    {
        Assert.Equal(new CentralSideFrontMessage(Sid, null), P("{\"type\":\"central-side-front\",\"sessionId\":\"" + Sid + "\"}"));
        Assert.Equal(new CentralSideFrontMessage(null, 4711), P("""{"type":"central-side-front","pid":4711}"""));
        Assert.Equal(new CentralSideFrontMessage(null, 4711), P("""{"type":"central-side-front","sessionId":"","pid":4711}"""));
        // Fehlen beide (auch null oder sessionId leer): keine Spalte im Fokus.
        Assert.Equal(new CentralSideFrontMessage(null, null), P("""{"type":"central-side-front"}"""));
        Assert.Equal(new CentralSideFrontMessage(null, null), P("""{"type":"central-side-front","sessionId":null}"""));
        Assert.Equal(new CentralSideFrontMessage(null, null), P("""{"type":"central-side-front","sessionId":""}"""));
        Assert.Equal(new CentralSideFrontMessage(null, null), P("""{"type":"central-side-front","sessionId":null,"pid":null}"""));
        // Beide gesetzt oder ein ungültiges Feld: verworfen (nicht still ohne Fokus).
        foreach (var bad in new[]
                 {
                     "\"sessionId\":\"" + Sid + "\",\"pid\":4711", "\"sessionId\":\" \"", "\"sessionId\":\"s-1\"", "\"sessionId\":\"pid:4711\"",
                     "\"sessionId\":5", "\"sessionId\":true", "\"sessionId\":\"" + Sid + "\\n\"", "\"sessionId\":\"\\ud800\"",
                     "\"pid\":0", "\"pid\":\"4711\"", "\"pid\":1.5", "\"sessionId\":\"\",\"pid\":-1",
                 })
            Assert.Null(P("{\"type\":\"central-side-front\"," + bad + "}"));
    }

    [Fact]
    public void central_release_und_central_reframe_Zeile_wie_central_front()
    {
        Assert.Equal(new CentralReleaseMessage(Sid, null), P("{\"type\":\"central-release\",\"sessionId\":\"" + Sid + "\"}"));
        Assert.Equal(new CentralReleaseMessage(null, 4711), P("""{"type":"central-release","pid":4711}"""));
        Assert.Equal(new CentralReleaseMessage(null, int.MaxValue), P("""{"type":"central-release","sessionId":null,"pid":2147483647}"""));
        Assert.Equal(new CentralReframeMessage(Sid, null), P("{\"type\":\"central-reframe\",\"sessionId\":\"" + Sid + "\",\"pid\":null}"));
        Assert.Equal(new CentralReframeMessage(null, 4711), P("""{"type":"central-reframe","pid":4711}"""));
        // hwnd aus der Seite zählt nie (wie central-front).
        Assert.Equal(new CentralReleaseMessage(null, 4711), P("""{"type":"central-release","pid":4711,"hwnd":123}"""));
    }

    private const string Sid2 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5f";

    [Fact]
    public void central_side_with_zwei_Zeilen_wie_central_front_R6_1()
    {
        // „Nebeneinander mit“: diese Zeile und die gewählte je in beiden Formen.
        Assert.Equal(new CentralSideWithMessage(Sid, null, Sid2, null),
                     P("{\"type\":\"central-side-with\",\"sessionId\":\"" + Sid + "\",\"withSessionId\":\"" + Sid2 + "\"}"));
        Assert.Equal(new CentralSideWithMessage(Sid, null, null, 4712),
                     P("{\"type\":\"central-side-with\",\"sessionId\":\"" + Sid + "\",\"pid\":null,\"withPid\":4712}"));
        Assert.Equal(new CentralSideWithMessage(null, 4711, Sid2, null),
                     P("{\"type\":\"central-side-with\",\"pid\":4711,\"withSessionId\":\"" + Sid2 + "\",\"withPid\":null}"));
        Assert.Equal(new CentralSideWithMessage(null, 4711, null, 4712), P("""{"type":"central-side-with","pid":4711,"withPid":4712,"hwnd":1}"""));
        // Kennung und Nummer derselben Zeile sind zwei Formen – erst der Host erkennt dasselbe Cockpit.
        Assert.Equal(new CentralSideWithMessage(Sid, null, null, 4711), P("{\"type\":\"central-side-with\",\"sessionId\":\"" + Sid + "\",\"withPid\":4711}"));

        // Diese Zeile: jede Fehlform wie bei central-front, mit gültiger gewählter.
        RowTargetRejected("central-side-with", ",\"withSessionId\":\"" + Sid2 + "\"");
        // Die gewählte: dieselben Fehlformen unter withSessionId und withPid, mit gültiger dieser Zeile.
        string[] badWith =
        [
            "",
            ",\"withSessionId\":null,\"withPid\":null",
            ",\"withSessionId\":\"" + Sid2 + "\",\"withPid\":4712",
            ",\"withSessionId\":\"\"", ",\"withSessionId\":\"s-1\"", ",\"withSessionId\":\"pid:4712\"", ",\"withSessionId\":5",
            ",\"withSessionId\":\"" + Sid2 + " \"", ",\"withSessionId\":\"\\ud800\"",
            ",\"withPid\":0", ",\"withPid\":-1", ",\"withPid\":\"4712\"", ",\"withPid\":1.5", ",\"withPid\":2147483648", ",\"withPid\":true",
            ",\"withSessionId\":\"s-1\",\"withPid\":4712",
            ",\"sessionId\":\"" + Sid2 + "\"",   // die gewählte nur unter with…, nie unter den Feldern dieser Zeile
        ];
        foreach (var fields in badWith)
            Assert.Null(P("{\"type\":\"central-side-with\",\"pid\":4711" + fields + "}"));

        // Dieselbe Zeile auf beiden Seiten (Kennung Groß/Klein egal, gleiche Nummer): verworfen.
        Assert.Null(P("{\"type\":\"central-side-with\",\"sessionId\":\"" + Sid + "\",\"withSessionId\":\"" + Sid + "\"}"));
        Assert.Null(P("{\"type\":\"central-side-with\",\"sessionId\":\"" + Sid + "\",\"withSessionId\":\"" + Sid.ToUpperInvariant() + "\"}"));
        Assert.Null(P("""{"type":"central-side-with","pid":4711,"withPid":4711}"""));
    }

    [Fact]
    public void central_side_end_und_central_area()
    {
        Assert.Equal(new CentralSideEndMessage(), P("""{"type":"central-side-end"}"""));
        Assert.Equal(new CentralSideEndMessage(), P("""{"type":"central-side-end","sessionId":"s-1","term":"../x"}"""));   // ohne Felder

        Assert.Equal(["sessions", "files", "artifacts", "tasks"],
            new[] { CentralAreas.Sessions, CentralAreas.Files, CentralAreas.Artifacts, CentralAreas.Tasks });
        Assert.Equal(new CentralAreaMessage("tasks"), P("""{"type":"central-area","area":"tasks"}"""));
        Assert.Equal(new CentralAreaMessage("sessions"), P("""{"type":"central-area","area":"sessions"}"""));
        Assert.Equal(new CentralAreaMessage("files"), P("""{"type":"central-area","area":"files"}"""));
        Assert.Equal(new CentralAreaMessage("artifacts"), P("""{"type":"central-area","area":"artifacts"}"""));
        foreach (var bad in new[] { null, "null", "\"\"", "\"Sessions\"", "\"files \"", "\"dateien\"", "\"Artifacts\"", "\"artefakte\"", "5", "true" })
        {
            var field = bad is null ? "" : ",\"area\":" + bad;
            Assert.Null(P("{\"type\":\"central-area\"" + field + "}"));
        }
    }

    [Fact]
    public void central_select_scope_und_key()
    {
        Assert.Equal(new CentralSelectMessage("all", null), P("""{"type":"central-select","scope":"all"}"""));
        Assert.Equal(new CentralSelectMessage("all", null), P("""{"type":"central-select","scope":"all","key":null}"""));
        Assert.Equal(new CentralSelectMessage("project", @"C:\proj"), P("""{"type":"central-select","scope":"project","key":"C:\\proj"}"""));
        Assert.Equal(new CentralSelectMessage("session", Sid), P("{\"type\":\"central-select\",\"scope\":\"session\",\"key\":\"" + Sid + "\"}"));
        Assert.Equal(new CentralSelectMessage("session", Sid.ToUpperInvariant()),
            P("{\"type\":\"central-select\",\"scope\":\"session\",\"key\":\"" + Sid.ToUpperInvariant() + "\"}"));
        // Zeile eines Cockpits ohne Kennung (CentralSessions.PidKeyPrefix).
        Assert.Equal(new CentralSelectMessage("session", "pid:4711"), P("""{"type":"central-select","scope":"session","key":"pid:4711"}"""));
        Assert.Equal(new CentralSelectMessage("session", "pid:2147483647"), P("""{"type":"central-select","scope":"session","key":"pid:2147483647"}"""));
        // „Nebeneinander“ – wie all ohne key (die Spalten kennt der Host aus CentralFrameBook).
        Assert.Equal(new CentralSelectMessage("side", null), P("""{"type":"central-select","scope":"side"}"""));
        Assert.Equal(new CentralSelectMessage("side", null), P("""{"type":"central-select","scope":"side","key":null}"""));
        Assert.Equal("side", CentralScopes.Side);
        Assert.Equal(["all", "project", "session"], new[] { CentralScopes.All, CentralScopes.Project, CentralScopes.Session });

        string[] bad =
        [
            """{"type":"central-select"}""",
            """{"type":"central-select","scope":"All"}""",
            """{"type":"central-select","scope":"projects","key":"C:\\proj"}""",
            """{"type":"central-select","scope":5}""",
            """{"type":"central-select","scope":null}""",
            // all ohne key, project mit Pfad, session mit Kennung
            """{"type":"central-select","scope":"all","key":"C:\\proj"}""",
            """{"type":"central-select","scope":"all","key":""}""",
            """{"type":"central-select","scope":"side","key":"C:\\proj"}""",
            """{"type":"central-select","scope":"side","key":""}""",
            """{"type":"central-select","scope":"Side"}""",
            """{"type":"central-select","scope":"project"}""",
            """{"type":"central-select","scope":"project","key":null}""",
            """{"type":"central-select","scope":"project","key":""}""",
            """{"type":"central-select","scope":"project","key":5}""",
            """{"type":"central-select","scope":"project","key":"C:\\a\u0000b"}""",
            """{"type":"central-select","scope":"project","key":"\ud800"}""",
            """{"type":"central-select","scope":"session"}""",
            """{"type":"central-select","scope":"session","key":"s-1"}""",
            """{"type":"central-select","scope":"session","key":"C:\\proj"}""",
            """{"type":"central-select","scope":"session","key":"pid:0"}""",
            """{"type":"central-select","scope":"session","key":"pid:04711"}""",
            """{"type":"central-select","scope":"session","key":"pid:"}""",
            """{"type":"central-select","scope":"session","key":"pid:-1"}""",
            """{"type":"central-select","scope":"session","key":"pid:2147483648"}""",
            """{"type":"central-select","scope":"session","key":"PID:4711"}""",
            """{"type":"central-select","scope":"session","key":"pid:4711\n"}""",
            """{"type":"central-select","scope":"session","key":"pid:٤٧"}""",
            "{\"type\":\"central-select\",\"scope\":\"session\",\"key\":\"" + Sid + "\\n\"}",
        ];
        foreach (var json in bad) Assert.Null(P(json));
        // Pfadgrenze wie bei open-file: 32 767 Zeichen.
        Assert.NotNull(P("{\"type\":\"central-select\",\"scope\":\"project\",\"key\":\"C:/" + new string('a', 32_764) + "\"}"));
        Assert.Null(P("{\"type\":\"central-select\",\"scope\":\"project\",\"key\":\"C:/" + new string('a', 32_765) + "\"}"));
    }

    [Fact]
    public void central_front_genau_sessionId_oder_pid()
    {
        Assert.Equal(new CentralFrontMessage(Sid, null), P("{\"type\":\"central-front\",\"sessionId\":\"" + Sid + "\"}"));
        Assert.Equal(new CentralFrontMessage(null, 4711), P("""{"type":"central-front","pid":4711}"""));
        Assert.Equal(new CentralFrontMessage(null, 4711), P("""{"type":"central-front","sessionId":null,"pid":4711}"""));
        Assert.Equal(new CentralFrontMessage(Sid, null), P("{\"type\":\"central-front\",\"sessionId\":\"" + Sid + "\",\"pid\":null}"));
        Assert.Equal(new CentralFrontMessage(null, int.MaxValue), P("""{"type":"central-front","pid":2147483647}"""));
        // hwnd aus der Seite zählt nie (der Host nimmt es aus der Statusdatei und prüft es gegen pid).
        Assert.Equal(new CentralFrontMessage(null, 4711), P("""{"type":"central-front","pid":4711,"hwnd":123}"""));

        foreach (var json in new[]
                 {
                     """{"type":"central-front"}""",
                     """{"type":"central-front","sessionId":null,"pid":null}""",
                     "{\"type\":\"central-front\",\"sessionId\":\"" + Sid + "\",\"pid\":4711}",   // beides: verworfen
                     """{"type":"central-front","sessionId":"s-1"}""",
                     """{"type":"central-front","sessionId":"pid:4711"}""",
                     """{"type":"central-front","sessionId":5}""",
                     """{"type":"central-front","pid":0}""",
                     """{"type":"central-front","pid":-1}""",
                     """{"type":"central-front","pid":"4711"}""",
                     """{"type":"central-front","pid":1.5}""",
                     """{"type":"central-front","pid":2147483648}""",
                     """{"type":"central-front","pid":true}""",
                 })
            Assert.Null(P(json));
    }

    [Fact]
    public void Nachrichten_mit_sessionId()
    {
        foreach (var (type, expected) in new (string, WebMessage)[]
                 {
                     ("central-resume", new CentralResumeMessage(Sid)),
                     ("central-copy-id", new CentralCopyIdMessage(Sid)),
                     ("central-messages", new CentralMessagesRequest(Sid)),
                 })
        {
            Assert.Equal(expected, P("{\"type\":\"" + type + "\",\"sessionId\":\"" + Sid + "\"}"));
            foreach (var bad in new[] { null, "null", "\"\"", "\"s-1\"", "\"pid:4711\"", "5", "\"" + Sid + " \"", "\"" + Sid[..35] + "\"", "\"\\ud800\"" })
            {
                var json = bad is null ? "{\"type\":\"" + type + "\"}" : "{\"type\":\"" + type + "\",\"sessionId\":" + bad + "}";
                Assert.Null(P(json));
            }
        }
    }

    [Fact]
    public void Nachrichten_mit_Ordner()
    {
        foreach (var (type, expected) in new (string, WebMessage)[]
                 {
                     ("central-new", new CentralNewMessage(@"C:\proj")),
                     ("central-continue-last", new CentralContinueLastMessage(@"C:\proj")),
                     ("central-hide", new CentralHideMessage(@"C:\proj")),
                     ("central-unhide", new CentralUnhideMessage(@"C:\proj")),
                     ("central-reveal", new CentralRevealMessage(@"C:\proj")),
                 })
        {
            Assert.Equal(expected, P("{\"type\":\"" + type + "\",\"cwd\":" + APath + "}"));
            // Der Parser prüft nur Form und Länge; ob der Pfad erlaubt ist (lokal, kein UNC), entscheidet der Host danach.
            Assert.NotNull(P("{\"type\":\"" + type + "\",\"cwd\":\"\\\\\\\\server\\\\x\"}"));
            foreach (var bad in new[] { null, "null", "\"\"", "5", "[]", "\"C:\\\\a\\u0000\"", "\"\\ud800\"" })
            {
                var json = bad is null ? "{\"type\":\"" + type + "\"}" : "{\"type\":\"" + type + "\",\"cwd\":" + bad + "}";
                Assert.Null(P(json));
            }
            // path statt cwd zählt nicht.
            Assert.Null(P("{\"type\":\"" + type + "\",\"path\":" + APath + "}"));
        }
    }

    [Fact]
    public void central_attach_Kurzkennung_und_Ordner()
    {
        Assert.Equal(new CentralAttachMessage("ab12cd34", @"C:\proj"), P("{\"type\":\"central-attach\",\"backgroundId\":\"ab12cd34\",\"cwd\":" + APath + "}"));
        foreach (var bad in new[] { null, "null", "\"\"", "\"-ab12\"", "\"ab 12\"", "\"ab;rm\"", "\"" + new string('a', 65) + "\"", "\"ä1\"", "12", "\"ab12\\n\"" })
        {
            var field = bad is null ? "" : ",\"backgroundId\":" + bad;
            Assert.Null(P("{\"type\":\"central-attach\"" + field + ",\"cwd\":" + APath + "}"));
        }
        Assert.Null(P("""{"type":"central-attach","backgroundId":"ab12cd34"}"""));
        Assert.Null(P("""{"type":"central-attach","backgroundId":"ab12cd34","cwd":""}"""));
        Assert.NotNull(P("{\"type\":\"central-attach\",\"backgroundId\":\"" + new string('a', 64) + "\",\"cwd\":" + APath + "}"));
    }

    [Fact]
    public void central_prefs_nur_bekannte_Werte()
    {
        Assert.Equal(new CentralPrefsMessage("time", "7d", true), P("""{"type":"central-prefs","listMode":"time","period":"7d","onlyActive":true}"""));
        foreach (var mode in CockpitConfig.CentralListModeValues)
            foreach (var period in CockpitConfig.CentralPeriodValues)
                Assert.Equal(new CentralPrefsMessage(mode, period, false),
                    P("{\"type\":\"central-prefs\",\"listMode\":\"" + mode + "\",\"period\":\"" + period + "\",\"onlyActive\":false}"));

        foreach (var json in new[]
                 {
                     """{"type":"central-prefs","listMode":"time","period":"7d","onlyActive":true,"artifactsSort":"Name"}""",   // falscher Wert verwirft
                     """{"type":"central-prefs","listMode":"time","period":"7d","onlyActive":true,"artifactsSort":""}""",
                     """{"type":"central-prefs","listMode":"time","period":"7d","onlyActive":true,"artifactsSort":5}""",
                     """{"type":"central-prefs","listMode":"time","period":"7d","onlyActive":true,"artifactsSort":"upgrade"}""",
                     """{"type":"central-prefs","period":"7d","onlyActive":true}""",
                     """{"type":"central-prefs","listMode":"time","onlyActive":true}""",
                     """{"type":"central-prefs","listMode":"time","period":"7d"}""",
                     """{"type":"central-prefs","listMode":"Time","period":"7d","onlyActive":true}""",
                     """{"type":"central-prefs","listMode":"tree","period":"7d","onlyActive":true}""",
                     """{"type":"central-prefs","listMode":"time","period":"14d","onlyActive":true}""",
                     """{"type":"central-prefs","listMode":"time","period":"7D","onlyActive":true}""",
                     """{"type":"central-prefs","listMode":"time","period":"7d","onlyActive":"true"}""",
                     """{"type":"central-prefs","listMode":"time","period":"7d","onlyActive":1}""",
                     """{"type":"central-prefs","listMode":"time","period":"7d","onlyActive":null}""",
                     """{"type":"central-prefs","listMode":null,"period":"7d","onlyActive":true}""",
                 })
            Assert.Null(P(json));
    }

    [Fact]
    public void central_prefs_ohne_artifactsSort_gueltig_mit_falschem_Wert_verworfen()
    {
        // fehlt es (oder null), bleibt der Wert: die Nachricht trägt dann null
        Assert.Equal(new CentralPrefsMessage("time", "7d", true, null), P("""{"type":"central-prefs","listMode":"time","period":"7d","onlyActive":true}"""));
        Assert.Null(((CentralPrefsMessage)P("""{"type":"central-prefs","listMode":"time","period":"7d","onlyActive":true,"artifactsSort":null}""")!).ArtifactsSort);
        foreach (var sort in CockpitConfig.CentralArtifactsSortValues)
            Assert.Equal(new CentralPrefsMessage("project", "all", false, sort),
                P("{\"type\":\"central-prefs\",\"listMode\":\"project\",\"period\":\"all\",\"onlyActive\":false,\"artifactsSort\":\"" + sort + "\"}"));
        // ein falscher Wert verwirft die ganze Nachricht (Fälle in central_prefs_nur_bekannte_Werte)
        Assert.Null(P("""{"type":"central-prefs","listMode":"time","period":"7d","onlyActive":true,"artifactsSort":"zuletzt"}"""));
    }

    [Fact]
    public void central_area_artifacts_gelesen()
    {
        var message = Assert.IsType<CentralAreaMessage>(P("""{"type":"central-area","area":"artifacts"}"""));
        Assert.Equal(CentralAreas.Artifacts, message.Area);
        Assert.Equal("artifacts", CentralAreas.Artifacts);
        Assert.True(CentralMessages.Accepts(message, out _));
    }

    [Fact]
    public void central_area_stats_gelesen()   // kein neuer Typ, nur ein weiterer Wert
    {
        var message = Assert.IsType<CentralAreaMessage>(P("""{"type":"central-area","area":"stats"}"""));
        Assert.Equal(CentralAreas.Stats, message.Area);
        Assert.Equal("stats", CentralAreas.Stats);
        Assert.True(CentralMessages.Accepts(message, out _));
        Assert.Null(P("""{"type":"central-area","area":"statistik"}"""));
    }

    [Fact]
    public void Zentrale_nimmt_archive_search_und_artifact_open_browser_an_aber_nicht_artifact_view_open()
    {
        foreach (var message in new WebMessage[] { new ArchiveSearchRequest("zwei Worte", null, null, null, "20"), new ArtifactOpenBrowserMessage("k1") })
        {
            Assert.True(CentralMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("", reason);
        }
        // artifact-view-open und archive-agent nimmt die Tür an; Zahlen und übrige Archivnachrichten bleiben verworfen
        foreach (var message in new WebMessage[] { new ArtifactViewOpenMessage("k1"), new ArchiveAgentRequest("s/main", null) })
        {
            Assert.True(CentralMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("", reason);
        }
        foreach (var message in new WebMessage[]
                 {
                     new ArchiveCountsRequest(["s/main"], "x"),
                     new ArchiveOpenMessage(),
                 })
        {
            Assert.False(CentralMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("nur im Hauptfenster", reason);
        }
        // Form der Suche aus der Seite: cursor = Zahl der schon gezeigten Sitzungen
        Assert.Equal(new ArchiveSearchRequest("zwei Worte", null, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 23), "20"),
            P("""{"type":"archive-search","query":"zwei Worte","from":"2026-11-01","to":"2026-11-23","cursor":"20"}"""));
    }

    // ---- Host → JS

    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);

    private static CentralSessionRow Row(string id, CentralSource source, string state = CockpitStates.Working) => new(
        id, source, @"C:\proj", "C--proj", "Plan", state, "permission", T0, 4711, 5711, new StatusContext(1000, 200_000),
        "claude-opus-5-5", "high", null, null);

    private static CentralStateView State(IReadOnlyList<CentralRowView> rows) => new(
        "1.1.0", rows,
        [new StartFolderView(@"C:\proj", "proj", "main", T0.AddHours(-1), true)],
        [new PrerequisiteItem("claude", "ok", @"2.1.330 · C:\x\claude.exe", null, null)],
        true,
        new CentralQuotaView(new StatusQuota([new("five_hour", 42, T0.AddHours(3)), new("seven_day", 17, null)], T0), true),
        new CentralReading(1, 3, 40),
        CentralAgentsStates.Failed,
        new CentralSelection(CentralScopes.Project, @"C:\proj", "main"));

    [Fact]
    public void central_state_woertlich()
    {
        var json = HostMessages.CentralState(State([new CentralRowView(Row(Sid, CentralSource.Cockpit, CockpitStates.Waiting), OpenKind.InCockpit)]));
        Assert.Equal(
            """{"type":"central-state","version":"1.1.0","sessions":[{"sessionId":"0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e","source":"cockpit","open":"inCockpit","cwd":"C:\\proj","title":"Plan","state":"waiting","waitingFor":"permission","lastActivity":"2026-11-20T10:00:00.000Z","pid":4711,"context":{"used":1000,"size":200000},"model":"claude-opus-5-5","effort":"high","ultracode":false,"backgroundId":null,"endHint":null,"attached":false,"endedCockpit":false,"frame":"none","front":false,"column":null}],"folders":[{"path":"C:\\proj","name":"proj","branch":"main","lastUsed":"2026-11-20T09:00:00.000Z","exists":true}],"prerequisites":[{"id":"claude","state":"ok","detail":"2.1.330 \u00B7 C:\\x\\claude.exe","hint":null,"link":null}],"canStart":true,"quota":{"windows":[{"name":"five_hour","percent":42,"resetsAt":"2026-11-20T13:00:00.000Z"},{"name":"seven_day","percent":17,"resetsAt":null}],"at":"2026-11-20T10:00:00.000Z","live":true},"reading":{"done":1,"total":3,"percent":40,"paused":false},"agents":"failed","selected":{"scope":"project","key":"C:\\proj","branch":"main"},"frame":null,"hidden":[]}""",
            json);

        // Leere Felder und eine frühere Sitzung ohne Werte: jedes Feld wird geschrieben, ein fehlendes als null.
        var empty = new CentralStateView("1.1.0", [new CentralRowView(new CentralSessionRow("pid:4712", CentralSource.Past, null, null,
            null, CockpitStates.Ended, null, null, null, null, null, null, null, null, "no-conversation"), OpenKind.NotOpen)], [], [], false,
            null, null, CentralAgentsStates.Pending, null);
        Assert.Equal(
            """{"type":"central-state","version":"1.1.0","sessions":[{"sessionId":"pid:4712","source":"past","open":"notOpen","cwd":null,"title":null,"state":"ended","waitingFor":null,"lastActivity":null,"pid":null,"context":null,"model":null,"effort":null,"ultracode":false,"backgroundId":null,"endHint":"no-conversation","attached":false,"endedCockpit":false,"frame":"none","front":false,"column":null}],"folders":[],"prerequisites":[],"canStart":false,"quota":null,"reading":null,"agents":"pending","selected":null,"frame":null,"hidden":[]}""",
            HostMessages.CentralState(empty));

        // Angehängtes Cockpit: attached true, Kurzkennung in backgroundId; die Seite zeigt die Marke
        // „Angehängt“ daran, nie an der Form pid:‹pid›.
        var attached = Row(Sid, CentralSource.Cockpit, CockpitStates.Waiting) with { BackgroundId = "ab12cd34", Attached = true };
        var attachedJson = HostMessages.CentralState(State([new CentralRowView(attached, OpenKind.InCockpit)]));
        Assert.Contains("\"backgroundId\":\"ab12cd34\",\"endHint\":null,\"attached\":true,\"endedCockpit\":false,\"frame\":\"none\"", attachedJson, StringComparison.Ordinal);

        // Beendetes Cockpit: endedCockpit true, Quelle bleibt past.
        var ended = Row(Sid, CentralSource.Past, CockpitStates.Ended) with { EndedCockpit = true };
        Assert.Contains("\"source\":\"past\"", HostMessages.CentralState(State([new CentralRowView(ended, OpenKind.NotOpen)])), StringComparison.Ordinal);
        Assert.Contains("\"attached\":false,\"endedCockpit\":true,\"frame\":\"none\"", HostMessages.CentralState(State([new CentralRowView(ended, OpenKind.NotOpen)])), StringComparison.Ordinal);
    }

    [Fact]
    public void central_state_traegt_die_ausgeblendeten_Projekte()
    {
        var json = HostMessages.CentralState(State([]) with
        {
            Hidden = [new HiddenProject(@"C:\proj", T0), new HiddenProject(@"C:\Größe", T0.AddMilliseconds(5))],
        });
        Assert.EndsWith(""","hidden":[{"path":"C:\\proj","hiddenAt":"2026-11-20T10:00:00.000Z"},{"path":"C:\\Gr\u00F6\u00DFe","hiddenAt":"2026-11-20T10:00:00.005Z"}]}""",
                        json, StringComparison.Ordinal);
    }

    [Fact]
    public void central_state_Quelle_und_offen_als_Text_in_camelCase()
    {
        var expected = new Dictionary<CentralSource, string>
        {
            [CentralSource.Cockpit] = "cockpit", [CentralSource.Terminal] = "terminal", [CentralSource.Background] = "background",
            [CentralSource.Past] = "past",
        };
        var open = new Dictionary<OpenKind, string>
        {
            [OpenKind.NotOpen] = "notOpen", [OpenKind.InCockpit] = "inCockpit", [OpenKind.Elsewhere] = "elsewhere",
            [OpenKind.BackgroundRunning] = "backgroundRunning", [OpenKind.Gone] = "gone",
        };
        Assert.Equal(Enum.GetValues<CentralSource>().Length, expected.Count);
        Assert.Equal(Enum.GetValues<OpenKind>().Length, open.Count);
        foreach (var (source, sourceName) in expected)
        {
            foreach (var (kind, kindName) in open)
            {
                using var doc = JsonDocument.Parse(HostMessages.CentralState(State([new CentralRowView(Row(Sid, source), kind)])));
                var row = doc.RootElement.GetProperty("sessions")[0];
                Assert.Equal(sourceName, row.GetProperty("source").GetString());
                Assert.Equal(kindName, row.GetProperty("open").GetString());
            }
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => HostMessages.CentralState(State([new CentralRowView(Row(Sid, (CentralSource)9), OpenKind.NotOpen)])));
        Assert.Throws<ArgumentOutOfRangeException>(() => HostMessages.CentralState(State([new CentralRowView(Row(Sid, CentralSource.Past), (OpenKind)9)])));
    }

    [Fact]
    public void central_state_Grenzen()
    {
        // Titel aus Claudes Daten über 200 Zeichen gekürzt (wie artifacts-project), Umlaute bleiben.
        var longTitle = new string('t', 250);
        var row = Row(Sid, CentralSource.Cockpit) with { Title = longTitle };
        using (var doc = JsonDocument.Parse(HostMessages.CentralState(State([new CentralRowView(row, OpenKind.InCockpit)]))))
            Assert.Equal(200, doc.RootElement.GetProperty("sessions")[0].GetProperty("title").GetString()!.Length);
        using (var doc = JsonDocument.Parse(HostMessages.CentralState(State([new CentralRowView(row with { Title = "Prüfung „ü“" }, OpenKind.InCockpit)]))))
            Assert.Equal("Prüfung „ü“", doc.RootElement.GetProperty("sessions")[0].GetProperty("title").GetString());

        // Fortschritt: done 0–total, percent 0–100.
        foreach (var (reading, expected) in new (CentralReading, string)[]
                 {
                     (new CentralReading(5, 3, 140), """{"done":3,"total":3,"percent":100,"paused":false}"""),
                     (new CentralReading(-1, -2, -5), """{"done":0,"total":0,"percent":0,"paused":false}"""),
                     (new CentralReading(0, 4, null), """{"done":0,"total":4,"percent":null,"paused":false}"""),
                 })
            Assert.Contains("\"reading\":" + expected + ",", HostMessages.CentralState(State([]) with { Reading = reading }), StringComparison.Ordinal);

        // Bekannte Zustände von claude agents; alles andere ist ein Fehler des Hosts.
        Assert.Equal(["pending", "ok", "failed", "off"],
            new[] { CentralAgentsStates.Pending, CentralAgentsStates.Ok, CentralAgentsStates.Failed, CentralAgentsStates.Off });
        foreach (var agents in new[] { CentralAgentsStates.Pending, CentralAgentsStates.Ok, CentralAgentsStates.Failed, CentralAgentsStates.Off })
            Assert.Contains("\"agents\":\"" + agents + "\"", HostMessages.CentralState(State([]) with { Agents = agents }), StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => HostMessages.CentralState(State([]) with { Agents = "kaputt" }));
        Assert.Throws<ArgumentNullException>(() => HostMessages.CentralState(null!));

        // Zeiten als Text in UTC (IsoTime), unabhängig vom Versatz.
        var local = Row(Sid, CentralSource.Cockpit) with { LastActivity = new DateTimeOffset(2026, 11, 20, 11, 0, 0, TimeSpan.FromHours(1)) };
        Assert.Contains("\"lastActivity\":\"2026-11-20T10:00:00.000Z\"",
            HostMessages.CentralState(State([new CentralRowView(local, OpenKind.InCockpit)])), StringComparison.Ordinal);
    }

    [Fact]
    public void central_messages_woertlich_und_begrenzt()
    {
        IReadOnlyList<CentralMessageItem> items =
        [
            new(CentralMessageRoles.User, T0, "Wie geht es?"),
            new(CentralMessageRoles.Assistant, null, "Gut.\n\n- Punkt"),
        ];
        Assert.Equal(
            """{"type":"central-messages","sessionId":"0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e","items":[{"role":"user","at":"2026-11-20T10:00:00.000Z","text":"Wie geht es?"},{"role":"assistant","at":null,"text":"Gut.\n\n- Punkt"}],"error":null}""",
            HostMessages.CentralMessages(Sid, items, null));
        Assert.Equal(
            """{"type":"central-messages","sessionId":"0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e","items":[],"error":"not-found"}""",
            HostMessages.CentralMessages(Sid, null, CentralMessagesErrors.NotFound));
        Assert.Contains("\"error\":\"failed\"", HostMessages.CentralMessages(Sid, [], CentralMessagesErrors.Failed), StringComparison.Ordinal);

        // Höchstens die letzten 12 Einträge, älteste zuerst.
        var many = Enumerable.Range(1, 20).Select(i => new CentralMessageItem(i % 2 == 1 ? "user" : "assistant", null, "n" + i)).ToList();
        using (var doc = JsonDocument.Parse(HostMessages.CentralMessages(Sid, many, null)))
            Assert.Equal(Enumerable.Range(9, 12).Select(i => "n" + i),
                doc.RootElement.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("text").GetString()));

        // Text höchstens 20 000 Zeichen, Zeilenumbrüche bleiben (Markdown), kein halbes Ersatzzeichenpaar am Schnitt.
        var longText = "a\nb" + new string('x', 30_000);
        using (var doc = JsonDocument.Parse(HostMessages.CentralMessages(Sid, [new("assistant", null, longText)], null)))
        {
            var text = doc.RootElement.GetProperty("items")[0].GetProperty("text").GetString()!;
            Assert.Equal(20_000, text.Length);
            Assert.StartsWith("a\nb", text, StringComparison.Ordinal);
            Assert.EndsWith("…", text, StringComparison.Ordinal);
        }
        var pairAtCut = new string('x', 19_998) + "😀" + "yyy";   // das Paar läge über dem Schnitt
        using (var doc = JsonDocument.Parse(HostMessages.CentralMessages(Sid, [new("assistant", null, pairAtCut)], null)))
        {
            var text = doc.RootElement.GetProperty("items")[0].GetProperty("text").GetString()!;
            Assert.True(text.Length <= 20_000);
            Assert.False(char.IsHighSurrogate(text[^2]), "halbes Paar vor „…“");
        }
        var exact = new string('x', 20_000);
        using (var doc = JsonDocument.Parse(HostMessages.CentralMessages(Sid, [new("user", null, exact)], null)))
            Assert.Equal(exact, doc.RootElement.GetProperty("items")[0].GetProperty("text").GetString());

        // Nur geprüfte Werte: Kennung in GUID-Form, bekannte Rollen und Fehler; alles andere ist ein Fehler des Hosts.
        Assert.Throws<ArgumentException>(() => HostMessages.CentralMessages("pid:4711", [], null));
        Assert.Throws<ArgumentNullException>(() => HostMessages.CentralMessages(null!, [], null));
        Assert.Throws<ArgumentException>(() => HostMessages.CentralMessages(Sid, [new("system", null, "x")], null));
        Assert.Throws<ArgumentException>(() => HostMessages.CentralMessages(Sid, [], "kaputt"));
    }

    [Fact]
    public void config_traegt_central()
    {
        using var standard = JsonDocument.Parse(HostMessages.Config(CockpitConfig.Default));
        var central = standard.RootElement.GetProperty("central");
        Assert.Equal("""{"listMode":"project","period":"30d","onlyActive":false,"agentsPoll":60,"artifactsSort":"recent"}""", central.GetRawText());
        var set = CockpitConfig.Default with { CentralListMode = "time", CentralPeriod = "all", CentralOnlyActive = true, CentralAgentsPoll = 0 };
        Assert.EndsWith(""","central":{"listMode":"time","period":"all","onlyActive":true,"agentsPoll":0,"artifactsSort":"recent"},"guide":{"enabled":true}}""", HostMessages.Config(set));
    }

    [Fact]
    public void central_reading_woertlich_wie_im_ganzen_Stand()
    {
        Assert.Equal("""{"type":"central-reading","reading":{"done":0,"total":1,"percent":40,"paused":false}}""",
                     HostMessages.CentralReadingUpdate(new CentralReading(0, 1, 40)));
        Assert.Equal("""{"type":"central-reading","reading":{"done":1,"total":1,"percent":100,"paused":false}}""",
                     HostMessages.CentralReadingUpdate(new CentralReading(5, 1, 140)));   // geklemmt wie in central-state
        Assert.Equal("""{"type":"central-reading","reading":{"done":0,"total":1,"percent":null,"paused":false}}""",
                     HostMessages.CentralReadingUpdate(new CentralReading(0, 1, null)));
        Assert.Equal("""{"type":"central-reading","reading":null}""", HostMessages.CentralReadingUpdate(null));
    }

    [Fact]
    public void central_state_mit_Rahmen()   // frame, front, column je Zeile, frame im Stand
    {
        const string other = "1a2b3c4d-0000-4000-8000-000000000001";
        var framed = Row(Sid, CentralSource.Cockpit) with { Frame = CockpitFrameStates.Framed };
        var detached = Row(other, CentralSource.Cockpit) with { Frame = CockpitFrameStates.Detached };
        var state = State([new CentralRowView(framed, OpenKind.InCockpit, Front: true, Column: 1),
                           new CentralRowView(detached, OpenKind.InCockpit)])
            with { Frame = new CentralFrameView(2, [Sid]) };
        var json = HostMessages.CentralState(state);
        Assert.Contains("\"attached\":false,\"endedCockpit\":false,\"frame\":\"framed\",\"front\":true,\"column\":1}", json, StringComparison.Ordinal);
        Assert.Contains("\"attached\":false,\"endedCockpit\":false,\"frame\":\"detached\",\"front\":false,\"column\":null}", json, StringComparison.Ordinal);
        Assert.EndsWith(""","selected":{"scope":"project","key":"C:\\proj","branch":"main"},"frame":{"maxColumns":2,"columns":["0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e"]},"hidden":[]}""",
                        json, StringComparison.Ordinal);

        // Nebeneinander mit drei Spalten (Kennungen der Zeilen, auch pid:‹pid›), ein Rahmen ohne Spalten, kein Rahmen.
        Assert.EndsWith(""","frame":{"maxColumns":3,"columns":["0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e","pid:4712","1a2b3c4d-0000-4000-8000-000000000001"]},"hidden":[]}""",
                        HostMessages.CentralState(State([]) with { Frame = new CentralFrameView(3, [Sid, "pid:4712", other]) }), StringComparison.Ordinal);
        Assert.EndsWith(""","frame":{"maxColumns":1,"columns":[]},"hidden":[]}""",
                        HostMessages.CentralState(State([]) with { Frame = new CentralFrameView(1, []) }), StringComparison.Ordinal);
        Assert.EndsWith(""","selected":null,"frame":null,"hidden":[]}""", HostMessages.CentralState(State([]) with { Selected = null }), StringComparison.Ordinal);

        // Die Lage steht wie in der Statusdatei (Unbekanntes als Text), ohne Wert none; Spalten 1 bis 3.
        using (var doc = JsonDocument.Parse(HostMessages.CentralState(State([new CentralRowView(framed with { Frame = "neu" }, OpenKind.InCockpit, Column: 2)]))))
        {
            var row = doc.RootElement.GetProperty("sessions")[0];
            Assert.Equal("neu", row.GetProperty("frame").GetString());
            Assert.Equal(2, row.GetProperty("column").GetInt32());
            Assert.False(row.GetProperty("front").GetBoolean());
        }

        // Fehler des Hosts: Spalte außerhalb 1–3, Höchstzahl außerhalb 1–3, mehr als 3 Spalten, Liste null oder mit leerer Kennung.
        foreach (var column in new[] { -1, 0, 4 })
            Assert.Throws<ArgumentOutOfRangeException>(() => HostMessages.CentralState(State([new CentralRowView(framed, OpenKind.InCockpit, Column: column)])));
        foreach (var max in new[] { 0, 4 })
            Assert.Throws<ArgumentOutOfRangeException>(() => HostMessages.CentralState(State([]) with { Frame = new CentralFrameView(max, []) }));
        Assert.Throws<ArgumentOutOfRangeException>(() => HostMessages.CentralState(State([]) with { Frame = new CentralFrameView(3, [Sid, other, "pid:1", "pid:2"]) }));
        Assert.Throws<ArgumentNullException>(() => HostMessages.CentralState(State([]) with { Frame = new CentralFrameView(2, null!) }));
        Assert.Throws<ArgumentException>(() => HostMessages.CentralState(State([]) with { Frame = new CentralFrameView(2, [Sid, ""]) }));
        Assert.Throws<ArgumentException>(() => HostMessages.CentralState(State([]) with { Frame = new CentralFrameView(2, [null!]) }));
    }

    [Fact]
    public void frame_state_an_die_Hauptseite()
    {
        Assert.Equal("""{"type":"frame-state","frame":"none","central":false}""", HostMessages.FrameState(CockpitFrameStates.None, false));
        Assert.Equal("""{"type":"frame-state","frame":"none","central":true}""", HostMessages.FrameState(CockpitFrameStates.None, true));
        Assert.Equal("""{"type":"frame-state","frame":"framed","central":true}""", HostMessages.FrameState(CockpitFrameStates.Framed, true));
        Assert.Equal("""{"type":"frame-state","frame":"detached","central":false}""", HostMessages.FrameState(CockpitFrameStates.Detached, false));
        // Nur die drei Werte des Hosts; alles andere ist ein Fehler des Hosts.
        foreach (var bad in new[] { "", "Framed", "framed ", "neu" })
            Assert.Throws<ArgumentException>(() => HostMessages.FrameState(bad, true));
        Assert.Throws<ArgumentNullException>(() => HostMessages.FrameState(null!, true));
    }


    [Fact]
    public void Hosttext_Ordner_unbekannt_gleich_dem_Kasten_der_Seite()
    {
        string Page(string file)
        {
            var js = File.ReadAllText(Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App", "wwwroot", "js", "texts", file));
            var m = Regex.Match(js, @"noFolderText: '([^']*)'\s*\+\s*'([^']*)',");
            Assert.True(m.Success, "noFolderText nicht in der erwarteten Form in " + file);
            return m.Groups[1].Value + m.Groups[2].Value;
        }
        Assert.Equal(HostTexts.CentralSessionNoFolder, Page("central-detail.de.js"));
        using var _ = UiText.Use(UiLanguage.En);
        Assert.Equal(HostTexts.CentralSessionNoFolder, Page("central-detail.en.js"));
    }
}
