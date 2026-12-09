// ClaudeTaskProbeFocusTests.cs – Modus focus des Prüfprogramms claude-task-probe.exe in der gebündelten ConPTY
// Stand: 2026-11-22
using System.Text.Json;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Pty.Native;
using Xunit.Abstractions;

namespace ClaudeCockpit.Pty.Tests;

public sealed class ClaudeTaskProbeFocusTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    /// <summary>win32-input-mode Strg links gedrückt (Vk 17, Sc 29, LEFT_CTRL_PRESSED 0x8) und losgelassen.</summary>
    private const string Win32CtrlDown = "\u001b[17;29;0;1;8;1_";
    private const string Win32CtrlUp = "\u001b[17;29;0;0;0;1_";

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Focus_in_der_ConPTY_Anforderung_durch_Fokusmeldungen_und_Strg_kommen_an()
    {
        var exe = CopyProbe(_dir.Combine("probe"));
        var folder = Path.GetDirectoryName(exe)!;
        File.WriteAllText(Path.Combine(folder, "mode.txt"), "focus:6");
        var focusLog = Path.Combine(folder, "focus.jsonl");

        var api = ConPtyApi.Load(AppContext.BaseDirectory, preferBundled: true);
        Assert.True(api.Variant.Bundled, $"Der Test braucht die gebündelte ConPTY, aktiv: {api.Variant.Description}");
        var environment = ChildEnvironment.Build(ChildEnvironment.FromCurrentProcess(), emulateWindowsTerminal: true, Guid.NewGuid);
        var recorder = new PtyRecorder();
        await using var session = PtySession.Start(
            new PtyStartInfo(WindowsCommandLine.Build(exe, ["--settings", "pruef.json"]), _dir.Root, environment, 200, 30), api);
        recorder.Attach(session);
        session.Run();
        try
        {
            await recorder.WaitForAsync(text => text.Contains("claude-task-probe (focus)"), Limit, "Die Bereitzeile des Prüfprogramms");
            await recorder.WaitForAsync(_ => recorder.Text.Contains("\u001b[?1004h"), TimeSpan.FromSeconds(3),
                "Die Anforderung der Fokusmeldungen ESC[?1004h in der Ausgabe der ConPTY");

            session.Write("\u001b[I");
            await WaitForAsync(() => Entries(focusLog).Any(e => Kind(e) == "focus" && e.GetProperty("in").GetBoolean()),
                "Fokusmeldung „in“ in focus.jsonl", focusLog);
            session.Write("\u001b[O");
            await WaitForAsync(() => Entries(focusLog).Any(e => Kind(e) == "focus" && !e.GetProperty("in").GetBoolean()),
                "Fokusmeldung „out“ in focus.jsonl", focusLog);
            session.Write(Win32CtrlDown + Win32CtrlUp);
            await WaitForAsync(() => Keys(focusLog, 17).Count >= 2, "Strg gedrückt und losgelassen (vk 17) in focus.jsonl", focusLog);

            var code = await recorder.WaitForExitAsync(Limit);
            Assert.Equal(0, code);
            var focus = Entries(focusLog).Where(e => Kind(e) == "focus").Select(e => e.GetProperty("in").GetBoolean()).ToArray();
            Assert.Equal([true, false], focus);
            var ctrl = Keys(focusLog, 17);
            Assert.Equal([true, false], ctrl.Select(e => e.GetProperty("down").GetBoolean()).ToArray());
            Assert.All(Entries(focusLog), e => Assert.True(e.GetProperty("pid").GetInt32() > 0));
        }
        finally
        {
            output.WriteLine("Ausgabe der ConPTY: " + Vt.Visible(recorder.Text));
            output.WriteLine("focus.jsonl: " + ReadShared(focusLog));
        }
    }

    private static string? Kind(JsonElement e) => e.GetProperty("kind").GetString();

    private static List<JsonElement> Keys(string path, int vk) =>
        Entries(path).Where(e => Kind(e) == "key" && e.GetProperty("vk").GetInt32() == vk).ToList();

    /// <summary>Zeilen von focus.jsonl.</summary>
    private static List<JsonElement> Entries(string path) =>
        ReadShared(path).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.StartsWith('{'))
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToList();

    /// <summary>Inhalt von focus.jsonl; das Programm schreibt unter exklusiver Sperre (FileShare.None), deshalb mit
    /// Wiederholung; fehlt die Datei: leer.</summary>
    private static string ReadShared(string path)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                if (!File.Exists(path)) return "";
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (IOException) when (i < 40)
            {
                Thread.Sleep(25);
            }
        }
    }

    private static async Task WaitForAsync(Func<bool> condition, string what, string path)
    {
        var deadline = DateTime.UtcNow + Limit;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline,
                $"{what} kam nicht binnen {Limit.TotalSeconds:0} s. focus.jsonl: {ReadShared(path)}");
            await Task.Delay(25);
        }
    }

    /// <summary>Kopiert die Ausgabe von tests/ClaudeTaskProbe (bin\‹Konfiguration›\net10.0\win-x64) nach
    /// <paramref name="target"/>; liefert den Pfad der kopierten exe (mode.txt und focus.jsonl liegen daneben).</summary>
    private static string CopyProbe(string target)
    {
        var source = Path.Combine(Probe.SolutionRoot(), "tests", "ClaudeTaskProbe", "bin", Probe.Configuration, "net10.0", "win-x64");
        var exe = Path.Combine(source, "claude-task-probe.exe");
        Assert.True(File.Exists(exe), $"claude-task-probe.exe fehlt: {exe} (Projekt tests/ClaudeTaskProbe gebaut?)");
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source, "claude-task-probe.*"))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        return Path.Combine(target, "claude-task-probe.exe");
    }
}
