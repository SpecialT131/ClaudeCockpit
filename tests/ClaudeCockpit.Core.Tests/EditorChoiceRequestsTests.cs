// EditorChoiceRequestsTests.cs – offene Anfragen „Öffnen mit …“ (EditorChoiceRequests)
// Stand: 2026-10-25
using ClaudeCockpit.Core.Editors;

namespace ClaudeCockpit.Core.Tests;

public sealed class EditorChoiceRequestsTests
{
    private static readonly DetectedEditor Code = new("vscode", "Visual Studio Code", @"C:\c\Code.exe");
    private static readonly DetectedEditor Npp = new("notepadpp", "Notepad++", @"C:\n\notepad++.exe");
    private readonly EditorChoiceRequests _r = new();

    private int Ask(string file = @"C:\p\a.md") => _r.Ask(file, 7, 2, [Code, Npp]);

    [Fact]
    public void Kennungen_beginnen_bei_eins_und_steigen()
    {
        Assert.Equal([1, 2, 3], new[] { Ask(), Ask(), Ask() });
        Assert.Equal(3, _r.Count);
    }

    [Fact]
    public void Höchstens_vier_offen_die_älteste_fällt_weg()
    {
        Assert.Equal(4, EditorChoiceRequests.MaxOpen);
        for (var i = 0; i < 5; i++) Ask();
        Assert.Equal(4, _r.Count);
        Assert.Equal(EditorChoiceKind.UnknownRequest, _r.Answer(1, "").Kind);
        Assert.Equal(EditorChoiceKind.Cancelled, _r.Answer(2, "").Kind);
        Assert.Equal(EditorChoiceKind.Cancelled, _r.Answer(5, "").Kind);
    }

    [Fact]
    public void Angebotene_Kennung_liefert_Editor_und_Datei()
    {
        var id = Ask(@"C:\p\b.md");
        var answer = _r.Answer(id, "notepadpp");
        Assert.Equal(EditorChoiceKind.Offered, answer.Kind);
        Assert.Same(Npp, answer.Editor);
        Assert.Equal((@"C:\p\b.md", 7, 2), (answer.Request!.File, answer.Request.Line, answer.Request.Column));
        Assert.Equal(["vscode", "notepadpp"], answer.Request.Choices.Select(c => c.PresetId));
    }

    [Fact]
    public void Antwort_verbraucht_die_Anfrage()
    {
        var id = Ask();
        Assert.Equal(EditorChoiceKind.Offered, _r.Answer(id, "vscode").Kind);
        Assert.Equal(EditorChoiceKind.UnknownRequest, _r.Answer(id, "vscode").Kind);
        Assert.Equal(0, _r.Count);
    }

    [Fact]
    public void Abbruch_verbraucht_die_Anfrage()
    {
        var id = Ask();
        var answer = _r.Answer(id, "");
        Assert.Equal(EditorChoiceKind.Cancelled, answer.Kind);
        Assert.Null(answer.Editor);
        Assert.Equal(EditorChoiceKind.UnknownRequest, _r.Answer(id, "").Kind);
    }

    [Fact]
    public void Anderes_Programm()
    {
        var id = Ask();
        var answer = _r.Answer(id, EditorChoiceRequests.OtherChoice);
        Assert.Equal("other", EditorChoiceRequests.OtherChoice);
        Assert.Equal(EditorChoiceKind.Other, answer.Kind);
        Assert.Null(answer.Editor);
        Assert.Equal(@"C:\p\a.md", answer.Request!.File);
        Assert.Equal(0, _r.Count);
    }

    [Theory]
    [InlineData("zed")]
    [InlineData("auto")]
    [InlineData("custom")]
    [InlineData("notepad")]
    [InlineData("VSCODE")]
    [InlineData("vscode ")]
    public void Nicht_angebotene_Kennung_ist_unbekannte_Wahl(string choice)
    {
        var id = Ask();
        var answer = _r.Answer(id, choice);
        Assert.Equal(EditorChoiceKind.UnknownChoice, answer.Kind);
        Assert.Null(answer.Editor);
        Assert.Equal(EditorChoiceKind.UnknownRequest, _r.Answer(id, "vscode").Kind);   // verbraucht
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(2)]
    [InlineData(int.MaxValue)]
    public void Unbekannte_Kennungen(int request)
    {
        Ask();
        var answer = _r.Answer(request, "vscode");
        Assert.Equal(EditorChoiceKind.UnknownRequest, answer.Kind);
        Assert.Null(answer.Request);
        Assert.Equal(1, _r.Count);
    }

    [Fact]
    public void Angebot_wird_kopiert()
    {
        var choices = new List<DetectedEditor> { Code };
        var id = _r.Ask(@"C:\p\a.md", 1, 1, choices);
        choices.Clear();
        choices.Add(Npp);
        Assert.Equal(EditorChoiceKind.UnknownChoice, _r.Answer(id, "notepadpp").Kind);
    }
}
