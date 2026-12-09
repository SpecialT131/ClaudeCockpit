// TestSupport.cs – Hilfen für die Pty-Tests: Temp-Ordner, Mitschnitt einer PtySession, VT-Sequenzen entfernen
// Stand: 2026-11-10
using System.Text;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Pty.Tests;

internal sealed class TempDir : IDisposable
{
    public TempDir() => Directory.CreateDirectory(Root);
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "cockpit-pty-tests-" + Guid.NewGuid().ToString("N"));
    public string Combine(params string[] parts) => Path.Combine([Root, .. parts]);
    public void Dispose()
    {
        try { Directory.Delete(Root, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Schneidet Output und Exited einer <see cref="PtySession"/> mit.</summary>
internal sealed class PtyRecorder
{
    private readonly Lock _gate = new();
    private readonly MemoryStream _bytes = new();
    private readonly TaskCompletionSource<int> _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _outputCount;
    private int _outputCountAtExit = -1;
    private int _exitedCount;
    private string _textAtExit = "";

    /// <summary>Abonnieren – vor <see cref="PtySession.Run"/> aufrufen.</summary>
    public void Attach(PtySession session)
    {
        session.Output += OnOutput;
        session.Exited += OnExited;
    }

    /// <summary>Gesamte Ausgabe, UTF-8 dekodiert.</summary>
    public string Text
    {
        get { lock (_gate) return Decode(); }
    }

    /// <summary>Ausgabe ohne Steuersequenzen.</summary>
    public string PlainText => Vt.Strip(Text);

    /// <summary>Was bis zum Aufruf von Exited gelesen war, ohne Steuersequenzen.</summary>
    public string PlainTextAtExit
    {
        get { lock (_gate) return Vt.Strip(_textAtExit); }
    }

    public int OutputCount
    {
        get { lock (_gate) return _outputCount; }
    }

    public int ExitedCount => Volatile.Read(ref _exitedCount);

    /// <summary>Zahl der Output-Aufrufe nach Exited (Vertrag: 0).</summary>
    public int OutputsAfterExit
    {
        get { lock (_gate) return _outputCountAtExit < 0 ? 0 : _outputCount - _outputCountAtExit; }
    }

    /// <summary>Wartet höchstens <paramref name="limit"/> auf Exited und liefert den Exit-Code.</summary>
    public async Task<int> WaitForExitAsync(TimeSpan limit)
    {
        var first = await Task.WhenAny(_exited.Task, Task.Delay(limit));
        Assert.True(first == _exited.Task,
            $"Exited kam nicht binnen {limit.TotalSeconds:0.#} s. Ausgabe: {Vt.Visible(Text)}");
        return await _exited.Task;
    }

    /// <summary>Wartet höchstens <paramref name="limit"/>, bis der sichtbare Text die Bedingung erfüllt.</summary>
    public async Task WaitForAsync(Func<string, bool> condition, TimeSpan limit, string what)
    {
        var deadline = DateTime.UtcNow + limit;
        while (!condition(PlainText))
        {
            Assert.True(DateTime.UtcNow < deadline,
                $"{what} kam nicht binnen {limit.TotalSeconds:0.#} s. Ausgabe: {Vt.Visible(Text)}");
            await Task.Delay(25);
        }
    }

    private void OnOutput(ReadOnlyMemory<byte> data)
    {
        lock (_gate)
        {
            _bytes.Write(data.Span);
            _outputCount++;
        }
    }

    private void OnExited(int code)
    {
        lock (_gate)
        {
            _outputCountAtExit = _outputCount;
            _textAtExit = Decode();
        }
        Interlocked.Increment(ref _exitedCount);
        _exited.TrySetResult(code);
    }

    private string Decode() => Encoding.UTF8.GetString(_bytes.GetBuffer(), 0, (int)_bytes.Length);
}

/// <summary>Steuersequenzen entfernen bzw. sichtbar machen.</summary>
internal static partial class Vt
{
    /// <summary>Entfernt OSC (bis BEL oder ST), CSI und zweistellige ESC-Folgen.</summary>
    public static string Strip(string text) => TwoChar().Replace(Csi().Replace(Osc().Replace(text, ""), ""), "");

    /// <summary>Zeilen des sichtbaren Texts, rechts ohne Leerraum.</summary>
    public static IReadOnlyList<string> Lines(string text) =>
        Strip(text).Split(['\r', '\n']).Select(line => line.TrimEnd()).ToArray();

    /// <summary>Für Meldungen: ESC als „␛“, Steuerzeichen als \xNN.</summary>
    public static string Visible(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c == '\u001b') result.Append('␛');
            else if (c is '\r') result.Append("\\r");
            else if (c is '\n') result.Append("\\n");
            else if (char.IsControl(c)) result.Append($"\\x{(int)c:X2}");
            else result.Append(c);
        }
        return result.ToString();
    }

    [GeneratedRegex(@"\u001b\][^\u0007\u001b]*(?:\u0007|\u001b\\)")]
    private static partial Regex Osc();

    [GeneratedRegex(@"\u001b\[[0-?]*[ -/]*[@-~]")]
    private static partial Regex Csi();

    [GeneratedRegex(@"\u001b[ -~]")]
    private static partial Regex TwoChar();
}

/// <summary>Das Probeprogramm <c>tests/ConsoleProbe</c>: Pfad, Befehlszeile, Auswertung der Ausgabe.</summary>
internal static partial class Probe
{
    internal const string Configuration =
#if DEBUG
        "Debug";
#else
        "Release";
#endif

    /// <summary>
    /// <c>tests\ConsoleProbe\bin\&lt;Konfiguration&gt;\net10.0-windows\ConsoleProbe.exe</c>, vom Ordner der
    /// <c>ClaudeCockpit.slnx</c> aus. Die Probe hat keine RID; die Pty-Tests liegen dagegen unter
    /// <c>…\win-x64\</c>, deshalb wird der Lösungsordner durch Aufsteigen gesucht.
    /// </summary>
    public static string ProbePath()
    {
        var root = SolutionRoot();
        var path = Path.Combine(root, "tests", "ConsoleProbe", "bin", Configuration, "net10.0-windows", "ConsoleProbe.exe");
        Assert.True(File.Exists(path), $"ConsoleProbe.exe fehlt: {path} (Projekt tests/ConsoleProbe gebaut?)");
        return path;
    }

    /// <summary>Befehlszeile für <see cref="PtyStartInfo.CommandLine"/>: Probe mit diesen Argumenten.</summary>
    public static string CommandLine(params string[] args) => WindowsCommandLine.Build(ProbePath(), args);

    /// <summary>Die „IN …“-Zeilen im sichtbaren Text, je Zeile die Hex-Einheiten.</summary>
    /// <remarks>Gesucht wird mit einem Muster statt zeilenweise: Setzte die ConPTY den Cursor per CSI statt
    /// per Zeilenumbruch, stünden nach <see cref="Vt.Strip"/> zwei Zeilen direkt hintereinander.</remarks>
    public static IReadOnlyList<IReadOnlyList<string>> InputLines(string plainText) =>
        InputLine().Matches(plainText)
            .Select(m => (IReadOnlyList<string>)m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToArray();

    /// <summary>Ob die Einheiten aller „IN …“-Zeilen hintereinander die Folge <paramref name="hex"/>
    /// enthalten – auch über Zeilengrenzen hinweg.</summary>
    public static bool ContainsSequence(string plainText, string hex) =>
        (" " + string.Join(" ", InputLines(plainText).SelectMany(line => line)) + " ").Contains(" " + hex + " ");

    /// <summary>Die „IN …“-Zeilen für Meldungen, durch „ | “ getrennt.</summary>
    public static string DescribeInput(string plainText) =>
        string.Join(" | ", InputLines(plainText).Select(line => "IN " + string.Join(" ", line)));

    /// <summary>Ordner der <c>ClaudeCockpit.slnx</c> (auch für den Weiterleiter der Statuszeile,
    /// StatusLineForwarderProcessTests).</summary>
    internal static string SolutionRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ClaudeCockpit.slnx"))) return dir.FullName;
        }
        throw new InvalidOperationException($"ClaudeCockpit.slnx nicht gefunden über {AppContext.BaseDirectory}");
    }

    // Bewusst ohne Wortgrenze vor „IN“: Nach Vt.Strip können zwei Zeilen
    // direkt aneinanderstoßen; \b oder ein Ausschluss von Buchstaben
    // davor verlöre genau diese Zeilen. Fremdtext mit „IN“ und Hex-Einheiten dahinter schreibt die Probe nicht.
    [GeneratedRegex(@"IN((?: [0-9a-f]{2,4})+)")]
    private static partial Regex InputLine();
}
