// Stand: 2026-12-21
using System.Text;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Handover;

namespace ClaudeCockpit.Core.Tests;

public sealed class HandoverLogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "handover-log-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string Text(string folder) =>
        string.Concat(Directory.GetFiles(folder, "cockpit-handover-*.log").Order(StringComparer.Ordinal)
            .Select(f => File.ReadAllText(f, Encoding.UTF8)));

    [Fact]
    public void Ordner_erst_bei_der_ersten_Zeile()
    {
        var folder = Path.Combine(_root, "logs ä");
        var log = new HandoverLog(folder);
        Assert.False(Directory.Exists(folder));
        log.Info("Hinweis report.");
        log.Error("Fehler error (IOException).");
        var pid = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var text = Text(folder);
        Assert.Matches(new Regex("^[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2}\\.[0-9]{3} \\[" + pid + "\\] INFO Hinweis report\\.\r\n"
                                 + "[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2}\\.[0-9]{3} \\[" + pid + "\\] FEHLER Fehler error \\(IOException\\)\\.\r\n\\z"), text);
        Assert.Matches(@"^cockpit-handover-[0-9]{4}-[0-9]{2}-[0-9]{2}\.log$", Path.GetFileName(Assert.Single(Directory.GetFiles(folder))));
    }

    [Fact]
    public void Zeilenumbrüche_werden_Leerzeichen()
    {
        var folder = Path.Combine(_root, "logs");
        new HandoverLog(folder).Info("a\r\nb\nc");
        Assert.EndsWith(" INFO a  b c\r\n", Text(folder), StringComparison.Ordinal);
        Assert.Single(Text(folder).Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void Wirft_nie_und_schreibt_nie_relativ()
    {
        Directory.CreateDirectory(_root);
        var file = Path.Combine(_root, "datei");
        File.WriteAllText(file, "x");
        new HandoverLog(file).Info("x");                                   // Ordner ist eine Datei: still
        new HandoverLog(Path.Combine(_root, "a\0b")).Info("x");             // ungültiger Pfad: still
        var relative = "handover-log-relativ-" + Guid.NewGuid().ToString("N");
        new HandoverLog(relative).Info("x");                               // relativ: nie im Arbeitsordner anlegen
        Assert.False(Directory.Exists(Path.Combine(Environment.CurrentDirectory, relative)));
        Assert.Equal("x", File.ReadAllText(file));
    }
}
