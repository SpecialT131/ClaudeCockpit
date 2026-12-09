// CentralGoneSessionsTests.cs – Tests für CentralGoneSessions („nicht mehr zu öffnen“: verwaiste Hintergrund-Sitzungen)
// Zweck: Fix-Branch „verwaiste Hintergrund-Sitzungen“. Eine Hintergrund-Sitzung mit
//        state blocked ohne Prozess gilt nur dann als nicht mehr zu öffnen, wenn zu keiner ihrer Kennungen (sessionId aus
//        claude agents, sessionId und resumeSessionId aus jobs\‹id›\state.json) ein Protokoll da ist; jeder Zweifel (Ordner,
//        Zustandsdatei, Verknüpfung, ungültige Kennung) lässt sie, wie sie war.
// Stand: 2026-11-30
using System.Diagnostics;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralGoneSessionsTests : IDisposable
{
    private const string Job = "ab0a0d31";
    private const string S1 = "ab0a0d31-4f5a-4b7c-8d9e-0f1a2b3c4d51";
    private const string S2 = "a91e3a9e-7f55-4093-9693-120322ab397b";

    private readonly TempDir _dir = new();
    private readonly string _projects;

    public CentralGoneSessionsTests()
    {
        _projects = _dir.Combine(".claude", "projects");
        Directory.CreateDirectory(Path.Combine(_projects, "C--andere"));
        WriteState($$"""{"sessionId":"{{S1}}","resumeSessionId":"{{S2}}","state":"blocked"}""");
    }

    public void Dispose() => _dir.Dispose();

    private static ClaudeAgentEntry Entry(string? id = Job, string? sessionId = S1, string? kind = "background",
        string? state = "blocked", int? pid = null) => new(id, sessionId, kind, state, pid, Cwd: @"G:\weg", Name: "Verwaist");

    private void WriteState(string json, string job = Job)
    {
        var folder = _dir.Combine(".claude", "jobs", job);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "state.json"), json);
    }

    private void WriteTranscript(string sessionId, string project = "G--weg")
    {
        var folder = Path.Combine(_projects, project);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, sessionId + ".jsonl"), "{}\n");
    }

    private bool IsGone(ClaudeAgentEntry entry) => Assert.Single(CentralGoneSessions.Mark([entry], _projects)).Gone;

    [Fact]
    public void Ohne_Prozess_und_ohne_Protokoll_nicht_mehr_zu_oeffnen()
    {
        var other = Entry("cd34ef56", "cd34ef56-4f5a-4b7c-8d9e-0f1a2b3c4d51", pid: 4444);
        var marked = CentralGoneSessions.Mark([other, Entry()], _projects);

        Assert.Equal([other, Entry() with { Gone = true }], marked);   // Reihenfolge und alle anderen Felder bleiben
    }

    [Theory]
    [InlineData(S1)]
    [InlineData(S2)]   // nach /clear oder Fortsetzen trägt das Protokoll die Kennung aus resumeSessionId (gemessen an ab0a0d31)
    public void Mit_Protokoll_einer_ihrer_Kennungen_bleibt_sie_wie_sie_war(string transcript)
    {
        WriteTranscript(transcript);
        Assert.False(IsGone(Entry()));
    }

    [Fact]
    public void Auch_ein_leeres_Protokoll_zaehlt_als_vorhanden()
    {
        Directory.CreateDirectory(Path.Combine(_projects, "G--weg"));
        File.WriteAllText(Path.Combine(_projects, "G--weg", S1 + ".jsonl"), "");
        Assert.False(IsGone(Entry()));
    }

    [Fact]
    public void Nur_blocked_im_Hintergrund_ohne_Prozess_mit_gueltigen_Kennungen()
    {
        Assert.False(IsGone(Entry(pid: 4444)));
        Assert.False(IsGone(Entry(state: "working")));
        Assert.False(IsGone(Entry(state: "done")));
        Assert.False(IsGone(Entry(state: null)));
        Assert.False(IsGone(Entry(kind: "interactive")));
        Assert.False(IsGone(Entry(kind: null)));
        Assert.False(IsGone(Entry(id: null)));
        Assert.False(IsGone(Entry(id: @"..\x")));
        Assert.False(IsGone(Entry(sessionId: null)));
        Assert.False(IsGone(Entry(sessionId: "keine-guid")));
    }

    [Theory]
    [InlineData("kein json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"sessionId":5}""")]
    [InlineData("""{"resumeSessionId":"kaputt"}""")]
    [InlineData("""{"sessionId":"cd34ef56-4f5a-4b7c-8d9e-0f1a2b3c4d51"}""")]   // nennt die Kennung der Liste nicht: eine andere Sitzung
    public void Unlesbare_oder_fremde_Zustandsdatei_heisst_unbekannt(string json)
    {
        WriteState(json);
        Assert.False(IsGone(Entry()));
    }

    [Fact]
    public void Fehlende_oder_zu_grosse_Zustandsdatei_heisst_unbekannt()
    {
        var file = _dir.Combine(".claude", "jobs", Job, "state.json");
        File.WriteAllText(file, $$"""{"sessionId":"{{S1}}","x":"{{new string('x', (int)CentralGoneSessions.MaxStateBytes)}}"}""");
        Assert.False(IsGone(Entry()));
        File.Delete(file);
        Assert.False(IsGone(Entry()));
        Directory.Delete(_dir.Combine(".claude", "jobs"), recursive: true);
        Assert.False(IsGone(Entry()));
    }

    [Fact]
    public void Gesperrte_Zustandsdatei_heisst_unbekannt()
    {
        using var held = new FileStream(_dir.Combine(".claude", "jobs", Job, "state.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.False(IsGone(Entry()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relativ")]
    [InlineData(@"\\server\freigabe\projects")]
    public void Ohne_gueltigen_Ordner_der_Protokolle_unbekannt(string? projects)
    {
        IReadOnlyList<ClaudeAgentEntry> agents = [Entry()];
        Assert.Same(agents, CentralGoneSessions.Mark(agents, projects));
    }

    [Fact]
    public void Fehlender_Ordner_der_Protokolle_heisst_unbekannt()
    {
        Directory.Delete(_projects, recursive: true);
        Assert.False(IsGone(Entry()));
    }

    [Fact]
    public void Verknuepfter_Projektordner_heisst_unbekannt()
    {
        // Das Protokoll könnte hinter der Verknüpfung liegen; sie wird nicht betreten.
        var target = _dir.Combine("ziel");
        Directory.CreateDirectory(target);
        var link = Path.Combine(_projects, "G--verknuepft");
        using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target])
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        mklink.StandardOutput.ReadToEnd();
        mklink.WaitForExit();
        Assert.Equal(0, mklink.ExitCode);
        try
        {
            Assert.False(IsGone(Entry()));
        }
        finally
        {
            Directory.Delete(link);   // nur die Verknüpfung (sonst scheitert das Aufräumen des Prüfordners)
        }
    }

    [Fact]
    public void Ohne_Kandidaten_dieselbe_Liste_und_null_bleibt_verboten()
    {
        IReadOnlyList<ClaudeAgentEntry> agents = [Entry(pid: 4444), Entry(state: "done")];
        Assert.Same(agents, CentralGoneSessions.Mark(agents, _projects));
        Assert.Throws<ArgumentNullException>(() => CentralGoneSessions.Mark((IReadOnlyList<ClaudeAgentEntry>)null!, _projects));
    }

    [Fact]
    public void Ergebnis_der_Abfrage_nur_bei_ok_und_mit_Kandidaten_neu()
    {
        Assert.Same(CentralAgentsResult.Off, CentralGoneSessions.Mark(CentralAgentsResult.Off, _projects));
        Assert.Same(CentralAgentsResult.Pending, CentralGoneSessions.Mark(CentralAgentsResult.Pending, _projects));

        var json = $$"""[{"id":"{{Job}}","sessionId":"{{S1}}","kind":"background","state":"blocked","cwd":"G:\\weg"}]""";
        var result = CentralAgentsResult.FromRun(true, 0, json);
        var marked = CentralGoneSessions.Mark(result, _projects);
        Assert.Equal(CentralAgentsStates.Ok, marked.State);
        Assert.True(Assert.Single(marked.Agents!).Gone);

        WriteTranscript(S2);
        Assert.Same(result, CentralGoneSessions.Mark(result, _projects));
    }
}
