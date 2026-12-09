// AutoTaskSuggestionsTests.cs – Vorschläge für Modell und Effort im Formular der Aufgaben (AutoTaskSuggestions) und die
//                               Modelle des Trackers (AgentTracker.SeenModels)
// Zweck: Nichts fest verdrahtet – nur, was das Cockpit gesehen hat
//        (Hauptsitzung und Agenten, Effort aus den Hooks der Hauptsitzung) und was andere Aufgaben eintragen; ohne Doppel,
//        höchstens 20 je Liste, nur Werte, die AutoTask.Validate annähme (sie gehen als Argument an die CLI).
// Stand: 2026-11-17
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskSuggestionsTests : TrackerTestBase
{
    private static AutoTask Task(string id, string? model, string? effort) =>
        AutoTaskStoreTests.Sample(id, "Aufgabe " + id) with { Model = model, Effort = effort };

    [Fact]
    public void Gesehenes_zuerst_dann_die_Werte_der_Aufgaben_ohne_Doppel()
    {
        var s = AutoTaskSuggestions.Build(["claude-opus-5-5", "claude-haiku-5-5", "claude-opus-5-5", null, ""], "high",
            [Task("0000000a", "claude-haiku-5-5", "low"), Task("0000000b", "sonnet", "high"), Task("0000000c", null, null)]);
        Assert.Equal(["claude-opus-5-5", "claude-haiku-5-5", "sonnet"], s.Models);
        Assert.Equal(["high", "low"], s.Efforts);
    }

    [Fact]
    public void Nur_sichere_Werte_und_hoechstens_20()
    {
        var many = Enumerable.Range(0, 30).Select(i => $"m{i}").Append("zu viel -x").Append("-bypass").Append("a b").ToArray();
        var s = AutoTaskSuggestions.Build(many, "ho ch", []);
        Assert.Equal(20, s.Models.Count);
        Assert.Equal("m0", s.Models[0]);
        Assert.DoesNotContain(s.Models, m => m.Contains(' ') || m.StartsWith('-'));
        Assert.Empty(s.Efforts);
        Assert.Empty(AutoTaskSuggestions.Empty.Models);
    }

    [Fact]
    public void Der_Tracker_nennt_Modell_der_Hauptsitzung_und_der_Agenten_roh()
    {
        Assert.Empty(_tracker.SeenModels());
        _tracker.Apply(T.Hook("SessionStart", new { session_id = Session, source = "startup", transcript_path = _main, model = "claude-opus-5-5" }));
        Assert.Equal(["claude-opus-5-5"], _tracker.SeenModels());
        Async("a1b2c3d4e5f60718");   // resolvedModel claude-haiku-5-5
        Assert.Equal(["claude-opus-5-5", "claude-haiku-5-5"], _tracker.SeenModels());
    }
}
