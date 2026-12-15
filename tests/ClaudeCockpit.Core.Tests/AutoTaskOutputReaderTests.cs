// AutoTaskOutputReaderTests.cs – Ausgabe eines Laufs lesen (AutoTaskOutputReader)
// Stand: 2026-12-13
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskOutputReaderTests : IDisposable
{
    private const string Session = "6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d";

    private const string HookStarted =
        """{"type":"system","subtype":"hook_started","hook_id":"h-1","hook_name":"SessionStart:startup","hook_event":"SessionStart","uuid":"u-1","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""";

    private const string Init =
        """{"type":"system","subtype":"init","cwd":"C:\\Prüfung","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d","tools":["Read","WebFetch","WebSearch"],"mcp_servers":[{"name":"plugin:pruef:alpha","status":"connected","source":"plugin"},{"name":"Prüf-Connector Beta","status":"needs-auth","source":"claudeai"},{"name":"plugin:pruef:gamma","status":"failed","source":"plugin"}],"model":"claude-pruef-1","permissionMode":"default","apiKeySource":"none","claude_code_version":"2.1.325","uuid":"u-2","per_turn_effort_active":true}""";

    private const string Thinking =
        """{"type":"system","subtype":"thinking_tokens","estimated_tokens":10,"estimated_tokens_delta":10,"uuid":"u-3","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""";

    private const string AssistantRead =
        """{"type":"assistant","message":{"model":"claude-pruef-1","id":"msg_1","type":"message","role":"assistant","content":[{"type":"tool_use","id":"toolu_1","name":"Read","input":{"file_path":"C:\\Prüfung\\a.txt"},"caller":{"type":"direct"}}],"stop_reason":null},"parent_tool_use_id":null,"session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d","uuid":"u-4"}""";

    private const string AssistantWebFetch =
        """{"type":"assistant","message":{"model":"claude-pruef-1","id":"msg_2","type":"message","role":"assistant","content":[{"type":"text","text":"Ich rufe die Seite ab."},{"type":"tool_use","id":"toolu_2","name":"WebFetch","input":{"url":"https://example.com/a","prompt":"Gib den Inhalt wieder."},"caller":{"type":"direct"}}],"stop_reason":null},"parent_tool_use_id":null,"session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d","uuid":"u-5"}""";

    private const string AssistantWebSearch =
        """{"type":"assistant","message":{"model":"claude-pruef-1","id":"msg_3","type":"message","role":"assistant","content":[{"type":"tool_use","id":"toolu_3","name":"WebSearch","input":{"query":"Wetter"},"caller":{"type":"direct"}}],"stop_reason":null},"parent_tool_use_id":null,"session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d","uuid":"u-6"}""";

    private const string AssistantOk =
        """{"type":"assistant","message":{"model":"claude-pruef-1","id":"msg_4","type":"message","role":"assistant","content":[{"type":"text","text":"ok"}],"stop_reason":null},"parent_tool_use_id":null,"session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d","uuid":"u-7"}""";

    private const string UserResult =
        """{"type":"user","message":{"role":"user","content":[{"tool_use_id":"toolu_1","type":"tool_result","content":"Inhalt der Datei"}]},"parent_tool_use_id":null,"session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d","uuid":"u-8"}""";

    private const string RateAllowed =
        """{"type":"rate_limit_event","rate_limit_info":{"status":"allowed","resetsAt":1795186800,"rateLimitType":"seven_day","overageStatus":"rejected","overageDisabledReason":"out_of_credits","isUsingOverage":false,"unifiedWindows":{"seven_day":{"utilization":0.25,"resetsAt":1795186800,"status":"allowed"}}},"uuid":"u-9","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""";

    private const string RateRejected =
        """{"type":"rate_limit_event","rate_limit_info":{"status":"rejected","resetsAt":1795186800,"rateLimitType":"seven_day","overageStatus":"rejected","isUsingOverage":false},"uuid":"u-10","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""";

    private const string RateWarning =
        """{"type":"rate_limit_event","rate_limit_info":{"status":"allowed_warning","resetsAt":1795186800,"rateLimitType":"seven_day","utilization":0.9},"uuid":"u-15","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""";

    private const string RateStatusNumber =
        """{"type":"rate_limit_event","rate_limit_info":{"status":1},"uuid":"u-11","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""";

    private const string ApiRetryRateLimit =
        """{"type":"system","subtype":"api_retry","attempt":1,"max_retries":10,"retry_delay_ms":500,"error_status":429,"error":"rate_limit","uuid":"u-12","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""";

    private const string ApiRetryOverloaded =
        """{"type":"system","subtype":"api_retry","attempt":1,"max_retries":10,"retry_delay_ms":500,"error_status":529,"error":"overloaded","uuid":"u-13","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""";

    private const string DeniedWebFetch =
        """{"type":"system","subtype":"permission_denied","tool_name":"WebFetch","tool_use_id":"toolu_2","decision_reason_type":"asyncAgent","decision_reason":"no approval surface in this session; permission request denied automatically","message":"Permission for this tool use was denied.","uuid":"u-14","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""";

    private const string AsyncReason = "no approval surface in this session; permission request denied automatically";

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>Ergebnisnachricht in der gemessenen Form.</summary>
    private static string Result(string subtype, bool isError, string? result = null, string? errors = null,
        string denials = "[]", string terminal = "completed", string cost = "0.00422153")
    {
        var resultPart = result is null ? "" : ",\"result\":" + JsonSerializer.Serialize(result);
        var errorsPart = errors is null ? "" : ",\"errors\":" + errors;
        var error = isError ? "true" : "false";
        return $$$"""{"duration_api_ms":1274,"stop_reason":"end_turn","session_id":"{{{Session}}}","total_cost_usd":{{{cost}}},"usage":{"input_tokens":2,"output_tokens":56},"modelUsage":{"claude-pruef-1":{"costUSD":{{{cost}}}}},"permission_denials":{{{denials}}},"terminal_reason":"{{{terminal}}}","is_error":{{{error}}},"num_turns":1,"subtype":"{{{subtype}}}","api_error_status":null{{{resultPart}}}{{{errorsPart}}},"type":"result","duration_ms":3612,"uuid":"u-99"}""";
    }

    private string Write(params string[] lines) => WriteRaw(string.Concat(lines.Select(l => l + "\n")));

    private string WriteRaw(string text) => WriteBytes(new UTF8Encoding(false).GetBytes(text));

    private string WriteBytes(byte[] bytes)
    {
        var path = _dir.Combine("output-" + Guid.NewGuid().ToString("N")[..8] + ".jsonl");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void StderrHead_kuerzt_und_saeubert()
    {
        var long3000 = new string('a', 3000);
        var path = WriteRaw(long3000);
        var head = AutoTaskOutputReader.StderrHead(path);
        Assert.Equal(new string('a', AutoTaskOutputReader.StderrHeadMax) + "…", head);
        Assert.Equal(2000, AutoTaskOutputReader.StderrHeadMax);

        // Steuerzeichen außer Zeilenumbruch werden zu Leerzeichen, der Rand wird getrimmt, „\n“ bleibt.
        var clean = AutoTaskOutputReader.StderrHead(WriteRaw("\r\n  error:\u001b[31m rot\u001b[0m\u0007 \nzweite Zeile\n\n"));
        Assert.Equal("error: [31m rot [0m  \nzweite Zeile", clean);
        Assert.DoesNotContain('\u001b', clean!);

        // Ungültiges UTF-8: Ersatzzeichen statt Ausnahme.
        Assert.Equal("a\uFFFDb", AutoTaskOutputReader.StderrHead(WriteBytes([(byte)'a', 0xFF, (byte)'b'])));

        // Lange Dateien: nur der Anfang wird gelesen (Datei weit über der Grenze bleibt billig).
        Assert.Equal(new string('b', 2000) + "…", AutoTaskOutputReader.StderrHead(WriteRaw(new string('b', 1_000_000))));
    }

    [Fact]
    public void StderrHead_fehlt_ist_null()
    {
        Assert.Null(AutoTaskOutputReader.StderrHead(_dir.Combine("gibt-es-nicht.log")));
        Assert.Null(AutoTaskOutputReader.StderrHead(WriteRaw("")));
        Assert.Null(AutoTaskOutputReader.StderrHead(WriteRaw(" \r\n\t \u001b\n")));   // nur Leerraum und Steuerzeichen
        Assert.Throws<ArgumentNullException>(() => AutoTaskOutputReader.StderrHead(null!));
    }

    [Fact]
    public void Erfolg_ist_fertig()
    {
        const string text = "\n  \nAlles erledigt: drei neue Nachrichten.  \n\n## Einzelheiten\n- eins";
        var path = Write(HookStarted, Init, Thinking, AssistantRead, UserResult, AssistantOk, RateAllowed,
            Result("success", false, result: text));

        var o = AutoTaskOutputReader.Read(path, 0);

        Assert.Equal(AutoTaskRunState.Done, o.State);
        Assert.Equal("Alles erledigt: drei neue Nachrichten.", o.Summary);
        Assert.Equal(text, o.ResultText);
        Assert.Null(o.ErrorText);
        Assert.Equal("success", o.Subtype);
        Assert.Equal(Session, o.SessionId);
        Assert.Equal(0.00422153m, o.CostUsd);
        Assert.Equal(3612L, o.DurationMs);
        Assert.Equal("claude-pruef-1", o.Model);
        Assert.Equal("default", o.PermissionMode);
        Assert.Empty(o.Denials);
        Assert.Equal<AutoTaskMcpServer>(
            [new("plugin:pruef:alpha", "connected"), new("Prüf-Connector Beta", "needs-auth"), new("plugin:pruef:gamma", "failed")],
            o.McpServers);
        Assert.Equal("Read", o.LastTool);
    }

    [Fact]
    public void Ablehnung_ist_Werkzeug_abgelehnt()
    {
        const string denials =
            """[{"tool_name":"WebFetch","tool_use_id":"toolu_2","tool_input":{"url":"https://example.com/a","prompt":"Gib den Inhalt wieder."}},{"tool_name":"Bash","tool_use_id":"toolu_5","tool_input":{"command":"  git push origin main","description":"Push"}},{"tool_name":"mcp__pruefserver__suche","tool_use_id":"toolu_6","tool_input":{"query":"x"}},{"tool_name":"WebFetch","tool_use_id":"toolu_7","tool_input":{"url":"https://example.com/b"}}]""";
        var path = Write(Init, AssistantWebFetch, DeniedWebFetch, AssistantOk, Result("success", false, result: "abgelehnt", denials: denials));

        var o = AutoTaskOutputReader.Read(path, 0);

        Assert.Equal(AutoTaskRunState.ToolDenied, o.State);
        Assert.Equal("abgelehnt", o.Summary);
        Assert.Equal("abgelehnt", o.ResultText);
        Assert.Null(o.ErrorText);
        // Gleiche Paare (zweimal WebFetch auf example.com) nur einmal, auch wenn nur die erste eine Meldung mit Begründung hat; Bash mit dem ersten Wort des Befehls.
        Assert.Equal<AutoTaskDenial>(
            [new("WebFetch", "example.com", Reason: AsyncReason, ReasonType: "asyncAgent"), new("Bash", "git", "  git push origin main"), new("mcp__pruefserver__suche", null)],
            o.Denials);
        Assert.Equal("WebFetch", o.LastTool);
    }

    [Fact]
    public void Ablehnungen_ohne_Ergebnis_aus_den_Meldungen()
    {
        var path = Write(Init, AssistantWebFetch, DeniedWebFetch);

        var o = AutoTaskOutputReader.Read(path, 1);

        Assert.Equal(AutoTaskRunState.Error, o.State);
        Assert.Equal<AutoTaskDenial>([new("WebFetch", null, Reason: AsyncReason, ReasonType: "asyncAgent")], o.Denials);
    }

    [Fact]
    public void Viele_Ablehnungen_halten_hoechstens_MaxDenials_im_Speicher()
    {
        // Die Meldungen system/permission_denied wuchsen mit der Datei; behalten werden nur neue Paare
        // bis MaxDenials – das Ergebnis bleibt dasselbe (die ersten verschiedenen in ihrer Reihenfolge).
        static string Denied(string tool) => DeniedWebFetch.Replace("\"WebFetch\"", JsonSerializer.Serialize(tool), StringComparison.Ordinal);
        var scan = new AutoTaskOutputReader.Scan();
        scan.Line(Init);
        for (var i = 0; i < 5_000; i++)
        {
            scan.Line(Denied($"Werkzeug{i}"));
            scan.Line(DeniedWebFetch);   // Doppel
        }
        Assert.True(scan.LiveDenialsHeld <= AutoTaskOutputReader.MaxDenials, scan.LiveDenialsHeld.ToString());

        var expected = new List<AutoTaskDenial> { new("Werkzeug0", null, Reason: AsyncReason, ReasonType: "asyncAgent"), new("WebFetch", null, Reason: AsyncReason, ReasonType: "asyncAgent") };
        for (var i = 1; expected.Count < AutoTaskOutputReader.MaxDenials; i++) expected.Add(new($"Werkzeug{i}", null, Reason: AsyncReason, ReasonType: "asyncAgent"));
        Assert.Equal<AutoTaskDenial>(expected, scan.Outcome(1).Denials);

        // Mit einer Ergebnisnachricht ohne Liste zählen die Meldungen weiter als Ablehnung.
        scan.Line(Result("success", false, result: "fertig").Replace("\"permission_denials\":[],", "", StringComparison.Ordinal));
        Assert.Equal(AutoTaskRunState.ToolDenied, scan.Outcome(0).State);

        // Die Liste der Ergebnisnachricht ebenso: verschiedene nur bis MaxDenials.
        var list = "[" + string.Join(",", Enumerable.Range(0, 3 * AutoTaskOutputReader.MaxDenials)
            .Select(i => $$$"""{"tool_name":"Bash","tool_input":{"command":"befehl{{{i}}} x"}}""")) + "]";
        var o = AutoTaskOutputReader.Read(Write(Init, Result("success", false, result: "abgelehnt", denials: list)), 0);
        Assert.Equal(AutoTaskRunState.ToolDenied, o.State);
        Assert.Equal(AutoTaskOutputReader.MaxDenials, o.Denials.Count);
        Assert.Equal(new AutoTaskDenial("Bash", "befehl0", "befehl0 x"), o.Denials[0]);
    }

    // ── Begründung an der Ablehnung ──

    private static string DeniedMsg(string? id, string tool, object? type, object? reason)
    {
        var o = new Dictionary<string, object?> { ["type"] = "system", ["subtype"] = "permission_denied", ["tool_name"] = tool };
        if (id is not null) o["tool_use_id"] = id;
        if (type is not null) o["decision_reason_type"] = type;
        if (reason is not null) o["decision_reason"] = reason;
        return JsonSerializer.Serialize(o);
    }

    [Fact]
    public void Begruendung_haengt_an_der_Ablehnung_mit_derselben_tool_use_id()
    {
        const string denials =
            """[{"tool_name":"mcp__claude_ai_X__t","tool_use_id":"toolu_9","tool_input":{}},{"tool_name":"Bash","tool_use_id":"toolu_10","tool_input":{"command":"ls -la"}}]""";
        var path = Write(Init, DeniedMsg("toolu_9", "mcp__claude_ai_X__t", "rule", "Organization policy requires approval"),
            Result("success", false, result: "abgelehnt", denials: denials));

        var o = AutoTaskOutputReader.Read(path, 0);

        Assert.Equal<AutoTaskDenial>(
            [new("mcp__claude_ai_X__t", null, Reason: "Organization policy requires approval", ReasonType: "rule"),
             new("Bash", "ls", "ls -la")],
            o.Denials);
    }

    [Fact]
    public void Begruendung_ohne_tool_use_id_wird_nicht_zugeordnet()
    {
        const string denials = """[{"tool_name":"Bash","tool_input":{"command":"ls"}},{"tool_name":"Bash","tool_use_id":"toolu_1","tool_input":{"command":"pwd"}}]""";
        var path = Write(Init, DeniedMsg(null, "Bash", "rule", "ohne Kennung"), Result("success", false, result: "x", denials: denials));

        var o = AutoTaskOutputReader.Read(path, 0);

        Assert.All(o.Denials, d => { Assert.Null(d.Reason); Assert.Null(d.ReasonType); });
        Assert.Equal(2, o.Denials.Count);
    }

    [Fact]
    public void Begruendung_gekuerzt_und_ohne_Steuerzeichen()
    {
        var reason = "ab\u0007c\nd" + new string('x', 1000);
        var path = Write(Init, DeniedMsg("toolu_1", "Bash", "rule", reason),
            Result("success", false, result: "x", denials: """[{"tool_name":"Bash","tool_use_id":"toolu_1","tool_input":{"command":"ls"}}]"""));

        var d = Assert.Single(AutoTaskOutputReader.Read(path, 0).Denials);

        Assert.NotNull(d.Reason);
        Assert.Equal(AutoTaskOutputReader.ReasonMax, d.Reason!.Length);
        Assert.EndsWith("…", d.Reason, StringComparison.Ordinal);
        Assert.StartsWith("abc d", d.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain(d.Reason, c => char.IsControl(c));
    }

    [Fact]
    public void Ohne_Liste_traegt_die_Meldung_ihre_Begruendung()
    {
        var path = Write(Init, DeniedMsg("toolu_3", "Edit", "rule", "Grund"));

        var d = Assert.Single(AutoTaskOutputReader.Read(path, 1).Denials);

        Assert.Equal(new AutoTaskDenial("Edit", null, Reason: "Grund", ReasonType: "rule"), d);
    }

    [Fact]
    public void Begruendung_ist_kein_Text()
    {
        var path = Write(Init, DeniedMsg("toolu_3", "Edit", new { }, 5));

        var d = Assert.Single(AutoTaskOutputReader.Read(path, 1).Denials);

        Assert.Null(d.Reason);
        Assert.Null(d.ReasonType);
    }

    [Fact]
    public void Hoechstens_MaxDenials_Begruendungen()
    {
        var scan = new AutoTaskOutputReader.Scan();
        scan.Line(Init);
        for (var i = 0; i < 5_000; i++) scan.Line(DeniedMsg($"toolu_{i}", "Bash", "rule", "Grund " + i));
        Assert.Equal(AutoTaskOutputReader.MaxDenials, scan.ReasonsHeld);
    }

    [Fact]
    public void Der_erste_Grund_je_Kennung_gilt()
    {
        var path = Write(Init, DeniedMsg("toolu_1", "Bash", "a", "erster"), DeniedMsg("toolu_1", "Bash", "b", "zweiter"),
            Result("success", false, result: "x", denials: """[{"tool_name":"Bash","tool_use_id":"toolu_1","tool_input":{"command":"ls"}}]"""));

        var d = Assert.Single(AutoTaskOutputReader.Read(path, 0).Denials);

        Assert.Equal(("erster", "a"), (d.Reason, d.ReasonType));
    }

    [Fact]
    public void Entdoppeln_ohne_Begruendung_und_eine_spaetere_fuellt_auf()
    {
        // gleiche Paare ohne Grund erst, dann mit Grund -> ein Eintrag mit dem Grund.
        const string denials =
            """[{"tool_name":"Bash","tool_use_id":"toolu_a","tool_input":{"command":"ls"}},{"tool_name":"Bash","tool_use_id":"toolu_b","tool_input":{"command":"ls"}}]""";
        var path = Write(Init, DeniedMsg("toolu_b", "Bash", "rule", "Grund B"), Result("success", false, result: "x", denials: denials));

        var d = Assert.Single(AutoTaskOutputReader.Read(path, 0).Denials);

        Assert.Equal(new AutoTaskDenial("Bash", "ls", "ls", Reason: "Grund B", ReasonType: "rule"), d);
    }

    [Fact]
    public void Budget_ist_Kostengrenze()
    {
        var path = Write(Init, AssistantOk, Result("error_max_budget_usd", true,
            errors: """["Reached maximum budget ($0.0001)"]""", terminal: "budget_exhausted", cost: "0.0036341700000000004"));

        var o = AutoTaskOutputReader.Read(path, 1);

        Assert.Equal(AutoTaskRunState.BudgetLimit, o.State);
        Assert.Equal("Reached maximum budget ($0.0001)", o.Summary);
        Assert.Equal("Reached maximum budget ($0.0001)", o.ErrorText);
        Assert.Null(o.ResultText);
        Assert.Equal("error_max_budget_usd", o.Subtype);
        Assert.Equal(0.0036341700000000004m, o.CostUsd);
        Assert.Equal(Session, o.SessionId);

        // terminal_reason budget_exhausted allein reicht auch.
        var other = Write(Init, Result("error_during_execution", true, errors: """["Budget"]""", terminal: "budget_exhausted"));
        Assert.Equal(AutoTaskRunState.BudgetLimit, AutoTaskOutputReader.Read(other, 1).State);
    }

    [Fact]
    public void Kontingent_ist_erschoepft()
    {
        var path = Write(Init, RateRejected, Result("success", true, result: "API Error: 429 Kontingent erreicht"));

        var o = AutoTaskOutputReader.Read(path, 1);

        Assert.Equal(AutoTaskRunState.QuotaExhausted, o.State);
        Assert.Equal("API Error: 429 Kontingent erreicht", o.Summary);
        Assert.Equal("API Error: 429 Kontingent erreicht", o.ErrorText);
        Assert.Null(o.ResultText);
    }

    [Fact]
    public void Kontingent_ueber_api_retry_ist_erschoepft()
    {
        var path = Write(Init, ApiRetryRateLimit, Result("error_during_execution", true, errors: """["Rate limit"]"""));

        var o = AutoTaskOutputReader.Read(path, 1);

        Assert.Equal(AutoTaskRunState.QuotaExhausted, o.State);
        Assert.Contains("Rate limit", o.ErrorText);

        // Ein anderer Grund des Wiederholens zählt nicht.
        var overloaded = Write(Init, ApiRetryOverloaded, Result("error_during_execution", true, errors: """["Overloaded"]"""));
        Assert.Equal(AutoTaskRunState.Error, AutoTaskOutputReader.Read(overloaded, 1).State);
    }

    [Fact]
    public void Kontingent_allowed_ist_kein_Fehler()
    {
        // overageStatus „rejected“ steht auch in jedem gemessenen Lauf – maßgeblich ist nur rate_limit_info.status.
        var ok = Write(Init, RateAllowed, AssistantOk, Result("success", false, result: "ok"));
        Assert.Equal(AutoTaskRunState.Done, AutoTaskOutputReader.Read(ok, 0).State);

        var failed = Write(Init, RateAllowed, Result("success", true, result: "API Error: 500"));
        Assert.Equal(AutoTaskRunState.Error, AutoTaskOutputReader.Read(failed, 1).State);

        // status kein Text → übergangen; ein Ereignis erst nach dem Ergebnis zählt nicht.
        var odd = Write(Init, RateStatusNumber, Result("success", true, result: "API Error: 500"), RateRejected);
        Assert.Equal(AutoTaskRunState.Error, AutoTaskOutputReader.Read(odd, 1).State);
    }

    [Fact]
    public void Kontingent_allowed_warning_ist_kein_Zeichen()
    {
        var path = Write(Init, RateWarning, Result("success", true, result: "API Error: 500"));
        Assert.Equal(AutoTaskRunState.Error, AutoTaskOutputReader.Read(path, 1).State);
    }

    [Fact]
    public void Zeichen_gelten_nur_bis_zur_naechsten_Ergebnisnachricht()
    {
        var path = Write(Init, RateRejected, Result("success", false, result: "ok"), Result("success", true, result: "API Error: 500"));
        Assert.Equal(AutoTaskRunState.Error, AutoTaskOutputReader.Read(path, 1).State);

        // Zeichen vor der letzten Ergebnisnachricht zählen weiterhin.
        var again = Write(Init, Result("success", false, result: "ok"), RateRejected, Result("success", true, result: "Limit"));
        Assert.Equal(AutoTaskRunState.QuotaExhausted, AutoTaskOutputReader.Read(again, 1).State);
    }

    [Fact]
    public void Ablehnung_traegt_den_ganzen_Befehl()
    {
        var denials = """[{"tool_name":"Bash","tool_input":{"command":"cd sub && mkdir neu"}}]""";
        var o = AutoTaskOutputReader.Read(Write(Init, Result("success", false, result: "abgelehnt", denials: denials)), 0);
        Assert.Equal<AutoTaskDenial>([new("Bash", "cd", "cd sub && mkdir neu")], o.Denials);
    }

    [Fact]
    public void Langer_Befehl_gekuerzt()
    {
        var denials = "[{\"tool_name\":\"Bash\",\"tool_input\":{\"command\":\"cd " + new string('x', 12_000) + "\"}}]";
        var o = AutoTaskOutputReader.Read(Write(Init, Result("success", false, result: "abgelehnt", denials: denials)), 0);
        var command = Assert.Single(o.Denials).Command!;
        Assert.Equal(AutoTaskCommandParser.MaxCommandChars + 1, command.Length);
        Assert.EndsWith("…", command, StringComparison.Ordinal);
        Assert.StartsWith("cd xxx", command, StringComparison.Ordinal);
    }

    [Fact]
    public void Befehl_mit_Ersatzpaar_an_der_Schnittstelle_wird_nicht_zerrissen()
    {
        var max = AutoTaskCommandParser.MaxCommandChars;
        // "cd " + (max - 4) × x = max - 1 Zeichen, dann das Ersatzpaar auf Position max - 1 und max.
        var denials = "[{\"tool_name\":\"Bash\",\"tool_input\":{\"command\":\"cd " + new string('x', max - 4) + "\\uD83D\\uDE00" + new string('y', 50) + "\"}}]";
        var o = AutoTaskOutputReader.Read(Write(Init, Result("success", false, result: "abgelehnt", denials: denials)), 0);
        var command = Assert.Single(o.Denials).Command!;
        Assert.True(command.Length <= max + 1);
        Assert.EndsWith("…", command, StringComparison.Ordinal);
        Assert.DoesNotContain("�", command, StringComparison.Ordinal);
        for (var i = 0; i < command.Length; i++)
            Assert.False(char.IsHighSurrogate(command[i]) && (i + 1 >= command.Length || !char.IsLowSurrogate(command[i + 1])), "halbes Ersatzpaar");
        Assert.True(Assert.Single(o.Denials).CommandTruncated);   // gekürzt, auch wenn die Länge nur max beträgt
    }

    [Fact]
    public void Kuerzung_am_Ersatzpaar_gilt_als_nicht_zerlegbar()
    {
        var max = AutoTaskCommandParser.MaxCommandChars;
        var command = "npm test && echo " + new string('a', max - 18) + "\\uD83D\\uDE42" + " && cd /c/x";   // hohes Ersatzzeichen auf Index max - 1
        var denials = "[{\"tool_name\":\"Bash\",\"tool_input\":{\"command\":\"" + command + "\"}}]";
        var o = AutoTaskOutputReader.Read(Write(Init, Result("success", false, result: "abgelehnt", denials: denials)), 0);
        var denial = Assert.Single(o.Denials);
        Assert.Equal(max, denial.Command!.Length);
        Assert.True(denial.CommandTruncated);
        Assert.Equal(["Bash(npm *)"], AutoTaskRules.For(denial).Rules);
    }

    [Fact]
    public void Ungekuerzter_Befehl_ist_nicht_als_gekuerzt_markiert()
    {
        var denials = """[{"tool_name":"Bash","tool_input":{"command":"git status"}}]""";
        var o = AutoTaskOutputReader.Read(Write(Init, Result("success", false, result: "abgelehnt", denials: denials)), 0);
        Assert.False(Assert.Single(o.Denials).CommandTruncated);
    }

    [Fact]
    public void Gleiche_Ablehnung_einmal()
    {
        var denials = """[{"tool_name":"Bash","tool_input":{"command":"git status"}},{"tool_name":"Bash","tool_input":{"command":"git status"}},{"tool_name":"Bash","tool_input":{"command":"git log"}}]""";
        var o = AutoTaskOutputReader.Read(Write(Init, Result("success", false, result: "abgelehnt", denials: denials)), 0);
        Assert.Equal<AutoTaskDenial>([new("Bash", "git", "git status"), new("Bash", "git", "git log")], o.Denials);
    }

    [Fact]
    public void Host_der_Ablehnung_ist_die_ASCII_Form()
    {
        var expected = new Uri("https://müller.example/x").IdnHost;
        Assert.Equal("xn--mller-kva.example", expected);
        var denials = """[{"tool_name":"WebFetch","tool_use_id":"toolu_2","tool_input":{"url":"https://müller.example/x"}}]""";
        var path = Write(Init, Result("success", false, result: "abgelehnt", denials: denials));
        Assert.Equal<AutoTaskDenial>([new("WebFetch", expected)], AutoTaskOutputReader.Read(path, 0).Denials);
    }

    [Fact]
    public void Unbekannter_subtype_ist_Fehler_mit_Wert()
    {
        var path = Write(Init, Result("error_neu", true, errors: """["Etwas Neues ist schiefgegangen"]"""));

        var o = AutoTaskOutputReader.Read(path, 1);

        Assert.Equal(AutoTaskRunState.Error, o.State);
        Assert.Equal("error_neu", o.Subtype);
        Assert.NotNull(o.ErrorText);
        Assert.Contains("error_neu", o.ErrorText);
        Assert.Contains("Etwas Neues ist schiefgegangen", o.ErrorText);
        Assert.Contains("error_neu", o.Summary);

        // Ohne errors und ohne is_error: Fehler, der Wert steht im Fehlertext.
        var bare = Write(Init, """{"type":"result","subtype":"warnung_neu","result":"Text","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""");
        var b = AutoTaskOutputReader.Read(bare, 0);
        Assert.Equal(AutoTaskRunState.Error, b.State);
        Assert.Contains("warnung_neu", b.ErrorText);

        // subtype fehlt → Fehler, Subtype null.
        var none = Write(Init, """{"type":"result","is_error":false,"result":"ok","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""");
        var n = AutoTaskOutputReader.Read(none, 0);
        Assert.Equal(AutoTaskRunState.Error, n.State);
        Assert.Null(n.Subtype);
        Assert.NotNull(n.ErrorText);
    }

    [Fact]
    public void Ohne_Ergebnis_mit_Exit_ist_Fehler()
    {
        var path = Write(HookStarted, Init, AssistantRead);

        var o = AutoTaskOutputReader.Read(path, 1);

        Assert.Equal(AutoTaskRunState.Error, o.State);
        Assert.NotNull(o.ErrorText);
        Assert.Contains("Exit-Code 1", o.ErrorText);
        Assert.Equal(o.ErrorText, o.Summary);
        Assert.Null(o.ResultText);
        Assert.Null(o.Subtype);
        Assert.Null(o.CostUsd);
        Assert.Equal(Session, o.SessionId);
        Assert.Equal("claude-pruef-1", o.Model);
        Assert.Equal("Read", o.LastTool);

        var missing = AutoTaskOutputReader.Read(_dir.Combine("fehlt.jsonl"), 0);
        Assert.Equal(AutoTaskRunState.Error, missing.State);
        Assert.Empty(missing.McpServers);
    }

    [Fact]
    public void Ohne_Ergebnis_ohne_Exit_ist_abgebrochen()
    {
        var path = Write(Init, AssistantRead);

        var o = AutoTaskOutputReader.Read(path, null);

        Assert.Equal(AutoTaskRunState.Aborted, o.State);
        Assert.Null(o.ErrorText);
        Assert.Null(o.Summary);
        Assert.Equal("claude-pruef-1", o.Model);

        Assert.Equal(AutoTaskRunState.Aborted, AutoTaskOutputReader.Read(_dir.Combine("fehlt.jsonl"), null).State);
    }

    [Fact]
    public void Ergebnisnachricht_wird_gemeldet()
    {
        // Der Ausführer muss wissen, ob Claude sein Ergebnis geschrieben hat – dann gilt
        // es auch nach „Stoppen“ oder dem Zeitlimit.
        Assert.True(AutoTaskOutputReader.Read(Write(Init, AssistantOk, Result("success", false, result: "ok")), 1).HasResult);
        Assert.True(AutoTaskOutputReader.Read(Write(Init, Result("error_neu", true, errors: """["x"]""")), null).HasResult);
        Assert.True(AutoTaskOutputReader.Read(Write(Init, Result("error_max_budget_usd", true)), 1).HasResult);
        Assert.False(AutoTaskOutputReader.Read(Write(Init, AssistantRead), 1).HasResult);
        Assert.False(AutoTaskOutputReader.Read(Write(Init, AssistantRead), null).HasResult);
        Assert.False(AutoTaskOutputReader.Read(_dir.Combine("fehlt.jsonl"), 1).HasResult);
        // Eine abgeschnittene Ergebniszeile (ohne „\n“) zählt nicht.
        Assert.False(AutoTaskOutputReader.Read(WriteRaw(Init + "\n" + Result("success", false, result: "ok")), 1).HasResult);
    }

    [Fact]
    public void Abgeschnittene_letzte_Zeile_zaehlt_nicht()
    {
        var result = Result("success", false, result: "ok");

        // Halbe Ergebnisnachricht am Ende (Prozess mitten im Schreiben beendet).
        var half = WriteRaw(Init + "\n" + AssistantOk + "\n" + result[..60]);
        Assert.Equal(AutoTaskRunState.Aborted, AutoTaskOutputReader.Read(half, null).State);

        // Auch eine vollständige Nachricht ohne „\n“ zählt nicht: Claude schließt jede Zeile ab.
        var unterminated = WriteRaw(Init + "\n" + result);
        var o = AutoTaskOutputReader.Read(unterminated, 0);
        Assert.Equal(AutoTaskRunState.Error, o.State);
        Assert.Equal("claude-pruef-1", o.Model);
    }

    [Fact]
    public void Zeilenende_CRLF_und_BOM()
    {
        var path = WriteBytes([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Init + "\r\n" + Result("success", false, result: "ok") + "\r\n")]);

        var o = AutoTaskOutputReader.Read(path, 0);

        Assert.Equal(AutoTaskRunState.Done, o.State);
        Assert.Equal("claude-pruef-1", o.Model);
        Assert.Equal("ok", o.ResultText);
    }

    [Fact]
    public void Zeile_ueber_der_Grenze_wird_uebersprungen()
    {
        const string head = """{"type":"system","subtype":"init","model":"zu-lang","permissionMode":"auto","pad":" """;
        var over = head.TrimEnd() + new string('x', AutoTaskOutputReader.MaxLineChars) + "\"}";
        var path = Write(over, AssistantOk, Result("success", false, result: "ok"));

        var o = AutoTaskOutputReader.Read(path, 0);

        Assert.Equal(AutoTaskRunState.Done, o.State);
        Assert.Null(o.Model);
        Assert.Null(o.PermissionMode);
        Assert.Equal("ok", o.Summary);

        // Genau an der Grenze zählt die Zeile noch.
        const string headExact = """{"type":"system","subtype":"init","model":"genau","pad":" """;
        var exact = headExact.TrimEnd() + new string('x', AutoTaskOutputReader.MaxLineChars - headExact.TrimEnd().Length - 2) + "\"}";
        Assert.Equal(AutoTaskOutputReader.MaxLineChars, exact.Length);
        var atLimit = Write(exact, Result("success", false, result: "ok"));
        Assert.Equal("genau", AutoTaskOutputReader.Read(atLimit, 0).Model);
    }

    [Fact]
    public void Ergebnistext_wird_gekuerzt()
    {
        var path = Write(Init, Result("success", false, result: new string('a', 300_000)));

        var o = AutoTaskOutputReader.Read(path, 0);

        Assert.Equal(AutoTaskRunState.Done, o.State);
        Assert.NotNull(o.ResultText);
        Assert.Equal(AutoTaskOutputReader.ResultTextMax + 1, o.ResultText.Length);
        Assert.EndsWith("…", o.ResultText);
        Assert.Equal(new string('a', AutoTaskOutputReader.ResultTextMax), o.ResultText[..^1]);
        Assert.NotNull(o.Summary);
        Assert.Equal(AutoTaskOutputReader.SummaryMax, o.Summary.Length);
        Assert.EndsWith("…", o.Summary);

        var error = Write(Init, Result("success", true, result: new string('e', 300_000)));
        var e = AutoTaskOutputReader.Read(error, 1);
        Assert.Equal(AutoTaskRunState.Error, e.State);
        Assert.Equal(AutoTaskOutputReader.ResultTextMax + 1, e.ErrorText!.Length);
    }

    [Fact]
    public void Kurzfassung_ohne_Steuerzeichen()
    {
        const string text = "\u001b[31mRot\u001b[0m\tund\u0007 fertig\r\nzweite Zeile";
        var path = Write(Init, Result("success", false, result: text));

        var o = AutoTaskOutputReader.Read(path, 0);

        Assert.Equal("[31mRot [0m und fertig", o.Summary);
        Assert.DoesNotContain(o.Summary!, char.IsControl);
        Assert.Equal(text, o.ResultText);   // das Ergebnis selbst nur gekürzt, nie verändert
    }

    [Fact]
    public void Ungueltiges_UTF8_bricht_nicht_ab()
    {
        var bytes = new List<byte>();
        void Add(string s) => bytes.AddRange(Encoding.UTF8.GetBytes(s));
        Add(Init + "\n");
        Add("""{"type":"assistant","message":{"content":[{"type":"text","text":"kaputt """);
        bytes.AddRange([0xFF, 0xFE]);
        Add("\"}]}}\n");
        bytes.AddRange([0xC3, 0x28, 0x80, 0x0A]);   // keine JSON-Zeile, ungültige Folge
        Add("""{"type":"result","subtype":"success","is_error":false,"permission_denials":[],"session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d","result":"Ergebnis """);
        bytes.AddRange([0xE2, 0x82]);               // abgebrochene Folge mitten im Text
        Add(" fertig\"}\n");

        var o = AutoTaskOutputReader.Read(WriteBytes(bytes.ToArray()), 0);

        Assert.Equal(AutoTaskRunState.Done, o.State);
        Assert.NotNull(o.ResultText);
        Assert.Contains("\uFFFD", o.ResultText);
        Assert.StartsWith("Ergebnis ", o.ResultText);
        Assert.EndsWith(" fertig", o.ResultText);
        Assert.Equal("claude-pruef-1", o.Model);
    }

    [Fact]
    public void LastTool_aus_dem_Ende()
    {
        var filler = """{"type":"user","message":{"role":"user","content":[{"tool_use_id":"toolu_9","type":"tool_result","content":" """.TrimEnd()
                     + new string('f', 70_000) + "\"}]},\"session_id\":\"" + Session + "\"}";
        const string half = """{"type":"assistant","message":{"content":[{"type":"tool_use","name":"Halb""";

        // Ende: WebSearch, danach ein Werkzeugergebnis und eine halbe Zeile, die noch geschrieben wird.
        var path = WriteRaw(string.Concat(new[] { Init, AssistantRead, filler, AssistantWebSearch, UserResult }.Select(l => l + "\n")) + half);
        Assert.Equal("WebSearch", AutoTaskOutputReader.LastTool(path));
        Assert.Equal("WebSearch", AutoTaskOutputReader.Read(path, null).LastTool);

        // Liegt das letzte Werkzeug vor den letzten 64 KiB, sieht LastTool es nicht – Read über die ganze Datei schon.
        var early = Write(Init, AssistantRead, filler);
        Assert.Null(AutoTaskOutputReader.LastTool(early));
        Assert.Equal("Read", AutoTaskOutputReader.Read(early, null).LastTool);

        Assert.Null(AutoTaskOutputReader.LastTool(_dir.Combine("fehlt.jsonl")));
    }

    [Fact]
    public void InitSessionId_findet_die_Kennung_der_ersten_Zeile()
    {
        Assert.Equal(Session, AutoTaskOutputReader.InitSessionId(Write(Init, AssistantRead, UserResult)));
    }

    [Fact]
    public void InitSessionId_ohne_init_fremde_Form_fehlende_oder_leere_Datei_ist_null()
    {
        Assert.Null(AutoTaskOutputReader.InitSessionId(Write(HookStarted, AssistantRead)));
        Assert.Null(AutoTaskOutputReader.InitSessionId(Write(Init.Replace(Session, "abc"))));
        Assert.Null(AutoTaskOutputReader.InitSessionId(_dir.Combine("fehlt.jsonl")));
        Assert.Null(AutoTaskOutputReader.InitSessionId(WriteRaw("")));
    }

    [Fact]
    public void InitSessionId_hinter_dem_Kopf_ist_null()
    {
        var filler = """{"type":"assistant","message":{"content":[{"type":"text","text":"x"}]}}""";
        var lines = Enumerable.Repeat(filler, 70 * 1024 / (filler.Length + 1)).Append(Init).ToArray();
        Assert.True(string.Join("\n", lines).Length > AutoTaskOutputReader.HeadBytes);
        Assert.Null(AutoTaskOutputReader.InitSessionId(Write(lines)));
    }

    [Fact]
    public void InitSessionId_halbe_letzte_Zeile_stoert_nicht()
    {
        Assert.Equal(Session, AutoTaskOutputReader.InitSessionId(WriteRaw(Init + "\n" + AssistantRead[..20])));
        Assert.Null(AutoTaskOutputReader.InitSessionId(WriteRaw(Init[..^5])));
        Assert.Null(AutoTaskOutputReader.InitSessionId(WriteRaw(Init)));   // vollständig, aber ohne Zeilenende: wird noch geschrieben
    }
}
