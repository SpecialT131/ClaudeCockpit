// CentralTalksSourceTests.cs – Quelltext-Tests der Suche in Gesprächen im Host der Zentrale (App)
// Stand: 2026-11-23
using System.Text.RegularExpressions;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class CentralTalksSourceTests
{
    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    private static string AppDir() => Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App");

    private static string App(params string[] parts) => File.ReadAllText(Path.Combine([AppDir(), .. parts]));

    /// <summary>Quelltext ohne Zeilenkommentare (Kommentare dürfen die Namen nennen).</summary>
    private static string Code(string text) => LineComment().Replace(text, "");

    /// <summary>Rumpf der Methode, deren Kopf <paramref name="head"/> enthält: bis zur nächsten Zeile, die mit vier Leerzeichen und
    /// einem Zugriffswort oder „///“ beginnt.</summary>
    private static string Body(string text, string head)
    {
        var from = text.IndexOf(head, StringComparison.Ordinal);
        Assert.True(from >= 0, $"„{head}“ nicht gefunden");
        var next = Regex.Match(text[(from + head.Length)..], @"\n    (private|public|internal|///)");
        return next.Success ? text.Substring(from, head.Length + next.Index) : text[from..];
    }

    [Fact]
    public void Suche_in_Gespraechen_hat_ihren_Weg_im_Router()
    {
        var router = Code(App("CentralWindow.xaml.cs"));
        Assert.Matches(@"case ArchiveSearchRequest \w+:\s*\n\s*SearchTalks\(\w+\);", router);
        Assert.DoesNotContain("kommt mit der Suche in Gesprächen", router);
    }

    [Fact]
    public void Suche_nur_auf_dem_Thread_Pool_nur_lesend_und_mit_Ticket()
    {
        var talks = Code(App("CentralWindow.Talks.cs"));
        var search = Body(talks, "private void SearchTalks(");
        Assert.Contains("WindowState.Minimized", search);
        Assert.Contains("Suche in Gesprächen: verworfen (minimiert).", search);
        Assert.Contains("StopTalks()", search);   // die laufende Suche wird abgebrochen, bevor die neue beginnt

        var run = Body(talks, "private async Task RunTalksAsync(");
        var pool = run.IndexOf("Task.Run(", StringComparison.Ordinal);
        Assert.True(pool >= 0, "keine Arbeit auf dem Thread-Pool");
        Assert.True(run.IndexOf("ArchivePlaces(", StringComparison.Ordinal) > pool, "Orte nicht auf dem Thread-Pool gelesen");
        Assert.True(run.IndexOf("CentralTalks.SearchPlaces(", StringComparison.Ordinal) > pool, "Suche nicht auf dem Thread-Pool");
        Assert.Contains("ticket != _talksTicket", run);           // nur mit gültigem Ticket eine Antwort
        Assert.Contains("_talkSessions.Remember(", run);         // die Sitzungen der gezeigten Seite
        Assert.Contains("HostMessages.CentralTalks(", run);

        var stop = Body(talks, "private void StopTalks(");
        Assert.Contains("_talksTicket++", stop);
        Assert.Contains(".Cancel()", stop);

        // Minimieren beendet die laufende Suche (aus UpdateStages bei jedem Wechsel des Fensterzustands).
        Assert.Contains("UpdateTalksStage();", Body(Code(App("CentralWindow.Sessions.cs")), "private void UpdateStages("));
        Assert.Contains("StopTalks()", Body(talks, "private void UpdateTalksStage("));

        // Die Zentrale öffnet nie einen Ort mit Sperre (nur OpenReadOnly, in Core).
        foreach (var file in Directory.EnumerateFiles(AppDir(), "CentralWindow*.cs"))
            Assert.DoesNotContain("ArchiveSite.Open(", Code(File.ReadAllText(file)));
    }

    [Fact]
    public void Protokoll_der_Suche_nur_feste_Zeilen()
    {
        var talks = Code(App("CentralWindow.Talks.cs"));
        var lines = talks.Split('\n').Where(l => l.Contains("Log.", StringComparison.Ordinal)).ToList();
        Assert.True(lines.Count >= 4, $"nur {lines.Count} Protokollzeilen gefunden");
        foreach (var line in lines)
        {
            foreach (var word in new[] { "Query", "Cwd", "SessionId", "Title", "sessionId", "query", "Text", "Spots", "folder" })
                Assert.DoesNotContain(word, line);
        }
        Assert.Contains("Suche in Gesprächen: {", talks);   // „‹n› Treffer aus ‹k› von ‹m› Orten in ‹ms› ms.“
        Assert.Contains("Suche in Gesprächen: abgebrochen.", talks);
        Assert.Contains("Suche in Gesprächen: gescheitert (", talks);
    }

    [Fact]
    public void Fortsetzen_nimmt_den_Ordner_aus_dem_Treffer_nur_ohne_Ordner_der_Liste()
    {
        var resume = Body(Code(App("CentralWindow.Sessions.cs")), "private void ResumeSession(");
        // Kennt die Liste die Sitzung gar nicht oder nur ohne Ordner, gilt der Ordner aus dem Treffer; kennt sie einen, gilt ihrer.
        Assert.Contains("_book.Find(sessionId)?.Cwd is null", resume);
        Assert.DoesNotContain("_book.Find(sessionId) is null", resume);
        Assert.Contains("_talkSessions.CwdOf(sessionId)", resume);
        Assert.Contains("ResumeWithBusyAsync(type, sessionId, cwdHint", resume);
    }
}
