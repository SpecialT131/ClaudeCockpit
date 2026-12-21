// Stand: 2026-12-21
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Handover;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class HandoverExeTests : IDisposable
{
    private const string Configuration =
#if DEBUG
        "Debug";
#else
        "Release";
#endif

    private const string Sid = "7fa50d5a-1111-2222-3333-444455556666";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private readonly string _root;
    private readonly string _session;
    private readonly string _project;
    private readonly string _folder;

    public HandoverExeTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "handover-exe-" + Guid.NewGuid().ToString("N"));
        (_session, _project, _folder) = Layout(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Sitzungsordner, Projekt und Berichtsordner.</summary>
    private static (string Session, string Project, string Folder) Layout(string root)
    {
        var session = Path.Combine(root, "Sitzung ä");
        var project = Path.Combine(root, "Projekt ö ü");
        var folder = Path.Combine(project, HandoverDefaults.CockpitFolder.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(session);
        Directory.CreateDirectory(folder);
        return (session, project, folder);
    }

    private static string Exe
    {
        get
        {
            var exe = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.Handover", "bin", Configuration, "net10.0", "win-x64", "cockpit-handover.exe");
            Assert.True(File.Exists(exe), $"cockpit-handover.exe fehlt: {exe} (Projekt src/ClaudeCockpit.Handover gebaut?)");
            return exe;
        }
    }

    private string RoutinePath => Path.Combine(_session, HandoverDefaults.RoutineFileName);

    private string StatePath => Path.Combine(_session, HandoverDefaults.StateFileName);

    private static long OwnStartMs()
    {
        using var self = Process.GetCurrentProcess();
        return new DateTimeOffset(self.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds();
    }

    /// <summary>routine.json mit dem Testprozess als Cockpit, Stufen 30/35/[40, 45], Protokoll im Sitzungsordner.</summary>
    private static RoutineFile Routine(string session, string project, string folder, int? percent, string language = "de") =>
        new(RoutineFile.CurrentVersion, Environment.ProcessId, OwnStartMs(), language, true, true, project, folder, null,
            new RoutineLevels(30, 35, [40, 45]), 14, percent is { } p ? new RoutineContext(Sid, p) : null, session);

    private RoutineFile Routine(int? percent) => Routine(_session, _project, _folder, percent);

    private void WriteRoutine(RoutineFile routine) => File.WriteAllBytes(RoutinePath, routine.ToJson());

    /// <summary>Hook-Eingabe in Claudes Form (verschachtelte Felder, die das Programm übergeht); <paramref name="padding"/>
    /// verlängert tool_response um so viele Zeichen „x“.</summary>
    private static byte[] Hook(string eventName, string? source = null, string? agentId = null, int padding = 0)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("session_id", Sid);
            w.WriteString("transcript_path", @"C:\T\t.jsonl");
            w.WriteString("cwd", @"C:\P");
            w.WriteString("hook_event_name", eventName);
            if (source is not null) w.WriteString("source", source);
            if (agentId is not null)
            {
                w.WriteString("agent_id", agentId);
                w.WriteString("agent_type", "general-purpose");
            }
            w.WriteString("tool_name", "Bash");
            w.WriteStartObject("tool_input");
            w.WriteString("command", "dir");
            w.WriteEndObject();
            w.WriteStartObject("tool_response");
            w.WriteString("stdout", new string('x', padding));
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    private sealed record Run(int ExitCode, byte[] Stdout, string Stderr, int Pid);

    private static Process Start(IReadOnlyList<string> args, string workingDirectory, IReadOnlyDictionary<string, string>? env = null, string? exe = null)
    {
        var info = new ProcessStartInfo(exe ?? Exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = new UTF8Encoding(false),
            WorkingDirectory = workingDirectory,
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        info.Environment.Remove("CLAUDE_JOB_DIR");
        if (env is not null)
            foreach (var (key, value) in env) info.Environment[key] = value;
        return Process.Start(info) ?? throw new InvalidOperationException("cockpit-handover.exe startete nicht.");
    }

    /// <summary>Schreibt die ganze Eingabe, schließt stdin und wartet auf das Ende (höchstens 30 s).</summary>
    private static async Task<Run> FinishAsync(Process process, byte[] stdin)
    {
        using (process)
        {
            var output = Task.Run(async () =>
            {
                using var ms = new MemoryStream();
                await process.StandardOutput.BaseStream.CopyToAsync(ms);
                return ms.ToArray();
            });
            var error = process.StandardError.ReadToEndAsync();
            await process.StandardInput.BaseStream.WriteAsync(stdin);
            process.StandardInput.Close();
            using var cts = new CancellationTokenSource(Wait);
            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
            return new Run(process.ExitCode, await output.WaitAsync(Wait), await error.WaitAsync(Wait), process.Id);
        }
    }

    private Task<Run> RunAsync(IReadOnlyList<string> args, byte[] stdin, IReadOnlyDictionary<string, string>? env = null) =>
        FinishAsync(Start(args, _project, env), stdin);

    private static void AssertSilent(Run run)
    {
        Assert.Equal(0, run.ExitCode);
        Assert.Empty(run.Stdout);
        Assert.Equal("", run.Stderr);
    }

    private static string Context(Run run, string eventName)
    {
        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.Stderr);
        Assert.False(run.Stdout.AsSpan().StartsWith(Bom), "BOM auf stdout");
        using var doc = JsonDocument.Parse(run.Stdout);   // wirft bei mehr als einem Wert
        var top = Assert.Single(doc.RootElement.EnumerateObject().ToList());
        Assert.Equal("hookSpecificOutput", top.Name);
        Assert.Equal(["hookEventName", "additionalContext"], top.Value.EnumerateObject().Select(p => p.Name));
        Assert.Equal(eventName, top.Value.GetProperty("hookEventName").GetString());
        var context = top.Value.GetProperty("additionalContext").GetString();
        Assert.False(string.IsNullOrEmpty(context));
        Assert.True(context.Length <= HandoverRoutine.MaxContextChars, $"{context.Length} Zeichen");
        Assert.Equal(HandoverRoutine.Output(eventName, context), run.Stdout);
        return context;
    }

    private static string[] LogLines(string session) =>
        Directory.GetFiles(session, "cockpit-handover-*.log").Order(StringComparer.Ordinal)
            .SelectMany(f => File.ReadAllLines(f, Encoding.UTF8)).ToArray();

    private string[] LogLines() => LogLines(_session);

    // ---------- Hinweis ----------

    [Fact]
    public async Task Report_Hinweis_genau_ein_Objekt()
    {
        WriteRoutine(Routine(31));
        var run = await RunAsync([RoutinePath], Hook("PostToolUse"));
        var context = Context(run, "PostToolUse");
        Assert.Contains(HandoverDefaults.CockpitFolder + "/", context, StringComparison.Ordinal);   // Bericht relativ zum Projekt

        Assert.True(File.Exists(StatePath));
        var state = HandoverState.TryParse(File.ReadAllBytes(StatePath));
        Assert.Equal(["report"], Assert.IsType<HandoverSessionState>(state.For(Sid)).Asked);

        var line = Assert.Single(LogLines());
        Assert.EndsWith(" INFO Hinweis report (PostToolUse, Sitzung 7fa50d5a, 31 %).", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sprache_aus_routine_json()
    {
        WriteRoutine(Routine(_session, _project, _folder, 31, "en"));
        var english = Context(await RunAsync([RoutinePath], Hook("PostToolUse")), "PostToolUse");
        var (session, project, folder) = Layout(Path.Combine(_root, "Deutsch"));
        var routinePath = Path.Combine(session, HandoverDefaults.RoutineFileName);
        File.WriteAllBytes(routinePath, Routine(session, project, folder, 31, "de").ToJson());
        var german = Context(await FinishAsync(Start([routinePath], project), Hook("PostToolUse")), "PostToolUse");

        using (UiText.Use(UiLanguage.En)) Assert.StartsWith(HandoverTexts.Current.Prefix, english, StringComparison.Ordinal);
        using (UiText.Use(UiLanguage.De)) Assert.StartsWith(HandoverTexts.Current.Prefix, german, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Zwei_parallele_Aufrufe_ein_Hinweis()
    {
        for (var round = 0; round < 5; round++)
        {
            var (session, project, folder) = Layout(Path.Combine(_root, "Lauf " + round));
            var routinePath = Path.Combine(session, HandoverDefaults.RoutineFileName);
            File.WriteAllBytes(routinePath, Routine(session, project, folder, 41).ToJson());
            var input = Hook("PostToolUse");
            var a = Start([routinePath], project);
            var b = Start([routinePath], project);
            await Task.Delay(300);   // beide warten auf stdin; die Eingabe geht danach fast gleichzeitig hinaus
            var runs = await Task.WhenAll(FinishAsync(a, input), FinishAsync(b, input));
            foreach (var run in runs)
            {
                Assert.Equal(0, run.ExitCode);
                Assert.Equal("", run.Stderr);
            }
            var hint = Assert.Single(runs, r => r.Stdout.Length > 0);
            Context(hint, "PostToolUse");
        }
    }

    [Fact]
    public async Task Nur_erlaubte_Dateien()
    {
        WriteRoutine(Routine(31));
        Context(await RunAsync([RoutinePath], Hook("PostToolUse")), "PostToolUse");
        WriteRoutine(Routine(41));
        Context(await RunAsync([RoutinePath], Hook("PostToolUse")), "PostToolUse");   // ersetzt den vorhandenen Zustand

        var names = Directory.GetFileSystemEntries(_session, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(_session, p)).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(3, names.Count);
        Assert.Contains(HandoverDefaults.RoutineFileName, names);
        Assert.Contains(HandoverDefaults.StateFileName, names);
        Assert.Single(names, n => LogName().IsMatch(n));
        // Projekt (Arbeitsordner des Programms) unberührt: nur der leere Berichtsordner aus dem Aufbau.
        Assert.Empty(Directory.GetFiles(_project, "*", SearchOption.AllDirectories));
    }

    [Fact]   // Zustand nur schreiben, wenn er sich gegenüber dem gelesenen ändert
    public async Task Ruhiger_Aufruf_schreibt_keinen_Zustand()
    {
        WriteRoutine(Routine(29));
        AssertSilent(await RunAsync([RoutinePath], Hook("PostToolUse")));   // unter report: none
        Assert.False(File.Exists(StatePath));
        File.WriteAllText(StatePath, "kaputt");                             // gilt als leer und bleibt bis zur nächsten Änderung
        AssertSilent(await RunAsync([RoutinePath], Hook("UserPromptSubmit")));
        Assert.Equal("kaputt", File.ReadAllText(StatePath));
        Assert.Empty(LogLines());
    }

    // ---------- stumm ----------

    [Fact]
    public async Task Kaputtes_stdin_Exit_0_ohne_Ausgabe()
    {
        WriteRoutine(Routine(46));
        var garbage = new byte[4096];
        new Random(5).NextBytes(garbage);
        byte[][] inputs = ["{"u8.ToArray(), [], garbage];
        foreach (var input in inputs)
            AssertSilent(await RunAsync([RoutinePath], input));
        Assert.False(File.Exists(StatePath));
        Assert.Empty(LogLines());
    }

    [Fact]
    public async Task Ohne_Argument_Exit_0_ohne_Ausgabe()
    {
        WriteRoutine(Routine(46));
        // Eine gültige routine.json auch im Arbeitsordner: ein relativer Pfad gilt nie (das Programm schriebe sonst ins Projekt).
        var projectRoutine = Path.Combine(_project, HandoverDefaults.RoutineFileName);
        File.WriteAllBytes(projectRoutine, Routine(_session, _project, _folder, 46).ToJson());
        var input = Hook("PostToolUse", padding: 1024 * 1024);   // größer als das Rohr: ohne Lesen bräche das Schreiben
        string[][] variants = [[], [RoutinePath, "x"], [HandoverDefaults.RoutineFileName], [""]];
        foreach (var args in variants)
            AssertSilent(await RunAsync(args, input));
        Assert.False(File.Exists(StatePath));
        Assert.Equal([projectRoutine], Directory.GetFiles(_project, "*", SearchOption.AllDirectories));
        Assert.Empty(LogLines());
    }

    [Fact]
    public async Task Ohne_routine_json_stumm()
    {
        AssertSilent(await RunAsync([RoutinePath], Hook("PostToolUse")));
        Assert.Empty(Directory.GetFileSystemEntries(_session));
    }

    [Fact]
    public async Task Fremde_version_stumm()
    {
        WriteRoutine(Routine(46) with { Version = 2 });
        AssertSilent(await RunAsync([RoutinePath], Hook("PostToolUse")));
        Assert.False(File.Exists(StatePath));
        Assert.Empty(LogLines());
    }

    [Fact]
    public async Task Routine_false_stumm()
    {
        WriteRoutine(Routine(46) with { Routine = false });
        AssertSilent(await RunAsync([RoutinePath], Hook("PostToolUse")));
        AssertSilent(await RunAsync([RoutinePath], Hook("SessionStart", source: "compact")));
        Assert.False(File.Exists(StatePath));
        Assert.Empty(LogLines());   // ruhiger Aufruf ohne Zeile
    }

    [Fact]
    public async Task Mit_CLAUDE_JOB_DIR_stumm()
    {
        WriteRoutine(Routine(46));
        var env = new Dictionary<string, string> { ["CLAUDE_JOB_DIR"] = Path.Combine(_root, "job") };
        AssertSilent(await RunAsync([RoutinePath], Hook("PostToolUse"), env));
        Assert.False(File.Exists(StatePath));
        Assert.Empty(LogLines());
    }

    [Fact]
    public async Task Fremde_pid_stumm()
    {
        // Nummer eines beendeten Prozesses: frei oder neu vergeben (dann mit anderer Startzeit).
        var startedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var ended = await FinishAsync(Start([], _project), []);
        WriteRoutine(Routine(46) with { CockpitPid = ended.Pid, CockpitStartedMs = startedMs });
        AssertSilent(await RunAsync([RoutinePath], Hook("PostToolUse")));
        Assert.False(File.Exists(StatePath));
        var line = Assert.Single(LogLines());
        Assert.EndsWith(" INFO Stumm cockpit-gone.", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Startzeit_weicht_ab_stumm()
    {
        WriteRoutine(Routine(46) with { CockpitStartedMs = OwnStartMs() - 5000 });
        AssertSilent(await RunAsync([RoutinePath], Hook("PostToolUse")));
        Assert.False(File.Exists(StatePath));
        var line = Assert.Single(LogLines());
        Assert.EndsWith(" INFO Stumm cockpit-gone.", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Subagent_stumm()
    {
        WriteRoutine(Routine(46));
        AssertSilent(await RunAsync([RoutinePath], Hook("PostToolUse", agentId: "a1")));
        Assert.False(File.Exists(StatePath));
        Assert.Empty(LogLines());
    }

    [Fact]
    public async Task Stdin_über_16_MiB_stumm_Exit_0()
    {
        WriteRoutine(Routine(46));
        var baseLength = Hook("PostToolUse").Length;
        var exact = Hook("PostToolUse", padding: HandoverFiles.MaxStdinBytes - baseLength);
        Assert.Equal(HandoverFiles.MaxStdinBytes, exact.Length);
        Context(await RunAsync([RoutinePath], exact), "PostToolUse");   // genau 16 MiB gelten noch

        File.Delete(StatePath);
        var over = Hook("PostToolUse", padding: HandoverFiles.MaxStdinBytes - baseLength + 1);
        AssertSilent(await RunAsync([RoutinePath], over));
        Assert.False(File.Exists(StatePath));
        Assert.EndsWith(" INFO Stumm too-large.", LogLines()[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Belegter_Mutex_stumm()
    {
        WriteRoutine(Routine(46));
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            // Nehmen und Freigeben auf demselben Thread; der Test wartet derweil asynchron auf das Programm.
            using var mutex = new Mutex(false, HandoverFiles.MutexName(_session));
            mutex.WaitOne();
            held.Set();
            release.Wait();
            mutex.ReleaseMutex();
        }) { IsBackground = true };
        holder.Start();
        Assert.True(held.Wait(Wait));
        Run run;
        try
        {
            run = await RunAsync([RoutinePath], Hook("PostToolUse"));
        }
        finally
        {
            release.Set();
            holder.Join(Wait);
        }
        AssertSilent(run);
        Assert.False(File.Exists(StatePath));
        var line = Assert.Single(LogLines());
        Assert.EndsWith(" INFO Stumm busy (PostToolUse, Sitzung 7fa50d5a).", line, StringComparison.Ordinal);
    }

    // ---------- Protokoll ----------

    [Fact]
    public async Task Protokoll_nur_Codes()
    {
        File.WriteAllText(Path.Combine(_folder, "2026-12-20_1000-abcdef12.md"), "Bericht");   // offener Bericht → Zeiger
        var contexts = new List<string>();
        WriteRoutine(Routine(null));
        contexts.Add(Context(await RunAsync([RoutinePath], Hook("SessionStart", source: "startup")), "SessionStart"));
        foreach (var percent in new[] { 31, 36, 41 })   // report, remind, switch
        {
            WriteRoutine(Routine(percent));
            contexts.Add(Context(await RunAsync([RoutinePath], Hook("PostToolUse")), "PostToolUse"));
        }
        contexts.Add(Context(await RunAsync([RoutinePath], Hook("SessionStart", source: "compact")), "SessionStart"));
        AssertSilent(await RunAsync([RoutinePath], new byte[HandoverFiles.MaxStdinBytes + 1]));
        WriteRoutine(Routine(41) with { CockpitStartedMs = OwnStartMs() - 5000 });
        AssertSilent(await RunAsync([RoutinePath], Hook("PostToolUse")));

        var codes = typeof(HandoverCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToHashSet(StringComparer.Ordinal);
        string prefix;
        using (UiText.Use(UiLanguage.De)) prefix = HandoverTexts.Current.Prefix;
        var seen = new List<string>();
        foreach (var line in LogLines())
        {
            var m = LineFormat().Match(line);
            Assert.True(m.Success, line);
            var code = m.Groups["code"].Value;
            Assert.Contains(code, codes);
            seen.Add(code);
            if (m.Groups["detail"].Success)
                foreach (var part in m.Groups["detail"].Value.Split(", "))
                    Assert.Matches(DetailPart(), part);
            foreach (var forbidden in new[] { _root, _project, _session, _folder, ".md", HandoverDefaults.CockpitFolder, "abcdef12", prefix })
                Assert.DoesNotContain(forbidden, line, StringComparison.OrdinalIgnoreCase);
            foreach (var context in contexts)
                Assert.DoesNotContain(context, line, StringComparison.Ordinal);
        }
        Assert.Equal(["pointer", "report", "remind", "switch", "compact", "too-large", "cockpit-gone"], seen);
    }

    [GeneratedRegex(@"^cockpit-handover-[0-9]{4}-[0-9]{2}-[0-9]{2}\.log$")]
    private static partial Regex LogName();

    // Zeile wie McpLog: Ortszeit, [pid], Stufe, dann „Hinweis|Stumm|Fehler ‹Code›“ und wahlweise Einzelheiten in Klammern.
    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3} \[[0-9]+\] (INFO|FEHLER) (Hinweis|Stumm|Fehler) (?<code>[a-z-]+)(?: \((?<detail>[^()]+)\))?\.$")]
    private static partial Regex LineFormat();

    // Einzelheiten nur: Ereignis, Kurzkennung der Sitzung (höchstens 8 Zeichen), Prozent, Typname einer Ausnahme.
    [GeneratedRegex(@"^(SessionStart|UserPromptSubmit|PostToolUse|Sitzung [A-Za-z0-9-]{1,8}|[0-9]{1,3} %|[A-Za-z]+Exception)$")]
    private static partial Regex DetailPart();

    // ---------- Veröffentlichte exe ----------

    public const string PublishedExeVariable = "COCKPIT_HANDOVER_PUBLISHED_EXE";

    [PublishedHandoverExeFact]
    public async Task Veroeffentlichte_exe_ohne_Laufzeit()
    {
        // NativeAOT: keine .dll, runtimeconfig.json oder deps.json daneben; derselbe Aufruf wie Report_Hinweis_genau_ein_Objekt.
        var exe = Environment.GetEnvironmentVariable(PublishedExeVariable)!;
        Assert.True(File.Exists(exe), exe);
        var dir = Path.GetDirectoryName(exe)!;
        foreach (var rest in new[] { "cockpit-handover.dll", "cockpit-handover.runtimeconfig.json", "cockpit-handover.deps.json" })
            Assert.False(File.Exists(Path.Combine(dir, rest)), $"nicht ausliefern: {rest}");
        WriteRoutine(Routine(31));
        var run = await FinishAsync(Start([RoutinePath], _project, exe: exe), Hook("PostToolUse"));
        Assert.Contains(HandoverDefaults.CockpitFolder + "/", Context(run, "PostToolUse"), StringComparison.Ordinal);
        Assert.True(File.Exists(StatePath));
        Assert.Single(LogLines());
    }
}

/// <summary>Übersprungen ohne <c>COCKPIT_HANDOVER_PUBLISHED_EXE</c>.</summary>
public sealed class PublishedHandoverExeFactAttribute : FactAttribute
{
    public PublishedHandoverExeFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(HandoverExeTests.PublishedExeVariable)))
            Skip = $"Nur mit {HandoverExeTests.PublishedExeVariable}=<Pfad der veröffentlichten cockpit-handover.exe> (Task 5, Teil B).";
    }
}
