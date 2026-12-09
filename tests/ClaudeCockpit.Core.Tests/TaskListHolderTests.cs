// TaskListHolderTests.cs – gehaltene Aufgabenliste: Liste aus
//                          den Aufgabendateien, offene Blocker, Grenzen, Halten nach dem Löschen in Schritten, Version
// Stand: 2026-10-28
using ClaudeCockpit.Core.Teams;

namespace ClaudeCockpit.Core.Tests;

public sealed class TaskListHolderTests
{
    private static TaskFile Task(string id, string status, string? owner = null, string[]? blockedBy = null) =>
        new(id, "Aufgabe " + id, status, owner, [], blockedBy ?? []);

    private static string? Color(string? owner) => owner switch { "alpha" => "blue", "beta" => "green", _ => null };

    private static TaskFile[] Completed(int from, int to) =>
        Enumerable.Range(from, to - from + 1).Select(i => Task(i.ToString(), "completed")).ToArray();

    [Fact]
    public void Gelöschte_erledigte_Liste_bleibt_als_alle_erledigt()
    {
        var h = new TaskListHolder();
        h.Update([Task("1", "completed", "alpha"), Task("2", "completed"), Task("3", "completed", blockedBy: ["2"])], Color);
        var version = h.Version;
        var partial = h.Update([Task("1", "completed", "alpha"), Task("2", "completed")], Color)!;  // A: 3.json zuerst gelöscht
        Assert.Equal((3, version), (partial.Total, h.Version));
        var held = h.Update([], Color)!;
        Assert.Equal((true, 3, 3, version + 1), (held.AllDone, held.Total, held.Items.Count, h.Version));
        Assert.True(h.Update([], Color)!.AllDone);                                                   // bleibt gehalten
        Assert.Equal(version + 1, h.Version);
        var fresh = h.Update([Task("4", "pending")], Color)!;                                       // neue Aufgabe beendet das Halten
        Assert.Equal((false, 1, "4"), (fresh.AllDone, fresh.Total, fresh.Items[0].Id));
    }

    [Fact]
    public void Liste_aus_Aufgabendateien()
    {
        static TaskFile[] Files() =>
            [Task("3", "pending", blockedBy: ["1", "2", "7"]), Task("1", "completed", "alpha"), Task("2", "in_progress", "beta")];

        var h = new TaskListHolder();
        var list = h.Update(Files(), Color)!;
        Assert.Equal(new[] { "1", "2", "3" }, list.Items.Select(i => i.Id));                        // nach Nummer; nach Zustand ordnet die Seite
        Assert.Equal(("1", "Aufgabe 1", "completed", (string?)"alpha", (string?)"blue"),
            (list.Items[0].Id, list.Items[0].Subject, list.Items[0].Status, list.Items[0].Owner, list.Items[0].OwnerColor));
        Assert.Equal(new[] { "2" }, list.Items[2].BlockedBy);                                        // 1 erledigt, 7 nicht in der Liste
        Assert.Empty(list.Items[0].BlockedBy);
        Assert.Equal(new[] { "blue", "green", null }, list.Items.Select(i => i.OwnerColor));
        Assert.Equal((false, 3, 1L), (list.AllDone, list.Total, h.Version));

        var again = h.Update(Files(), Color)!;                                                      // neue Objekte, gleicher Inhalt
        Assert.Equal(1, h.Version);
        Assert.Equal(list.Items.Select(i => i.Id), again.Items.Select(i => i.Id));
        Assert.Equal(new[] { "2" }, again.Items[2].BlockedBy);

        var recolored = h.Update(Files(), _ => "red")!;                                             // andere Farbe aus ownerColor
        Assert.Equal(2, h.Version);
        Assert.Equal(new[] { "red", "red", null }, recolored.Items.Select(i => i.OwnerColor));      // ohne Besitzer immer null
    }

    [Fact]
    public void Ohne_Aufgaben_null()   // ohne Aufgaben kein Block
    {
        var h = new TaskListHolder();
        Assert.Null(h.Update([], Color));
        Assert.Equal(0, h.Version);
        Assert.Throws<ArgumentNullException>(() => h.Update(null!, Color));
        Assert.Throws<ArgumentNullException>(() => h.Update([Task("1", "pending")], null!));
        Assert.Equal(0, h.Version);
        Assert.Equal(500, TaskListHolder.MaxTasks);
    }

    [Fact]
    public void blockiert_durch_nur_offene_Blocker()   // Claude lässt erledigte Blocker stehen
    {
        var list = new TaskListHolder().Update([Task("3", "pending", blockedBy: ["2"]), Task("2", "completed")], Color)!;
        Assert.Empty(list.Items.Single(i => i.Id == "3").BlockedBy);
    }

    [Fact]
    public void Neu_nummerierte_Liste_beendet_das_Halten()
    {
        var h = new TaskListHolder();
        h.Update([Task("1", "completed"), Task("2", "completed")], Color);
        Assert.True(h.Update([], Color)!.AllDone);
        var version = h.Version;
        var fresh = h.Update([Task("1", "pending")], Color)!;
        Assert.Equal((false, 1, "pending", version + 1), (fresh.AllDone, fresh.Total, fresh.Items[0].Status, h.Version));
    }

    [Fact]
    public void Verschwundene_offene_Liste_wird_nicht_gehalten()
    {
        var h = new TaskListHolder();
        h.Update([Task("1", "pending")], Color);
        Assert.Null(h.Update([], Color));
        Assert.Equal(2, h.Version);
        Assert.Null(h.Update([], Color));
        Assert.Equal(2, h.Version);
    }

    [Fact]
    public void Reset_beim_Ende_des_Teams()
    {
        var h = new TaskListHolder();
        h.Update([Task("1", "completed")], Color);
        Assert.True(h.Update([], Color)!.AllDone);
        var version = h.Version;
        h.Reset();
        Assert.Equal(version + 1, h.Version);
        Assert.Null(h.Update([], Color));                                                           // nichts mehr gehalten
        Assert.Equal(version + 1, h.Version);
        h.Reset();                                                                                  // ohne Liste
        Assert.Equal(version + 1, h.Version);
    }

    [Fact]
    public void Höchstens_500_Aufgaben()
    {
        var files = Enumerable.Range(1, 600).Reverse()
            .Select(i => Task(i.ToString(), i == 1 ? "pending" : "completed", blockedBy: i == 600 ? ["1"] : null))
            .ToArray();
        var list = new TaskListHolder().Update(files, Color)!;
        Assert.Equal(Enumerable.Range(101, 500).Select(i => i.ToString()), list.Items.Select(i => i.Id));   // die höchsten Nummern, aufsteigend
        Assert.Equal((600, false), (list.Total, list.AllDone));
        Assert.Equal(new[] { "1" }, list.Items[^1].BlockedBy);                                      // Blocker außerhalb der 500, aber offen
    }

    [Fact]
    public void Höchstens_50_Blocker_je_Aufgabe()
    {
        var blockers = Enumerable.Range(1, 100).Select(i => i.ToString()).ToArray();
        var open = blockers.Select(id => Task(id, "pending"));
        var big = new TaskFile("101", "Aufgabe 101", "pending", null,
            Enumerable.Range(1, 10_000).Select(i => i.ToString()).ToArray(), [.. blockers, .. blockers]);
        var list = new TaskListHolder().Update([.. open, big], Color)!;
        Assert.Equal(blockers.Take(50), list.Items.Single(i => i.Id == "101").BlockedBy);         // Reihenfolge der Datei, ohne Doppelte
    }

    [Fact]
    public void Sortierung_nach_Nummer_dann_ordinal()
    {
        var list = new TaskListHolder().Update(
            [Task("b", "pending"), Task("10", "pending"), Task("02", "pending"), Task("9", "pending"), Task("2", "pending"),
             Task("a", "pending"), Task("12345678901234567890", "pending")], Color)!;
        Assert.Equal(new[] { "02", "2", "9", "10", "12345678901234567890", "a", "b" }, list.Items.Select(i => i.Id));
    }

    [Fact]
    public void Doppelte_Nummer_den_ersten_behalten()
    {
        var list = new TaskListHolder().Update(
            [new TaskFile("2", "erste", "pending", null, [], []), Task("1", "pending"),
             new TaskFile("2", "zweite", "completed", null, [], [])], Color)!;
        Assert.Equal(new[] { "1", "2" }, list.Items.Select(i => i.Id));
        Assert.Equal(("erste", "pending", 2), (list.Items[1].Subject, list.Items[1].Status, list.Total));
    }

    [Fact]
    public void Löschen_in_Schritten_gegen_alle_Nummern_des_Stands()
    {
        var h = new TaskListHolder();
        h.Update(Completed(1, 600), Color);                                                         // 1–100 nicht in Items, aber im Stand
        var version = h.Version;
        var step = h.Update(Completed(1, 550), Color)!;
        Assert.Equal((600, false, version), (step.Total, step.AllDone, h.Version));
        var held = h.Update([], Color)!;
        Assert.Equal((true, 600, 500, version + 1), (held.AllDone, held.Total, held.Items.Count, h.Version));
    }

    [Fact]
    public void Teilmenge_einer_offenen_Liste_ist_eine_neue_Liste()   // „Löschen in Schritten“ nur aus einer ganz erledigten Liste
    {
        var h = new TaskListHolder();
        h.Update([Task("1", "completed"), Task("2", "pending")], Color);
        var list = h.Update([Task("1", "completed")], Color)!;
        Assert.Equal((1, false, 2L), (list.Total, list.AllDone, h.Version));

        h.Update([Task("1", "completed"), Task("2", "completed"), Task("3", "completed")], Color);
        var reopened = h.Update([Task("1", "completed"), Task("2", "pending")], Color)!;            // nicht alle erledigt
        Assert.Equal((2, "pending", 4L), (reopened.Total, reopened.Items[1].Status, h.Version));
    }

    [Fact]
    public void Erledigte_Teilmenge_eines_gehaltenen_Stands_bleibt_gehalten()   // Annahme, bekannte Grenze
    {
        var h = new TaskListHolder();
        h.Update([Task("1", "completed"), Task("2", "completed"), Task("3", "completed")], Color);
        var held = h.Update([], Color)!;
        var version = h.Version;
        var same = h.Update([Task("1", "completed")], Color)!;                                     // neue Aufgabe „1“, sofort erledigt
        Assert.Equal((true, 3, version), (same.AllDone, same.Total, h.Version));
        Assert.Same(held, same);
    }
}
