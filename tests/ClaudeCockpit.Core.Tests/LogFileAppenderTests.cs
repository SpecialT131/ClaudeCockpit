// LogFileAppenderTests.cs – gleichzeitiges Anhängen mehrerer unabhängiger Schreiber an eine Protokolldatei
// Zweck: Belegt, dass LogFileAppender keine Zeile überschreibt (mehrere Handles bilden mehrere Prozesse nach);
//        der alte Weg (FileMode.Append mit FileAccess.Write) verliert dabei Zeilen. Dieser Nachweis (OldWayLosesLines) misst
//        ein Zeitverhalten – der Fehler ist ein Wettlauf – und läuft nur mit COCKPIT_LOG_KOLLISION=1 (sonst übersprungen,
//        auch im Gate; Muster ArtefaktLeistungFact).
// Stand: 2026-11-22
using System.IO;
using System.Text;
using ClaudeCockpit.Core.Logging;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class LogFileAppenderTests : IDisposable
{
    private const int Writers = 8;
    private const int LinesEach = 500;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "logappender-" + Guid.NewGuid().ToString("N"));

    public LogFileAppenderTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string Line(int writer, int n) => $"2026-11-22 12:00:00.000 [{writer}] INFO Zeile {n:D5} {new string('x', 40)}\n";

    private static void RunWriters(Action<int, byte[]> append)
    {
        var tasks = Enumerable.Range(0, Writers).Select(w => new Thread(() =>
        {
            for (var n = 0; n < LinesEach; n++) append(w, Encoding.UTF8.GetBytes(Line(w, n)));
        })).ToList();
        foreach (var t in tasks) t.Start();
        foreach (var t in tasks) t.Join();
    }

    private static void AssertComplete(string path)
    {
        var lines = File.ReadAllLines(path);
        var expected = new HashSet<string>();
        for (var w = 0; w < Writers; w++) for (var n = 0; n < LinesEach; n++) expected.Add(Line(w, n).TrimEnd('\n'));
        Assert.Equal(Writers * LinesEach, lines.Length);
        Assert.True(expected.SetEquals(lines));
    }

    [Fact]
    public void ConcurrentWritersLoseNoLine()
    {
        var path = Path.Combine(_folder, "neu.log");
        RunWriters((_, bytes) => Assert.True(LogFileAppender.TryAppend(path, bytes)));
        AssertComplete(path);
    }

    [LogKollisionFact]
    public void OldWayLosesLines()
    {
        var path = Path.Combine(_folder, "alt.log");
        RunWriters((_, bytes) =>
        {
            using var s = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            s.Write(bytes);
        });
        Assert.True(File.ReadAllLines(path).Length < Writers * LinesEach, "Der alte Weg verlor diesmal keine Zeile.");
    }

    [Fact]
    public void FailureDoesNotThrow()
    {
        Assert.False(LogFileAppender.TryAppend(Path.Combine(_folder, "gibtsnicht", "x.log"), "a"u8));
    }
}

/// <summary>Übersprungen ohne <c>COCKPIT_LOG_KOLLISION=1</c> (Muster ArtefaktLeistungFact).</summary>
public sealed class LogKollisionFactAttribute : FactAttribute
{
    public LogKollisionFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("COCKPIT_LOG_KOLLISION") != "1")
            Skip = "Zeitabhängiger Nachweis des alten Wegs nur mit COCKPIT_LOG_KOLLISION=1.";
    }
}
