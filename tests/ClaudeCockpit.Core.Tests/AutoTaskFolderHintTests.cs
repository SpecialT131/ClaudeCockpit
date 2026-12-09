// AutoTaskFolderHintTests.cs – Hinweistext für die Hauptsitzung bei abgelehnten Ordnerwechseln (AutoTaskFolderHint)
// Stand: 2026-12-02
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskFolderHintTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly DateTimeOffset Started = new(2026, 12, 2, 8, 15, 0, TimeSpan.FromHours(1));

    private static AutoTask Task(bool rights = true) => AutoTaskStoreTests.Sample("0000000a", "Berichte") with
    {
        Folder = @"C:\Projekte\Berichte",
        Approval = rights ? ApprovalMode.AcceptEdits : ApprovalMode.Default,
    };

    private static readonly AutoTaskDenial CdAndMkdir = new("Bash", "cd", "cd sub && mkdir neu");

    private const string Warum =
        "Warum keine Regel hilft: Läufe automatischer Aufgaben haben niemanden, der eine Rückfrage beantwortet. Einen Befehl, der den Ordner wechselt und danach schreibt oder git aufruft, lässt Claude Code dort ohne Rückfrage nicht zu, und keine Regel unter „Erlaubte Werkzeuge“ ändert das – auch nicht Bash(cd *).";

    private const string Bitte =
        "Bitte passe den Auftrag der Aufgabe an (Server cockpit-aufgaben, Werkzeug update_task, Feld prompt; ohne den Server ändert der Nutzer den Auftrag im Cockpit mit „Bearbeiten“ – dann gib ihm den neuen Auftrag als Text) und nimm diese Anweisung auf:\n"
        + "„Benutze in Bash- und PowerShell-Befehlen nie cd, pushd oder Set-Location, auch nicht mit && oder in Klammern. Gib Pfade vollständig oder relativ zum Arbeitsordner an, z. B. mkdir \"sub/neu\", git -C \"sub\" status, npm --prefix \"sub\" test, Get-ChildItem -LiteralPath \"sub\". Dateien in anderen Ordnern liest du mit dem Werkzeug Read und vollem Pfad.“";

    private const string Erlaubte =
        "- Erlaubte Werkzeuge, Freigabemodus und Ordner der Aufgabe ändert nur der Nutzer im Cockpit. Nenne ihm die Regeln, die die neuen Befehle brauchen – einzeln und eng, z. B. Bash(mkdir *). git -C braucht Bash(git *); Bash(git status *) passt nicht auf git -C \"sub\" status. Keine Regel Bash(cd *): Sie ist nie nötig und hilft nicht.";

    private const string Rechte =
        "- Die Aufgabe hat erlaubte Werkzeuge oder einen eigenen Freigabemodus: Nach deiner Änderung pausiert das Cockpit sie, bis der Nutzer sie im Cockpit prüft und aktiviert. Sag ihm das.";

    private static string Anderer(string ordner) =>
        $"- Liegt die Arbeit in einem anderen Ordner als {ordner}, ist es besser, den Ordner der Aufgabe dorthin zu setzen: Schreiben außerhalb des Ordners der Aufgabe lässt keine Regel zu. Lesen dort geht mit dem Werkzeug Read und einer Regel wie Read(//c/Pfad/**).";

    private static string? Build(AutoTask? task, DateTimeOffset? started, params AutoTaskDenial[] denials) =>
        AutoTaskFolderHint.Build("0000000a", task, started, Berlin, denials);

    [Fact]
    public void H1_ohne_Ordnerwechsel_null()
    {
        Assert.Null(Build(Task(), Started));
        Assert.Null(Build(Task(), Started, new AutoTaskDenial("Bash", "git", "git status"), new AutoTaskDenial("WebFetch", "example.com")));
    }

    [Fact]
    public void H2_Wortlaut_mit_Rechten()
    {
        var expected = string.Join("\n",
            "Hinweis aus dem Claude Cockpit zur automatischen Aufgabe „Berichte“ (Kennung 0000000a, Ordner C:\\Projekte\\Berichte), Lauf vom 02.12.2026, 08:15.",
            "",
            "Claude Code hat in diesem Lauf diese Befehle abgelehnt. Sie wechseln mit cd, pushd oder Set-Location den Ordner:",
            "- Bash: cd sub && mkdir neu",
            "",
            Warum,
            "",
            Bitte,
            "",
            "Dazu:",
            Erlaubte,
            Anderer("C:\\Projekte\\Berichte"),
            Rechte);
        Assert.Equal(expected, Build(Task(), Started, CdAndMkdir));
    }

    [Fact]
    public void H3_ohne_Rechte_ohne_Zeile()
    {
        var text = Build(Task(rights: false), Started, CdAndMkdir)!;
        Assert.DoesNotContain("pausiert das Cockpit", text, StringComparison.Ordinal);
        Assert.EndsWith(Anderer("C:\\Projekte\\Berichte"), text, StringComparison.Ordinal);
    }

    [Fact]
    public void H4_sieben_Befehle_fuenf_und_zwei_weitere()
    {
        var denials = Enumerable.Range(1, 7).Select(i => new AutoTaskDenial("Bash", "cd", $"cd d{i} && ls")).ToArray();
        var text = Build(Task(), Started, denials)!;
        var lines = text.Split('\n');
        Assert.Equal(5, lines.Count(l => l.StartsWith("- Bash: cd d", StringComparison.Ordinal)));
        Assert.Contains("- … und 2 weitere", lines);
        Assert.DoesNotContain("cd d6", text, StringComparison.Ordinal);
    }

    [Fact]
    public void H5_ohne_Aufgabe()
    {
        var text = Build(null, Started, CdAndMkdir)!;
        Assert.StartsWith("Hinweis aus dem Claude Cockpit zu einer automatischen Aufgabe (Kennung 0000000a), Lauf vom 02.12.2026, 08:15.\n", text, StringComparison.Ordinal);
        Assert.Contains(Anderer("dem Ordner der Aufgabe"), text, StringComparison.Ordinal);
        Assert.DoesNotContain("pausiert das Cockpit", text, StringComparison.Ordinal);
        Assert.DoesNotContain("außerhalb von", text, StringComparison.Ordinal);
    }

    [Fact]
    public void H6_ohne_Startzeit()
    {
        var text = Build(Task(), null, CdAndMkdir)!;
        Assert.StartsWith("Hinweis aus dem Claude Cockpit zur automatischen Aufgabe „Berichte“ (Kennung 0000000a, Ordner C:\\Projekte\\Berichte), Lauf ohne Startzeit.\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void H7_Ziele_ausserhalb_mit_und_ohne_Leseregel()
    {
        var text = Build(Task(), Started, new AutoTaskDenial("Bash", "cd", "cd C:/Andere/x && ls"))!;
        Assert.Contains(@"- Diese Befehle wechseln in Ordner außerhalb von C:\Projekte\Berichte: C:/Andere/x (zum Lesen: Read(//c/Andere/x/**))", text, StringComparison.Ordinal);

        var klammern = Build(Task(), Started, new AutoTaskDenial("PowerShell", "cd", @"cd 'C:\Program Files (x86)\y'; ls"))!;
        Assert.Contains(@"- Diese Befehle wechseln in Ordner außerhalb von C:\Projekte\Berichte: C:\Program Files (x86)\y", klammern, StringComparison.Ordinal);
        Assert.DoesNotContain("Read(//c/Program", klammern, StringComparison.Ordinal);
        Assert.DoesNotContain("y (zum Lesen", klammern, StringComparison.Ordinal);

        // innen: keine Zeile
        var inside = Build(Task(), Started, new AutoTaskDenial("Bash", "cd", "cd C:/Projekte/Berichte/sub && ls"))!;
        Assert.DoesNotContain("außerhalb von", inside, StringComparison.Ordinal);
    }

    [Fact]
    public void H8_Befehl_gesaeubert_und_gekuerzt()
    {
        var command = "cd sub\r\nmkdir \u001bneu\r\n" + new string('x', 400);
        var text = Build(Task(), Started, new AutoTaskDenial("Bash", "cd", command))!;
        var line = text.Split('\n').Single(l => l.StartsWith("- Bash: ", StringComparison.Ordinal));
        Assert.Contains(" ↵ ", line, StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', line);
        Assert.DoesNotContain('\r', line);
        Assert.True(line["- Bash: ".Length..].Length <= AutoTaskFolderHint.CommandMax, line.Length.ToString());
        Assert.EndsWith("…", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Ablehnung_nur_mit_Detail_cd_kommt_mit_dem_Wort_in_die_Liste()
    {
        var text = Build(Task(), Started, new AutoTaskDenial("Bash", "cd"))!;
        Assert.Contains("\n- Bash: cd\n", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"C:\P\B", "sub", "Inside")]
    [InlineData(@"C:\P\B", @"..\x", "Unknown")]
    [InlineData(@"C:\P\B", "C:/P/B/sub", "Inside")]
    [InlineData(@"C:\P\B", "/c/p/b", "Inside")]
    [InlineData(@"C:\P\B", @"C:\P\Bx", "Outside")]
    [InlineData(@"C:\P\B", @"D:\x", "Outside")]
    [InlineData(@"C:\P\B", @"\\srv\x", "Unknown")]
    [InlineData(@"C:\P\B", "~/x", "Unknown")]
    [InlineData(@"C:\P\B", "$HOME/x", "Unknown")]
    [InlineData(null, @"C:\x", "Unknown")]
    public void PlaceOf_rein_textlich(string? folder, string target, string expected) =>
        Assert.Equal(expected, AutoTaskFolderHint.PlaceOf(folder, target).ToString());

    [Theory]
    [InlineData(@"C:\a\b\", "Read(//c/a/b/**)")]
    [InlineData("/d/x y", "Read(//d/x y/**)")]
    [InlineData(@"C:\a,b", null)]
    [InlineData(@"C:\a(b)", null)]
    [InlineData("sub", null)]
    [InlineData(@"C:\", null)]
    [InlineData("/c", null)]
    [InlineData("/c/", null)]
    [InlineData(@"C:\a[1]", null)]
    [InlineData(@"C:\a{b}", null)]
    public void ReadRule_nur_fuer_absolute_Ziele(string target, string? expected) =>
        Assert.Equal(expected, AutoTaskFolderHint.ReadRule(target));

    [Fact]
    public void Fix1_K5_Bash_Pfad_nur_bei_Bash_als_Laufwerk()
    {
        var bash = Build(Task(), Started, new AutoTaskDenial("Bash", "cd", "cd /c/Andere/x && ls"))!;
        Assert.Contains("Read(//c/Andere/x/**)", bash, StringComparison.Ordinal);

        var ps = Build(Task(), Started, new AutoTaskDenial("PowerShell", "cd", "cd /c/Andere/x; ls"))!;
        Assert.DoesNotContain("Read(//c/Andere", ps, StringComparison.Ordinal);
        Assert.DoesNotContain("außerhalb von", ps, StringComparison.Ordinal);
        Assert.Equal("Unknown", AutoTaskFolderHint.PlaceOf(@"C:\P\B", "/d/x", AutoTaskShell.PowerShell).ToString());
        Assert.Null(AutoTaskFolderHint.ReadRule("/d/x", AutoTaskShell.PowerShell));
        Assert.Equal("Read(//d/x/**)", AutoTaskFolderHint.ReadRule("/d/x", AutoTaskShell.Bash));
    }
}
