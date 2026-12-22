// MainTranscriptTests.cs
// Stand: 2026-12-22
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Tests;

public sealed class MainTranscriptTests : IDisposable
{
    private readonly TempDir _tmp = new();
    public void Dispose() => _tmp.Dispose();

    private static IReadOnlyList<MainSignal> Parse(string raw) => MainTranscriptMonitor.ParseLine(raw);

    /// <summary>Ohne <see cref="UsageSignal"/> (jede Antwort der Hilfen trägt eines; die älteren Tests prüfen andere Signale).</summary>
    private static IReadOnlyList<MainSignal> NoUsage(IEnumerable<MainSignal> signals) => signals.Where(s => s is not UsageSignal).ToList();

    /// <summary>Eine Zeile <c>type</c> user mit genau einem <c>tool_result</c> und frei wählbaren Feldern oben.</summary>
    private static string Result(string toolUseId, object content, bool isError, Dictionary<string, object>? top = null)
    {
        var line = new Dictionary<string, object>
        {
            ["type"] = "user",
            ["message"] = new
            {
                role = "user",
                content = new object[] { new { type = "tool_result", tool_use_id = toolUseId, content, is_error = isError } },
            },
        };
        foreach (var (k, v) in top ?? []) line[k] = v;
        return JsonSerializer.Serialize(line);
    }

    // --- ParseLine ---

    [Fact]
    public void Fixture_liefert_die_Signale_in_Reihenfolge()
    {
        var signals = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "main-transcript-signals.jsonl"))
            .SelectMany(MainTranscriptMonitor.ParseLine).Where(s => s is not UsageSignal).ToList();
        MainSignal[] expected =
        [
            new ModelSignal("claude-fable-5-1"),                         // Antwort mit effort/perTurnEffort oben
            new EffortSignal("high"),
            new ToolUseSignal("toolu_01", "Bash", "echo probe > a.txt"),
            new ToolResultSignal("toolu_01", true, true, false),
            new InterruptSignal(true),
                                                                         // api-request-blob ergibt nichts
            new InterruptSignal(false),
                                                                         // <command-name>/effort ergibt nichts
            new EffortSignal("high"), new LocalCommandSignal(),          // Set effort level to high …
            new ModelSwitchSignal("Fable 5.1"), new LocalCommandSignal(), // Set model to `Fable 5.1` …
            new LocalCommandSignal(),                                    // system local_command
            new ToolResultSignal("toolu_02", true, true, false),         // permissionDecision reject, „Permission … denied.“
            new ToolResultSignal("toolu_03", false, false, false),       // permissionDecision accept
        ];
        Assert.Equal(expected, signals);
    }

    [Theory]
    [InlineData("{\"type\":\"user\",\"message\":")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("\"[Request interrupted by user]\"")]
    [InlineData("{\"type\":\"user\"}")]
    [InlineData("{\"type\":\"user\",\"message\":\"[Request interrupted by user]\"}")]
    [InlineData("{\"type\":\"assistant\",\"message\":{\"model\":5,\"content\":{\"type\":\"tool_use\"}}}")]
    [InlineData("{\"type\":\"user\",\"message\":{\"content\":[{\"type\":\"tool_result\",\"content\":\"x\"}]}}")] // ohne tool_use_id
    public void Kaputte_und_halbe_Zeilen_ergeben_nichts(string raw)
    {
        Assert.Empty(Parse(raw));
    }

    [Fact]
    public void Einsames_Ersatzzeichen_wirft_nicht()
    {
        // roh im Text (kein gültiges JSON aus einem .NET-String) und als Escape (der Leser ersetzt es)
        Assert.Empty(Parse("{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":\"[Request interrupted by user]\uD800\"}}"));
        Assert.Equal([new InterruptSignal(false)],
            Parse("{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":\"[Request interrupted by user]\\ud800\"}}"));
    }

    [Fact]
    public void Nur_user_assistant_und_system()
    {
        foreach (var type in new[] { "api-request-blob", "attachment", "progress", "queue-operation", "summary" })
        {
            var line = $"{{\"type\":\"{type}\",\"message\":{{\"role\":\"user\",\"model\":\"claude-opus-5-5\",\"content\":[{{\"type\":\"text\",\"text\":\"[Request interrupted by user]\"}}]}}}}";
            Assert.Empty(Parse(line));
        }
        // system nur mit subtype local_command
        Assert.Empty(Parse("{\"type\":\"system\",\"subtype\":\"informational\",\"content\":\"<local-command-stdout>x</local-command-stdout>\"}"));
    }

    [Fact]
    public void Abgelehnt_auch_ohne_toolDenialKind()
    {
        // nur toolUseResult „User rejected tool use“
        Assert.Equal([new ToolResultSignal("toolu_1", true, true, false)],
            Parse(Result("toolu_1", "Abgelehnt.", true, new() { ["toolUseResult"] = "User rejected tool use" })));
        // nur der feste Text bzw. der zweite feste Text
        Assert.Equal([new ToolResultSignal("toolu_2", true, true, false)],
            Parse(Result("toolu_2", "The user doesn't want to proceed with this tool use.", true)));
        Assert.Equal([new ToolResultSignal("toolu_3", true, true, false)],
            Parse(Result("toolu_3", "Permission for this tool use was denied.", true)));
        // nur toolDenialKind, auch eine Ablehnung durch eine Regel
        Assert.Equal([new ToolResultSignal("toolu_4", true, true, false)],
            Parse(Result("toolu_4", "Abgelehnt.", true, new() { ["toolDenialKind"] = "permission-rule" })));
        // gewöhnlicher Fehler
        Assert.Equal([new ToolResultSignal("toolu_5", true, false, false)], Parse(Result("toolu_5", "Exit code 1", true)));
        // der feste Text in einer erfolgreichen Ausgabe ist keine Ablehnung
        Assert.Equal([new ToolResultSignal("toolu_6", false, false, false)],
            Parse(Result("toolu_6", "The user doesn't want to proceed with this tool use.", false)));
        // Text als Liste von Blöcken
        Assert.Equal([new ToolResultSignal("toolu_7", true, true, false)],
            Parse(Result("toolu_7", new object[] { new { type = "text", text = "Permission for this tool use was denied." } }, true)));
    }

    [Fact]
    public void permissionDecision_entscheidet_vor_dem_Text()
    {
        // reject – auch ohne festen Text und auch von einer Regel (source config)
        Assert.Equal([new ToolResultSignal("toolu_1", true, true, false)],
            Parse(Result("toolu_1", "Blocked.", true,
                new() { ["permissionDecision"] = new { decision = "reject", source = "config", reasonType = "safetyCheck" } })));
        // accept – dann zählen weder der feste Text noch toolUseResult
        Assert.Equal([new ToolResultSignal("toolu_2", true, false, false)],
            Parse(Result("toolu_2", T.RejectedText, true, new()
            {
                ["permissionDecision"] = new { decision = "accept", source = "user_temporary" },
                ["toolUseResult"] = "User rejected tool use",
            })));
        // permissionDecision ohne Text in decision → wie fehlend
        Assert.Equal([new ToolResultSignal("toolu_3", true, true, false)],
            Parse(Result("toolu_3", T.RejectedText, true, new() { ["permissionDecision"] = new { decision = 1 } })));
    }

    [Fact]
    public void Felder_der_Zeile_gelten_nur_bei_genau_einem_tool_result()
    {
        var line = JsonSerializer.Serialize(new
        {
            type = "user",
            message = new
            {
                role = "user",
                content = new object[]
                {
                    new { type = "tool_result", tool_use_id = "toolu_a", content = "Fehler A", is_error = true },
                    new { type = "tool_result", tool_use_id = "toolu_b", content = T.RejectedText, is_error = true },
                },
            },
            toolUseResult = "User rejected tool use",
            toolDenialKind = "user-rejected",
            permissionDecision = new { decision = "reject", source = "user_reject" },
        });
        Assert.Equal(
            [new ToolResultSignal("toolu_a", true, false, false), new ToolResultSignal("toolu_b", true, true, false)],
            Parse(line));
    }

    [Fact]
    public void Unterbrochenes_tool_result()
    {
        // Annahme: is_error true, Inhalt „[Request interrupted by user …“
        Assert.Equal([new ToolResultSignal("toolu_1", true, false, true)],
            Parse(Result("toolu_1", "[Request interrupted by user for tool use]", true)));
        Assert.Equal([new ToolResultSignal("toolu_2", true, false, true)],
            Parse(Result("toolu_2", new object[] { new { type = "text", text = "[Request interrupted by user]" } }, true)));
        // ohne is_error ist es Ausgabe des Werkzeugs, kein Abbruch
        Assert.Equal([new ToolResultSignal("toolu_3", false, false, false)],
            Parse(Result("toolu_3", "[Request interrupted by user]", false)));
    }

    [Fact]
    public void Abbruchzeilen_als_Text_oder_Liste()
    {
        Assert.Equal([new InterruptSignal(false)], Parse(T.UserText("[Request interrupted by user]")));
        Assert.Equal([new InterruptSignal(true)], Parse(T.UserText("[Request interrupted by user for tool use]")));
        Assert.Equal([new InterruptSignal(true)], Parse(T.Interrupt(forToolUse: true)));
        Assert.Equal([new InterruptSignal(false)], Parse(T.Interrupt(forToolUse: false)));
        // nur am Anfang
        Assert.Empty(Parse(T.UserText("Bitte nicht: [Request interrupted by user]")));
        // Abbruch nur aus user-Zeilen
        Assert.Empty(NoUsage(Parse(T.AssistantText("m1", "[Request interrupted by user]").Replace("\"model\":\"claude-test-model-20260101\",", ""))));
    }

    [Fact]
    public void Lokale_Befehle_mit_Effort_und_Modell()
    {
        Assert.Equal([new EffortSignal("xhigh"), new LocalCommandSignal()],
            Parse(T.LocalCommand("Set effort level to xhigh (this session only): Deeper reasoning")));
        Assert.Equal([new EffortSignal("max"), new LocalCommandSignal()], Parse(T.LocalCommand("Set effort level to max")));
        Assert.Equal([new ModelSwitchSignal("Sonnet 5.5"), new LocalCommandSignal()],
            Parse(T.LocalCommand("Set model to `Sonnet 5.5` for this session only")));
        // unbekannte Stufe, andere Ausgabe, Wort nicht am Anfang
        Assert.Equal([new LocalCommandSignal()], Parse(T.LocalCommand("Set effort level to turbo (this session only)")));
        Assert.Equal([new LocalCommandSignal()], Parse(T.LocalCommand("Set effort level to highest")));
        Assert.Equal([new LocalCommandSignal()], Parse(T.LocalCommand("Hinweis: Set model to `Fable 5.1`")));
        Assert.Equal([new LocalCommandSignal()], Parse(T.LocalCommand("Session renamed to: test")));
        // ein Prompt, der das Tag nur erwähnt, ist keine Befehlsausgabe
        Assert.Empty(Parse(T.UserText("Was bedeutet <local-command-stdout>Set effort level to high</local-command-stdout>?")));
        // system nur mit Text-content
        Assert.Empty(Parse("{\"type\":\"system\",\"subtype\":\"local_command\",\"content\":{\"text\":\"<local-command-stdout>x</local-command-stdout>\"}}"));
    }

    [Fact]
    public void Ultracode_aus_der_Befehlsausgabe()
    {
        Assert.Equal([new UltracodeSignal(true), new LocalCommandSignal()],
            Parse(T.LocalCommand("Ultracode on (this session only): dynamic workflows on every task. Effort stays xhigh.")));
        Assert.Equal([new UltracodeSignal(false), new LocalCommandSignal()], Parse(T.LocalCommand("Ultracode off. Effort stays medium.")));
        // aus dem Regler: Stufe und Ultracode in einer Ausgabe
        Assert.Equal([new EffortSignal("xhigh"), new UltracodeSignal(true), new LocalCommandSignal()],
            Parse(T.LocalCommand("Set effort level to xhigh (saved as your default for new sessions): Deeper reasoning than high · Ultracode on")));
        // Annahme, nicht gemessen: Zusatz der Ausgabe von /model
        Assert.Equal([new ModelSwitchSignal("Sonnet 4.6"), new UltracodeSignal(false), new LocalCommandSignal()],
            Parse(T.LocalCommand("Set model to `Sonnet 4.6` for this session only · Ultracode off for this model")));
        // eine Stufenwahl ohne Zusatz lässt Ultracode, wie es ist
        Assert.Equal([new EffortSignal("high"), new LocalCommandSignal()],
            Parse(T.LocalCommand("Set effort level to high (this session only): Comprehensive implementation")));
        // system-Zeile (claude -p)
        Assert.Equal([new UltracodeSignal(true), new LocalCommandSignal()],
            Parse("{\"type\":\"system\",\"subtype\":\"local_command\",\"content\":\"<local-command-stdout>Ultracode on (this session only)</local-command-stdout>\"}"));
        // andere Ausgaben und Prompts, die das Wort nur nennen
        Assert.Equal([new LocalCommandSignal()], Parse(T.LocalCommand("Session renamed to: Plan · Ultracode on")));
        Assert.Equal([new LocalCommandSignal()], Parse(T.LocalCommand("Ultracode only works with workflows")));
        Assert.Empty(Parse(T.UserText("Ultracode on")));
    }

    [Fact]   // Anhänge mit dem nächsten Prompt; das Stichwort im Prompt gilt nur für einen Zug und zählt nicht
    public void Ultracode_aus_dem_Anhang()
    {
        Assert.Equal([new UltracodeSignal(true)], Parse(T.Attachment("ultra_effort_enter", "full")));
        Assert.Equal([new UltracodeSignal(true)], Parse(T.Attachment("ultra_effort_enter", "carried")));
        Assert.Equal([new UltracodeSignal(false)], Parse(T.Attachment("ultra_effort_exit")));
        Assert.Empty(Parse(T.Attachment("workflow_keyword_request")));
        Assert.Empty(Parse(T.Attachment("ultra_effort_enter", "full", isSidechain: true)));
        Assert.Empty(Parse("{\"type\":\"attachment\",\"attachment\":\"ultra_effort_enter\"}"));
        Assert.Empty(Parse("{\"type\":\"attachment\"}"));
    }

    [Fact]
    public void Effort_der_Antwort_nur_mit_bekannter_Stufe()
    {
        Assert.Equal([new ModelSignal(T.DefaultModel), new EffortSignal("medium")],
            NoUsage(Parse(T.AssistantText("m1", "Hallo", effort: "medium"))));
        Assert.Equal([new ModelSignal(T.DefaultModel)], NoUsage(Parse(T.AssistantText("m1", "Hallo", effort: "turbo"))));
        Assert.Equal([new ModelSignal(T.DefaultModel)], NoUsage(Parse(T.AssistantText("m1", "Hallo", effort: "HIGH"))));
        var objectEffort = T.AssistantText("m1", "Hallo").Replace("{\"type\":\"assistant\",", "{\"type\":\"assistant\",\"effort\":{\"level\":\"high\"},");
        Assert.Equal([new ModelSignal(T.DefaultModel)], NoUsage(Parse(objectEffort)));
    }

    [Fact]
    public void Test_Helfer_ergeben_die_Signale_der_echten_Formen()
    {
        Assert.Equal([new ToolResultSignal("toolu_9", true, true, false)], Parse(T.Rejected("toolu_9")));
        Assert.Equal([new ModelSignal("claude-fable-5-1"), new EffortSignal("xhigh")],
            NoUsage(Parse(T.AssistantText("m1", "Hallo", model: "claude-fable-5-1", effort: "xhigh"))));
        Assert.Equal([new ModelSignal(T.DefaultModel), new EffortSignal("low"), new ToolUseSignal("toolu_5", "Bash", "ls")],
            NoUsage(Parse(T.AssistantTool("m2", "toolu_5", "Bash", new { command = "ls", description = "Liste" }, effort: "low"))));
        Assert.Equal([new ModelSignal(T.DefaultModel)], NoUsage(Parse(T.AssistantText("m3", "Hallo"))));
        Assert.Equal([new ToolResultSignal("toolu_6", false, false, false)], Parse(T.ToolResult("toolu_6", "ok")));
    }

    [Fact]
    public void Modell_ohne_künstliche_Werte_und_ToolUse_mit_Kurzform()
    {
        var line = JsonSerializer.Serialize(new
        {
            type = "assistant",
            message = new
            {
                model = "<synthetic>",
                content = new object[]
                {
                    new { type = "text", text = "Erst lesen." },
                    new { type = "tool_use", id = "toolu_r", name = "Read", input = new { file_path = @"C:\p\a.cs" } },
                    new { type = "tool_use", id = "toolu_q", name = "AskUserQuestion", input = AskInput() },
                    new { type = "tool_use", id = "", name = "Bash", input = new { command = "ohne Kennung" } },
                },
            },
        });
        Assert.Equal(
            [new ToolUseSignal("toolu_r", "Read", @"C:\p\a.cs", @"C:\p\a.cs", null), new ToolUseSignal("toolu_q", "AskUserQuestion", "Welche Variante?")],
            Parse(line));
    }

    [Fact]
    public void ToolUseSignal_mit_Pfad_und_offset_nur_bei_Read()   // gelesene Dateien der Hauptsitzung
    {
        static ToolUseSignal Signal(string name, object input) =>
            Assert.IsType<ToolUseSignal>(Assert.Single(Parse(T.AssistantTool("m1", "toolu_1", name, input)), s => s is ToolUseSignal));

        var read = Signal("Read", new { file_path = @"C:\p\a.cs", offset = 7, limit = 20 });
        Assert.Equal((@"C:\p\a.cs", (int?)7), (read.FilePath, read.Offset));
        var text = Signal("Read", new { file_path = @"C:\p\a.cs", offset = "7" });   // offset nur als JSON-Zahl
        Assert.Equal((@"C:\p\a.cs", (int?)null), (text.FilePath, text.Offset));
        Assert.Null(Signal("Read", new { file_path = 5 }).FilePath);   // Pfad nur als Text
        Assert.Null(Signal("Read", new { file_path = "" }).FilePath);
        var bash = Signal("Bash", new { command = "ls", offset = 7 });
        Assert.Equal(((string?)null, (int?)null), (bash.FilePath, bash.Offset));
        var edit = Signal("Edit", new { file_path = @"C:\p\a.cs", old_string = "a", new_string = "b" });
        Assert.Equal(((string?)null, (int?)null), (edit.FilePath, edit.Offset));
    }

    // --- Monitor ---

    [Fact]
    public void Vorhandene_Datei_ab_dem_Ende()
    {
        var path = _tmp.Combine("projects", "demo", "sess-1.jsonl");
        T.Append(path, T.AssistantText("m1", "Alt", model: "claude-opus-4-8"), T.Interrupt(forToolUse: false));

        using var fromEnd = new MainTranscriptMonitor(path, startAtEnd: true);
        using var fromStart = new MainTranscriptMonitor(path, startAtEnd: false);
        Assert.Equal(path, fromEnd.Path);
        // die dritte Zeile kommt nach der Anlage, aber vor dem ersten Read: die Länge gilt ab dem Konstruktor
        T.Append(path, T.LocalCommand("Set effort level to max (this session only)"));

        var now = DateTimeOffset.Now;
        Assert.Equal([new EffortSignal("max"), new LocalCommandSignal()], NoUsage(fromEnd.Read(now)));
        Assert.Equal(
            [new ModelSignal("claude-opus-4-8"), new InterruptSignal(false), new EffortSignal("max"), new LocalCommandSignal()],
            NoUsage(fromStart.Read(now)));
        Assert.Empty(fromEnd.Read(now));
        Assert.Empty(fromStart.Read(now));

        T.Append(path, T.Interrupt(forToolUse: true));
        Assert.Equal([new InterruptSignal(true)], fromEnd.Read(now));
    }

    [Fact]
    public void Fehlende_Datei_wird_ab_Anfang_gelesen()
    {
        var path = _tmp.Combine("projects", "demo", "neu.jsonl");
        using var monitor = new MainTranscriptMonitor(path, startAtEnd: true);   // Datei fehlt noch → Länge 0
        Assert.Empty(monitor.Read(DateTimeOffset.Now));
        T.Append(path, T.AssistantText("m1", "Hallo", model: "claude-fable-5-1"), T.Interrupt(forToolUse: false));
        Assert.Equal([new ModelSignal("claude-fable-5-1"), new InterruptSignal(false)], NoUsage(monitor.Read(DateTimeOffset.Now)));
    }

    [Fact]
    public void Halbe_Zeile_am_Anfang_und_am_Ende()
    {
        var path = _tmp.Combine("halb.jsonl");
        var first = T.AssistantText("m1", "Alt", model: "claude-opus-4-8");
        File.WriteAllText(path, first[..20], new UTF8Encoding(false));            // Claude schreibt gerade die erste Zeile
        using var monitor = new MainTranscriptMonitor(path, startAtEnd: true);
        File.AppendAllText(path, first[20..] + "\n" + T.Interrupt(forToolUse: true)[..15], new UTF8Encoding(false));
        Assert.Empty(monitor.Read(DateTimeOffset.Now));                           // Rest der ersten Zeile: kaputt; zweite: halb
        File.AppendAllText(path, T.Interrupt(forToolUse: true)[15..] + "\n", new UTF8Encoding(false));
        Assert.Equal([new InterruptSignal(true)], monitor.Read(DateTimeOffset.Now));
    }

    // --- AttentionText ---

    private static object AskInput() => new
    {
        questions = new object[]
        {
            new
            {
                question = "Welche Variante?",
                header = "Wahl",
                options = new object[] { new { label = "A", description = "Erste" }, new { label = "B", description = "Zweite" } },
                multiSelect = false,
            },
        },
    };

    private static string Summary(string? tool, object? input) =>
        AttentionText.Summary(tool, input is null ? null : JsonSerializer.SerializeToElement(input));

    [Fact]
    public void AttentionText_Befehl_und_Pfade()
    {
        Assert.Equal("git status", Summary("Bash", new { command = "git status\ngit log", description = "Stand ansehen" }));
        Assert.Equal("Get-ChildItem", Summary("PowerShell", new { description = "Liste", command = "\n  Get-ChildItem \nGet-Date" }));
        Assert.Equal(@"C:\p\a.cs", Summary("Edit", new { file_path = @"C:\p\a.cs", old_string = "a", new_string = "b" }));
        Assert.Equal(@"C:\p\b.cs", Summary("Write", new { content = "x", file_path = @"C:\p\b.cs" }));
        Assert.Equal(@"C:\p\c.cs", Summary("Read", new { file_path = @"C:\p\c.cs", limit = 10 }));
        Assert.Equal(@"C:\p\n.ipynb", Summary("NotebookEdit", new { new_source = "x", notebook_path = @"C:\p\n.ipynb" }));
    }

    [Fact]
    public void AttentionText_Frage_und_erster_Parameter()
    {
        Assert.Equal("Welche Variante?", Summary("AskUserQuestion", AskInput()));
        Assert.Equal("https://example.org/x", Summary("WebFetch", new { url = "https://example.org/x", prompt = "Fasse zusammen." }));
        Assert.Equal("{\"a\":1,\"b\":true}", Summary("mcp__demo__run", new { opts = new { a = 1, b = true }, name = "x" }));
        Assert.Equal("5", Summary("Unbekannt", new { count = 5 }));
        Assert.Equal("eins zwei", Summary("Unbekannt", new { text = "eins\n\tzwei" }));                   // eine Zeile
        // fehlt der besondere Schlüssel, gilt der erste Parameter
        Assert.Equal("ohne Befehl", Summary("Bash", new { description = "ohne Befehl" }));
    }

    [Fact]
    public void AttentionText_kürzt_auf_120_Zeichen()
    {
        Assert.Equal(AttentionText.MaxChars, 120);
        var s = Summary("Bash", new { command = new string('x', 200) });
        Assert.Equal(new string('x', 119) + "…", s);
        Assert.Equal(new string('y', 120), Summary("Bash", new { command = new string('y', 120) }));
        // nie mitten in einem Ersatzpaar
        var pair = Summary("Bash", new { command = new string('x', 118) + "😀" + new string('x', 50) });
        Assert.Equal(new string('x', 118) + "…", pair);
    }

    [Fact]
    public void AttentionText_ohne_Eingabe()
    {
        Assert.Equal("", AttentionText.Summary("Bash", null));
        Assert.Equal("", AttentionText.Summary(null, null));
        Assert.Equal("", Summary("Bash", new { }));
        Assert.Equal("", AttentionText.Summary("Bash", JsonSerializer.SerializeToElement<object?>(null)));
        Assert.Equal("[1,2]", AttentionText.Summary("Bash", JsonSerializer.SerializeToElement(new[] { 1, 2 })));
    }

    // --- UsageSignal und ContextReportSignal ---

    [Fact]
    public void Antwort_liefert_UsageSignal()
    {
        var line = JsonSerializer.Serialize(new
        {
            type = "assistant",
            message = new
            {
                id = "msg_1", model = "claude-haiku-5-5", content = Array.Empty<object>(),
                usage = new { input_tokens = 3, cache_read_input_tokens = 40000, cache_creation_input_tokens = 500, output_tokens = 77 },
            },
        });
        var usage = Assert.Single(Parse(line).OfType<UsageSignal>());
        Assert.Equal("msg_1", usage.MessageId);
        Assert.Equal("claude-haiku-5-5", usage.Model);
        Assert.Equal(new ClaudeCockpit.Core.Transcripts.Usage(3, 40000, 500, 77), usage.Usage);
    }

    [Fact]
    public void Sidechain_liefert_kein_UsageSignal()
    {
        var line = JsonSerializer.Serialize(new
        {
            type = "assistant", isSidechain = true,
            message = new { id = "msg_2", model = "m", content = Array.Empty<object>(), usage = new { input_tokens = 1, output_tokens = 2 } },
        });
        Assert.Empty(Parse(line).OfType<UsageSignal>());
    }

    [Fact]
    public void Antwort_ohne_usage_liefert_kein_UsageSignal()
    {
        var line = JsonSerializer.Serialize(new { type = "assistant", message = new { id = "m", model = "x", content = Array.Empty<object>() } });
        Assert.Empty(Parse(line).OfType<UsageSignal>());
    }

    [Fact]
    public void Kuenstliche_Antwort_liefert_kein_UsageSignal()
    {
        // <synthetic> trägt usage 0 und würde den Kontext auf null setzen.
        var line = JsonSerializer.Serialize(new
        {
            type = "assistant",
            message = new { id = "msg_s", model = "<synthetic>", content = Array.Empty<object>(), usage = new { input_tokens = 0, output_tokens = 0 } },
        });
        Assert.Empty(Parse(line).OfType<UsageSignal>());
    }

    private static string MetaLine(string text, bool? isMeta) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["type"] = "user", ["timestamp"] = "2026-11-10T11:51:22.000Z",
        ["isMeta"] = isMeta,
        ["message"] = new { role = "user", content = text },
    });

    [Fact]
    public void isMeta_Context_Usage_liefert_ContextReportSignal()
    {
        var signal = Assert.Single(Parse(MetaLine("## Context Usage\n\n**Model:** m", true)).OfType<ContextReportSignal>());
        Assert.StartsWith("## Context Usage", signal.Markdown);
        Assert.Equal(DateTimeOffset.Parse("2026-11-10T11:51:22Z"), signal.At);
    }

    [Fact]
    public void Nutzertext_ohne_isMeta_ist_kein_Bericht()
    {
        Assert.Empty(Parse(MetaLine("## Context Usage\n\nx", false)).OfType<ContextReportSignal>());
        Assert.Empty(Parse(MetaLine("## Context Usage\n\nx", null)).OfType<ContextReportSignal>());
        Assert.Empty(Parse(MetaLine("etwas anderes", true)).OfType<ContextReportSignal>());
    }

    // --- Titel ---

    private static string TitleLine(string type, string field, object? value) =>
        JsonSerializer.Serialize(new Dictionary<string, object?> { ["type"] = type, [field] = value, ["sessionId"] = "sess-1" });

    [Fact]
    public void Titelzeilen_liefern_TitleSignal()
    {
        Assert.Equal([new TitleSignal("Claudes Titel", Custom: false)], Parse(TitleLine("ai-title", "aiTitle", "Claudes Titel")));
        Assert.Equal([new TitleSignal("Mein Titel", Custom: true)], Parse(TitleLine("custom-title", "customTitle", "Mein Titel")));
        // Ohne Text, mit leerem Text, mit Zahl oder mit dem Feld der anderen Art: nichts.
        Assert.Empty(Parse(TitleLine("ai-title", "aiTitle", null)));
        Assert.Empty(Parse(TitleLine("ai-title", "aiTitle", "   ")));
        Assert.Empty(Parse(TitleLine("custom-title", "customTitle", 42)));
        Assert.Empty(Parse(TitleLine("ai-title", "customTitle", "falsches Feld")));
        Assert.Empty(Parse(TitleLine("custom-title", "aiTitle", "falsches Feld")));
        // Zeilen eines Subagenten zählen nie (wie alle Signale).
        Assert.Empty(Parse("{\"type\":\"ai-title\",\"aiTitle\":\"Agent\",\"isSidechain\":true}"));
    }

    [Fact]
    public void Titel_in_Reihenfolge_und_nicht_aus_Zeilen_vor_dem_Start()
    {
        var path = _tmp.Combine("projects", "demo", "sess-titel.jsonl");
        T.Append(path, TitleLine("custom-title", "customTitle", "Alter eigener Titel"), TitleLine("ai-title", "aiTitle", "Alter Titel"));

        using var monitor = new MainTranscriptMonitor(path, startAtEnd: true);   // fortgesetzte Sitzung: ab dem Ende
        Assert.Empty(monitor.Read(DateTimeOffset.Now));

        T.Append(path, TitleLine("ai-title", "aiTitle", "Neu 1"), T.UserText("Weiter"), TitleLine("custom-title", "customTitle", "Eigen"),
                 TitleLine("ai-title", "aiTitle", "Neu 2"));
        Assert.Equal([new TitleSignal("Neu 1", false), new TitleSignal("Eigen", true), new TitleSignal("Neu 2", false)],
                     monitor.Read(DateTimeOffset.Now).OfType<TitleSignal>());
    }

    [Fact]
    public void Nachricht_eines_Teammates_im_Hauptprotokoll_liefert_TeammateMessageSignal()
    {
        const string idle = "Another Claude session sent a message: <teammate-message teammate_id=\"alpha\" color=\"blue\">" +
                            "{\"type\":\"idle_notification\",\"from\":\"alpha\"}</teammate-message>";
        Assert.Equal([new TeammateMessageSignal()], Parse(T.UserText(idle)));
        const string two = "<teammate-message teammate_id=\"alpha\">eins</teammate-message>\n<teammate-message teammate_id=\"beta\">zwei</teammate-message>";
        Assert.Equal([new TeammateMessageSignal()], Parse(T.UserText(two)));                      // je Zeile einmal
        var blocks = JsonSerializer.Serialize(new
        {
            type = "user",
            message = new { role = "user", content = new object[] { new { type = "text", text = idle }, new { type = "text", text = "noch einer" } } },
        });
        Assert.Equal([new TeammateMessageSignal()], Parse(blocks));                                // Textblöcke
        Assert.Empty(Parse(T.UserText("Bitte lies die Datei.")));                                  // gewöhnlicher Prompt
        Assert.Empty(Parse(T.UserText("Another Claude session")));                                 // nur der Anfang des Satzes
        Assert.Empty(Parse(JsonSerializer.Serialize(new
        {
            type = "user", isSidechain = true, message = new { role = "user", content = idle },
        })));                                                                                       // Protokoll eines Subagenten
    }

    // die Meldung <task-notification> eines Hintergrund-Agenten im Hauptprotokoll ist Arbeit der
    // Hauptsitzung.
    [Fact]
    public void Meldung_task_notification_im_Hauptprotokoll_liefert_TaskNotificationSignal()
    {
        var notification = T.TaskNotification("a1", result: "fertig");
        Assert.Equal([new TaskNotificationSignal()], Parse(T.UserText(notification)));
        var blocks = JsonSerializer.Serialize(new
        {
            type = "user",
            message = new { role = "user", content = new object[] { new { type = "text", text = notification }, new { type = "text", text = notification } } },
        });
        Assert.Equal([new TaskNotificationSignal()], Parse(blocks));                               // je Zeile einmal
        Assert.Empty(Parse(T.UserText("<task-notifications> ist kein Tag")));
        Assert.Empty(Parse(JsonSerializer.Serialize(new
        {
            type = "user", isSidechain = true, message = new { role = "user", content = notification },
        })));
    }
}
