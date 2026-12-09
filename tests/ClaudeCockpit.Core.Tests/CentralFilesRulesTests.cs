// CentralFilesRulesTests.cs – Regeln des Bereichs „Dateien“ der Zentrale: wann die Dienste eines Ordners leben, wann die
//                             Suche läuft, ruht und neu startet, wann Git liest, welche Pfade gelten
// Stand: 2026-11-24
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Git;
using static ClaudeCockpit.Core.Central.CentralFilesStep;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralFilesRulesTests
{
    private const string Proj = @"C:\proj";
    private const string Other = @"D:\anders";
    private const string S1 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d51";
    private const string S2 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d52";

    private static readonly CentralReadStages Active = CentralReadStages.For(open: true, minimized: false, active: true);
    private static readonly CentralReadStages Inactive = CentralReadStages.For(open: true, minimized: false, active: false);
    private static readonly CentralReadStages Minimized = CentralReadStages.For(open: true, minimized: true, active: false);
    private static readonly CentralReadStages Closed = CentralReadStages.For(open: false, minimized: false, active: false);

    private static CentralFilesStep[] Steps(IReadOnlyList<CentralFilesAction> actions) => [.. actions.Select(a => a.Step)];

    /// <summary>Wie der Host: nach jedem Create gelingt das Anlegen (Created), dessen Schritte folgen dahinter; mit
    /// <paramref name="gitRead"/> meldet der Host gleich danach den ersten git-Abgleich, sonst nicht.</summary>
    private static IReadOnlyList<CentralFilesAction> Do(CentralFilesRules rules, IReadOnlyList<CentralFilesAction> actions,
        bool gitRead = true)
    {
        var all = new List<CentralFilesAction>();
        foreach (var action in actions)
        {
            all.Add(action);
            if (action.Step != Create) continue;
            all.AddRange(Do(rules, rules.Created(action.Folder!), gitRead));
            if (gitRead) all.AddRange(rules.GitRead());
        }
        return all;
    }

    /// <summary>Bereich „Dateien“, Ordner <see cref="Proj"/>, Stufen <paramref name="stages"/>; die Schritte dorthin verworfen.</summary>
    private static CentralFilesRules Shown(CentralReadStages stages)
    {
        var rules = new CentralFilesRules();
        Do(rules, rules.SetStages(stages));
        Do(rules, rules.SetFolder(Proj));
        Do(rules, rules.SetArea(CentralAreas.Files));
        return rules;
    }


    [Fact]   // Gegenprobe – „artifacts“ fällt wie jeder Wert außer „files“ auf „Sitzungen“ (der Code war schon so; keine neue Regel)
    public void SetArea_artifacts_gibt_die_Dateien_frei()
    {
        var rules = Shown(Active);
        Assert.Equal(CentralAreas.Files, rules.Area);
        var released = rules.SetArea(CentralAreas.Artifacts);
        Assert.Equal([Release], Steps(released));
        Assert.Equal(CentralAreas.Sessions, rules.Area);
        Assert.Null(rules.Folder);
        Assert.Null(rules.GroupFolder);
        Assert.Empty(rules.SetArea(CentralAreas.Artifacts));
        Assert.NotEmpty(rules.SetArea(CentralAreas.Files));   // und zurück: die Dienste entstehen wieder
    }

    [Fact]   // Bereich „Statistik“ hält keinen Dienst des Ordners
    public void SetArea_stats_gibt_die_Dateien_frei()
    {
        var rules = Shown(Active);
        var released = rules.SetArea(CentralAreas.Stats);
        Assert.Equal([Release], Steps(released));
        Assert.Equal(CentralAreas.Sessions, rules.Area);
        Assert.Null(rules.Folder);
        Assert.Null(rules.GroupFolder);
        Assert.Empty(rules.SetArea(CentralAreas.Stats));
    }

    [Fact]
    public void SetArea_tasks_gibt_die_Dateien_frei()   // Bereich „Aufgaben“ hält keinen Dienst des Ordners
    {
        var rules = Shown(Active);
        var released = rules.SetArea(CentralAreas.Tasks);
        Assert.Equal([Release], Steps(released));
        Assert.Equal(CentralAreas.Sessions, rules.Area);   // jeder andere Wert als „files“ gilt als „Sitzungen“
        Assert.Null(rules.Folder);
        Assert.Null(rules.GroupFolder);
        Assert.Empty(rules.SetArea(CentralAreas.Tasks));
    }
    [Fact]
    public void Dienste_erst_bei_Bereich_files_und_Ordner()
    {
        var rules = new CentralFilesRules();
        Assert.Equal(CentralAreas.Sessions, rules.Area);
        Assert.Empty(rules.SetStages(Active));
        Assert.Empty(rules.SetFolder(Proj));                 // Bereich „Sitzungen“: nichts angelegt, kein Vorwärmen
        Assert.Null(rules.Folder);                            // Pfade der Seite gelten nur im gezeigten Bereich
        Assert.Null(rules.GroupFolder);

        var created = Do(rules, rules.SetArea(CentralAreas.Files));
        Assert.Equal([Create, GitActive], Steps(created));
        Assert.Equal(Proj, created[0].Folder);
        Assert.True(created[1].Active);
        Assert.Equal(Proj, rules.GroupFolder);
        Assert.Equal(Proj, rules.Folder);
        Assert.Empty(rules.SetArea(CentralAreas.Files));     // gleich: nichts
        Assert.Empty(rules.SetStages(Active));

        var released = rules.SetArea(CentralAreas.Sessions);
        Assert.Equal([Release], Steps(released));
        Assert.Equal(Proj, released[0].Folder);
        Assert.Null(rules.GroupFolder);
        Assert.Null(rules.Folder);

        // Bereich „Dateien“ ohne Ordner („Alle Projekte“, „Nebeneinander“, Sitzung ohne Ordner): nichts; erst der Ordner legt an.
        var other = new CentralFilesRules();
        other.SetStages(Active);
        Assert.Empty(other.SetArea(CentralAreas.Files));
        Assert.Empty(other.SetFolder(null));
        Assert.Equal([Create, GitActive], Steps(Do(other, other.SetFolder(Proj))));
        Assert.Equal([Release], Steps(other.SetFolder(null)));
        Assert.Null(other.GroupFolder);

        // Minimiert entsteht keine Gruppe, auch nicht mit Bereich und Ordner.
        var minimized = new CentralFilesRules();
        minimized.SetStages(Minimized);
        minimized.SetFolder(Proj);
        Assert.Empty(minimized.SetArea(CentralAreas.Files));
        Assert.Null(minimized.GroupFolder);
    }

    [Fact]
    public void Ordnerwechsel_gibt_frei()
    {
        var rules = Shown(Active);
        Assert.Equal([StartSearch], Steps(rules.Search(4, "runbook")));
        Assert.Equal([OpenPreview], Steps(rules.OpenPreview("c1", @"C:\proj\a.md")));

        // Neuer Ordner der Seite: die alte Gruppe geht ohne „pausiert“ und ohne „vergessen“ (die Seite hat gewechselt und sucht
        // mit neuer Kennung neu), die neue entsteht ohne Suche und ohne Vorschau.
        var changed = Do(rules, rules.SetFolder(Other));
        Assert.Equal([Release, Create, GitActive], Steps(changed));
        Assert.Equal(Proj, changed[0].Folder);
        Assert.Equal(Other, changed[1].Folder);
        Assert.Equal(CentralFilesSearchPhase.None, rules.SearchPhase);
        Assert.Null(rules.SearchQuery);
        Assert.Null(rules.PreviewTab);

        // Derselbe Ordner in anderer Schreibweise (A–Z ohne Groß/Klein, Trenner am Ende) oder über eine Sitzung: nichts.
        Assert.Empty(rules.SetFolder(@"d:\ANDERS"));
        Assert.Equal(Other, rules.GroupFolder);

        // Ein Ordnerwechsel im Bereich „Sitzungen“ vergisst Suche und Vorschau ebenso; die Rückkehr legt nur an.
        Assert.Equal([StartSearch], Steps(rules.Search(5, "x")));
        Assert.Equal([Release, SearchPaused], Steps(rules.SetArea(CentralAreas.Sessions)));
        Assert.Empty(rules.SetFolder(Proj));
        Assert.Equal([Create, GitActive], Steps(Do(rules, rules.SetArea(CentralAreas.Files))));
        Assert.Equal(CentralFilesSearchPhase.None, rules.SearchPhase);
    }

    [Fact]
    public void Ohne_ReadBack_keine_Suche_beim_Zurueckkehren_dieselbe_Anfrage_neu()
    {
        var rules = Shown(Inactive);
        Assert.Equal(Proj, rules.GroupFolder);   // Poll: die Gruppe lebt, nur die Suche ruht

        // Eine Anfrage, während ein Cockpit vorn ist: nur „pausiert“, kein Start.
        var paused = rules.Search(3, "runbook");
        Assert.Equal([SearchPaused], Steps(paused));
        Assert.Equal(3, paused[0].SearchId);
        Assert.Equal(CentralFilesSearchPhase.Paused, rules.SearchPhase);

        // Zurück: „läuft wieder“ und dieselbe Anfrage (Kennung und Text) neu.
        var resumed = rules.SetStages(Active);
        Assert.Equal([GitActive, SearchResumed, StartSearch], Steps(resumed));
        Assert.Equal(3, resumed[1].SearchId);
        Assert.Equal((3, "runbook"), (resumed[2].SearchId, resumed[2].Query));
        Assert.Equal(CentralFilesSearchPhase.Running, rules.SearchPhase);

        // Aktivierung verloren: abbrechen, dann „pausiert“; zurück: wieder dieselbe Anfrage.
        Assert.Equal([GitActive, CancelSearch, SearchPaused], Steps(rules.SetStages(Inactive)));
        var again = rules.SetStages(Active);
        Assert.Equal([GitActive, SearchResumed, StartSearch], Steps(again));
        Assert.Equal((3, "runbook"), (again[2].SearchId, again[2].Query));

        // Fertig: weder abbrechen noch neu starten (keine doppelte Arbeit nach jedem Blick in ein Cockpit).
        rules.SearchDone(2);   // fremde Kennung: nichts
        Assert.Equal(CentralFilesSearchPhase.Running, rules.SearchPhase);
        rules.SearchDone(3);
        Assert.Equal(CentralFilesSearchPhase.Done, rules.SearchPhase);
        Assert.Equal([GitActive], Steps(rules.SetStages(Inactive)));
        Assert.Equal([GitActive], Steps(rules.SetStages(Active)));

        // Neue Anfrage ersetzt (FolderSearch bricht die alte selbst ab); "" bricht ab und vergisst.
        Assert.Equal([StartSearch], Steps(rules.Search(4, "gate")));
        Assert.Equal([StartSearch], Steps(rules.Search(5, "gates")));
        Assert.Equal([CancelSearch], Steps(rules.Search(6, "")));
        Assert.Equal(CentralFilesSearchPhase.None, rules.SearchPhase);
        Assert.Empty(rules.Search(7, ""));                    // nichts läuft: nichts abzubrechen
        Assert.Equal([GitActive], Steps(rules.SetStages(Inactive)));
        Assert.Equal([GitActive], Steps(rules.SetStages(Active)));
    }

    [Fact]
    public void Git_nur_in_Poll()
    {
        var rules = Shown(Active);
        Assert.Equal([StartSearch], Steps(rules.Search(1, "x")));

        // Nicht aktiv (ein Cockpit vorn): die Gruppe bleibt, Git ohne Takt.
        var inactive = rules.SetStages(Inactive);
        Assert.Equal(GitActive, inactive[0].Step);
        Assert.False(inactive[0].Active);
        Assert.Equal(Proj, rules.GroupFolder);

        // Minimiert (keine Stufe Poll): keine Gruppe, also auch keine Beobachtung und kein git; die ruhende Suche bleibt gemerkt.
        Assert.Equal([Release], Steps(rules.SetStages(Minimized)));
        Assert.Null(rules.GroupFolder);
        Assert.Equal(CentralFilesSearchPhase.Paused, rules.SearchPhase);
        Assert.Equal([SearchPaused], Steps(rules.Search(2, "y")));   // minimiert getippt (Tipp-Pause): gemerkt, ruht

        // Wiederhergestellt und aktiv: neu angelegt, Git mit Takt, die gemerkte Anfrage neu.
        var restored = Do(rules, rules.SetStages(Active));
        Assert.Equal([Create, GitActive, SearchResumed, StartSearch], Steps(restored));
        Assert.True(restored[1].Active);
        Assert.Equal((2, "y"), (restored[3].SearchId, restored[3].Query));

        // Minimiert mitten in der Suche: freigeben, dann „pausiert“ (kein Batch mehr danach).
        Assert.Equal([Release, SearchPaused], Steps(rules.SetStages(Minimized)));
        // Wiederhergestellt, aber nicht aktiv: Gruppe ohne Takt, die Suche ruht weiter.
        Assert.Equal([Create, GitActive], Steps(Do(rules, rules.SetStages(Inactive))));
        Assert.Equal(CentralFilesSearchPhase.Paused, rules.SearchPhase);

        // Schließen gibt frei.
        Assert.Equal([Release], Steps(rules.SetStages(Closed)));
        Assert.Null(rules.GroupFolder);
    }

    [Fact]
    public void Vorschau_bleibt_ohne_Aktivierung_offen_und_hat_einen_Reiter()
    {
        var rules = Shown(Active);
        var opened = rules.OpenPreview("c1", @"C:\proj\a.md");
        Assert.Equal([OpenPreview], Steps(opened));
        Assert.Equal(("c1", @"C:\proj\a.md"), (opened[0].Tab, opened[0].Path));

        // Verliert die Zentrale die Aktivierung, bleibt der Reiter offen (nur Git ohne Takt).
        Assert.Equal([GitActive], Steps(rules.SetStages(Inactive)));
        Assert.Equal("c1", rules.PreviewTab);

        // Ein Reiter: ein anderer schließt den alten, derselbe ersetzt die Datei.
        var second = rules.OpenPreview("c2", @"C:\proj\b.md");
        Assert.Equal([ClosePreview, OpenPreview], Steps(second));
        Assert.Equal("c1", second[0].Tab);
        Assert.Equal([OpenPreview], Steps(rules.OpenPreview("c2", @"C:\proj\c.md")));

        // Minimiert freigegeben, wiederhergestellt neu geöffnet (dieselbe Datei; die Seite bekommt ein frisches preview).
        Assert.Equal([Release], Steps(rules.SetStages(Minimized)));
        var restored = Do(rules, rules.SetStages(Active));
        Assert.Equal([Create, OpenPreview, GitActive], Steps(restored));
        Assert.Equal(("c2", @"C:\proj\c.md"), (restored[1].Tab, restored[1].Path));

        // Geschlossen: vergessen; ein fremder Reiter wird trotzdem geschlossen (harmlos).
        Assert.Equal([ClosePreview], Steps(rules.ClosePreview("c2")));
        Assert.Null(rules.PreviewTab);
        Assert.Equal([ClosePreview], Steps(rules.ClosePreview("c9")));
        Assert.Equal([Release], Steps(rules.SetArea(CentralAreas.Sessions)));
        Assert.Equal([Create, GitActive], Steps(Do(rules, rules.SetArea(CentralAreas.Files))));

        // Ohne Gruppe (minimiert) gemerkt und beim Anlegen geöffnet; ohne Bereich bzw. Ordner verworfen.
        rules.SetStages(Minimized);
        Assert.Empty(rules.OpenPreview("c3", @"C:\proj\d.md"));
        Assert.Equal([Create, OpenPreview, GitActive], Steps(Do(rules, rules.SetStages(Active))));
        rules.SetArea(CentralAreas.Sessions);
        Assert.Empty(rules.OpenPreview("c4", @"C:\proj\e.md"));
        Assert.Equal("c3", rules.PreviewTab);
    }

    [Fact]
    public void Ordner_nur_aus_der_Auswahl_des_Hosts_nie_aus_der_Seite()
    {
        // Projekt: nur ein Ordner, den der Host kennt (Zeilen, Ordnerliste), normalisiert; Sitzung: der Ordner aus den Daten.
        var book = new CentralSessionBook();
        book.SetArchivePast([new PastSession(S1, @"C:\proj\", "C--proj", "Titel", null, DateTimeOffset.UnixEpoch)]);
        Assert.True(book.HasFolder(@"c:\PROJ"));
        Assert.True(book.HasFolder(@"C:\proj\"));
        Assert.False(book.HasFolder(@"C:\projekt"));
        Assert.False(book.HasFolder(null));

        Assert.Equal(Proj, CentralFilesRules.FolderOf(CentralScopes.Project, @"C:\proj\", _ => null, book.HasFolder));
        Assert.Null(CentralFilesRules.FolderOf(CentralScopes.Project, @"C:\Windows", _ => null, book.HasFolder));
        Assert.Null(CentralFilesRules.FolderOf(CentralScopes.Project, @"\\server\share", _ => null, _ => true));
        Assert.Null(CentralFilesRules.FolderOf(CentralScopes.Project, "proj", _ => null, _ => true));
        Assert.Null(CentralFilesRules.FolderOf(CentralScopes.Project, null, _ => null, _ => true));
        Assert.Equal(@"D:\work", CentralFilesRules.FolderOf(CentralScopes.Session, S1, id => id == S1 ? @"D:\work\" : null, _ => false));
        Assert.Null(CentralFilesRules.FolderOf(CentralScopes.Session, S2, _ => null, _ => true));
        Assert.Null(CentralFilesRules.FolderOf(CentralScopes.Session, S2, _ => "relativ", _ => true));
        Assert.Null(CentralFilesRules.FolderOf(CentralScopes.All, null, _ => Proj, _ => true));
        Assert.Null(CentralFilesRules.FolderOf(null, Proj, _ => Proj, _ => true));

        // Pfade der Seite nur unter dem Ordner, nach der Pfadregel (ohne Datenstrom).
        var rules = Shown(Active);
        Assert.Equal(@"C:\proj\docs\a.md", Inside(rules, @"C:\proj\docs\a.md"));
        Assert.Equal(@"C:\proj\docs\a.md", Inside(rules, @"C:/proj/docs/./a.md"));
        Assert.Equal(@"C:\PROJ\a.md", Inside(rules, @"C:\PROJ\a.md"));               // A–Z ohne Groß/Klein
        foreach (var outside in new[] { Proj, @"C:\proj\..\anders\a.md", @"C:\projekt\a.md", @"C:\proj\a.md:strom",
                                        @"\\server\proj\a.md", @"docs\a.md", null })
            Assert.Equal(new CentralFilesPathCheck(CentralFilesPathKind.Outside, null), rules.CheckPath(outside));

        // Nachrichten der Seite ändern den Ordner nie.
        rules.Search(1, Other);
        rules.OpenPreview("c1", @"D:\anders\x.md");
        Assert.Equal(Proj, rules.Folder);
        Assert.Equal(Proj, rules.GroupFolder);

        // Im Bereich „Sitzungen“ gilt kein Ordner: Pfade „nicht verfügbar“, Suche und Vorschau verworfen.
        rules.SetArea(CentralAreas.Sessions);
        Assert.Null(rules.Folder);
        Assert.Equal(CentralFilesPathKind.Unavailable, rules.CheckPath(@"C:\proj\docs\a.md").Kind);
        Assert.Empty(rules.Search(2, "x"));
    }

    private static string? Inside(CentralFilesRules rules, string raw)
    {
        var check = rules.CheckPath(raw);
        Assert.Equal(CentralFilesPathKind.Inside, check.Kind);
        return check.Path;
    }

    [Fact]
    public void Ohne_Ordner_oder_Dienste_nicht_verfuegbar_statt_ausserhalb()
    {
        // ohne Bereich bzw. Ordner und – für git-diff – ohne angelegte Dienste heißt es „nicht verfügbar“.
        var none = new CentralFilesRules();
        Assert.Equal(CentralFilesPathKind.Unavailable, none.CheckPath(@"C:\proj\a.md").Kind);
        Assert.Equal(CentralFilesPathKind.Unavailable, none.CheckPath(@"D:\x\a.md").Kind);

        var minimized = new CentralFilesRules();
        minimized.SetStages(Minimized);
        minimized.SetFolder(Proj);
        minimized.SetArea(CentralAreas.Files);
        Assert.Equal(CentralFilesPathKind.Inside, minimized.CheckPath(@"C:\proj\a.md").Kind);   // Editor braucht keine Dienste
        Assert.Equal(CentralFilesPathKind.Unavailable, minimized.CheckPath(@"C:\proj\a.md", needsGroup: true).Kind);
        Assert.Equal(CentralFilesPathKind.Unavailable, minimized.CheckPath(@"D:\x\a.md", needsGroup: true).Kind);

        var shown = Shown(Active);
        Assert.Equal(CentralFilesPathKind.Inside, shown.CheckPath(@"C:\proj\a.md", needsGroup: true).Kind);
        Assert.Equal(CentralFilesPathKind.Outside, shown.CheckPath(@"D:\x\a.md", needsGroup: true).Kind);
    }

    [Fact]
    public void Kurz_unbekannter_Ordner_bleibt_eine_Lesung_danach_vergessen_und_gemeldet()
    {
        // Die Zeile der gewählten Sitzung fehlt in einer Lesung: Gruppe, Suche und Vorschau bleiben.
        var rules = Shown(Active);
        rules.Search(4, "runbook");
        rules.OpenPreview("c1", @"C:\proj\a.md");
        Assert.Empty(rules.SetFolder(null, sameSelection: true));
        Assert.Equal(Proj, rules.GroupFolder);
        Assert.Empty(rules.SetFolder(Proj, sameSelection: true));   // wieder da: nichts zu tun
        Assert.Equal(CentralFilesSearchPhase.Running, rules.SearchPhase);
        Assert.Equal("c1", rules.PreviewTab);

        // Zwei Lesungen in Folge: freigeben, vergessen und der Seite melden (sie fragt neu, sobald der Ordner wieder da ist).
        Assert.Empty(rules.SetFolder(null, sameSelection: true));
        var lost = rules.SetFolder(null, sameSelection: true);
        Assert.Equal([Lost, Release], Steps(lost));
        Assert.Null(rules.GroupFolder);
        Assert.Equal(CentralFilesSearchPhase.None, rules.SearchPhase);
        Assert.Null(rules.PreviewTab);
        Assert.Empty(rules.SetFolder(null, sameSelection: true));   // schon vergessen: nur einmal gemeldet

        // Wieder da: neue Gruppe ohne Suche und Vorschau (die Seite fragt nach central-files ready neu).
        Assert.Equal([Create, GitActive], Steps(Do(rules, rules.SetFolder(Proj, sameSelection: true))));
        Assert.Equal(CentralFilesSearchPhase.None, rules.SearchPhase);

        // Ein anderer Ordner für dieselbe Auswahl (Host) meldet ebenso; einer der Seite (Auswahl gewechselt) nicht.
        rules.Search(5, "x");
        Assert.Equal([Lost, Release, Create, GitActive], Steps(Do(rules, rules.SetFolder(Other, sameSelection: true))));
        rules.Search(6, "y");
        Assert.Equal([Release], Steps(rules.SetFolder(null)));

        // Auch im Bereich „Sitzungen“ (keine Gruppe) meldet der Host, wenn er gemerkte Suche oder Vorschau vergisst; ohne
        // Gemerktes nicht.
        var sessions = Shown(Active);
        sessions.Search(7, "z");
        Do(sessions, sessions.SetArea(CentralAreas.Sessions));
        sessions.SetFolder(null, sameSelection: true);
        Assert.Equal([Lost], Steps(sessions.SetFolder(null, sameSelection: true)));
        var empty = Shown(Active);
        empty.SetFolder(null, sameSelection: true);
        Assert.Equal([Release], Steps(empty.SetFolder(null, sameSelection: true)));
    }

    [Fact]
    public void Gruppe_erst_nach_gelungenem_Anlegen()
    {
        // Create allein legt nichts an; erst Created setzt die Gruppe und bringt Vorschau, Git und Suche.
        var rules = new CentralFilesRules();
        rules.SetStages(Active);
        rules.SetFolder(Proj);
        Assert.Equal([Create], Steps(rules.SetArea(CentralAreas.Files)));
        Assert.Null(rules.GroupFolder);

        // Scheitert das Anlegen: keine Gruppe, die Suche ruht („pausiert“ statt endlosem „Suche …“).
        rules.CreateFailed(Proj);
        Assert.Null(rules.GroupFolder);
        Assert.Equal([SearchPaused], Steps(rules.Search(1, "x")));
        Assert.Empty(rules.SetFolder(Proj, sameSelection: true));   // dieselbe Lage: kein neuer Versuch in jeder Lesung
        Assert.Empty(rules.OpenPreview("c1", @"C:\proj\a.md"));     // gemerkt

        // Nächste Änderung (hier: Aktivierung) versucht es neu; gelingt es, folgen Vorschau, Git und die Suche.
        Assert.Equal([Create], Steps(rules.SetStages(Inactive)));   // nicht aktiv, aber Poll: ein neuer Versuch …
        rules.CreateFailed(Proj);                                   // … der wieder scheitert
        var retry = rules.SetStages(Active);
        Assert.Equal([Create], Steps(retry));
        var created = rules.Created(Proj);
        Assert.Equal([OpenPreview, GitActive, SearchResumed], Steps(created));   // gestartet erst nach git
        Assert.Equal(Proj, rules.GroupFolder);
        Assert.Equal([StartSearch], Steps(rules.GitRead()));
    }

    [Fact]
    public void Suche_erst_nach_dem_ersten_git_Abgleich_beim_Projektwechsel_R11_1()
    {
        // Projektwechsel mit Suchtext – search kommt gleich nach central-select, der neue
        // GitService hat noch keine Dateiliste. Die Suche wartet (ohne „pausiert“) bis GitRead, dann mit derselben Anfrage.
        var rules = Shown(Active);
        Assert.Equal([StartSearch], Steps(rules.Search(4, "runbook")));   // Gruppe mit gelesenem git: sofort
        Assert.Equal([Release, Create, GitActive], Steps(Do(rules, rules.SetFolder(Other), gitRead: false)));
        Assert.Empty(rules.Search(5, "runbook"));                          // kein StartSearch, kein SearchPaused
        Assert.Equal(CentralFilesSearchPhase.Waiting, rules.SearchPhase);
        Assert.Empty(rules.Search(6, "runbooks"));                         // neue Anfrage ersetzt die wartende
        var read = rules.GitRead();
        Assert.Equal([StartSearch], Steps(read));
        Assert.Equal((6, "runbooks"), (read[0].SearchId, read[0].Query));
        Assert.Equal(CentralFilesSearchPhase.Running, rules.SearchPhase);
        Assert.Empty(rules.GitRead());                                     // nur das erste Mal
        Assert.Equal([StartSearch], Steps(rules.Search(7, "gate")));       // danach wieder sofort

        // Verliert die Zentrale die Aktivierung, während die Suche wartet: nur „pausiert“ (nichts läuft, nichts abzubrechen);
        // kommt git inaktiv, startet nichts; zurück: „läuft wieder“ und gleich der Start (git ist gelesen).
        var waiting = Shown(Active);
        Do(waiting, waiting.SetFolder(Other), gitRead: false);
        waiting.Search(8, "x");
        Assert.Equal([GitActive, SearchPaused], Steps(waiting.SetStages(Inactive)));
        Assert.Empty(waiting.GitRead());
        Assert.Equal([GitActive, SearchResumed, StartSearch], Steps(waiting.SetStages(Active)));
        // "" während des Wartens: vergessen, nichts abzubrechen.
        var cleared = Shown(Active);
        Do(cleared, cleared.SetFolder(Other), gitRead: false);
        cleared.Search(9, "x");
        Assert.Empty(cleared.Search(10, ""));
        Assert.Equal(CentralFilesSearchPhase.None, cleared.SearchPhase);
        Assert.Empty(cleared.GitRead());
    }

    [Fact]
    public void Wiederangelegte_pausierte_Suche_startet_erst_nach_git_R11_1()
    {
        // (B) Wiederherstellen aus „minimiert“: GitActive und „läuft wieder“ im selben Durchlauf, der Start erst nach GitRead.
        var rules = Shown(Active);
        rules.Search(3, "runbook");
        Assert.Equal([Release, SearchPaused], Steps(rules.SetStages(Minimized)));
        var restored = Do(rules, rules.SetStages(Active), gitRead: false);
        Assert.Equal([Create, GitActive, SearchResumed], Steps(restored));
        Assert.Equal(CentralFilesSearchPhase.Waiting, rules.SearchPhase);
        var read = rules.GitRead();
        Assert.Equal((StartSearch, 3, "runbook"), (read.Single().Step, read.Single().SearchId, read.Single().Query));

        // Minimiert, während sie wartet: freigeben, „pausiert“; der nächste GitService muss erst wieder lesen.
        var again = Shown(Active);
        again.Search(4, "x");
        again.SetStages(Minimized);
        Do(again, again.SetStages(Active), gitRead: false);
        Assert.Equal([Release, SearchPaused], Steps(again.SetStages(Minimized)));
        Assert.Equal([Create, GitActive, SearchResumed], Steps(Do(again, again.SetStages(Active), gitRead: false)));
        Assert.Empty(again.SetStages(Active));   // ohne GitRead kein Start
        Assert.Equal([StartSearch], Steps(again.GitRead()));
    }

    [Fact]
    public void Ohne_git_startet_die_Suche_nach_dem_ersten_Abgleich_wie_bisher_R11_1()
    {
        // Kein git, kein Repository, git.enabled aus oder ein Fehler: Auch dieser erste Abgleich endet und meldet GitRead (der
        // Host nimmt RefreshCompleted von GitService); dann liest FolderSearch selbst wie bisher – die Suche hängt nie.
        var rules = new CentralFilesRules();
        rules.SetStages(Active);
        rules.SetFolder(Proj);
        Do(rules, rules.SetArea(CentralAreas.Files), gitRead: false);
        Assert.Empty(rules.Search(1, "x"));
        Assert.Equal([StartSearch], Steps(rules.GitRead()));
        // GitRead ohne Gruppe oder ohne wartende Suche tut nichts; ein späteres Wiederanlegen beginnt wieder ohne git.
        Assert.Empty(new CentralFilesRules().GitRead());
        rules.SearchDone(1);
        Assert.Empty(rules.GitRead());
    }

    [Fact]
    public void Neue_Seite_setzt_Bereich_Ordner_Suche_und_Vorschau_zurueck()
    {
        var rules = Shown(Active);
        rules.Search(1, "x");
        rules.OpenPreview("c1", @"C:\proj\a.md");

        // Die Seite ist weg: freigeben ohne „pausiert“ und „vergessen“ an eine Seite, die es nicht mehr gibt.
        Assert.Equal([Release], Steps(rules.Reset()));
        Assert.Equal(CentralAreas.Sessions, rules.Area);
        Assert.Null(rules.Folder);
        Assert.Null(rules.GroupFolder);
        Assert.Equal(CentralFilesSearchPhase.None, rules.SearchPhase);
        Assert.Null(rules.PreviewTab);
        Assert.Empty(rules.Reset());
        Assert.Empty(rules.SetArea(CentralAreas.Files));   // ohne neue Auswahl kein Ordner
    }

    [Fact]
    public void Git_an_die_Zentrale_nur_mit_Zeilen_im_Ordner()
    {
        // Projekt C:\repo\app in einem Repository mit der Wurzel C:\repo: Zeilen außerhalb des Ordners fallen weg.
        static GitChange Change(string path) => new(path, path, "modified", null, false, true, []);
        var snapshot = new GitSnapshot("ok", null, "main", "abc1234", null, 0, 0,
            [Change(@"C:\repo\app\a.cs"), Change(@"C:\repo\docs\x.md"), Change(@"C:\repo\app\sub\"), Change(@"C:\repo\app\"),
             Change(@"C:\repo\application\b.cs")],
            5, [new GitCommit("abc1234", "Eintrag")], 7, DateTimeOffset.UnixEpoch);

        var inFolder = CentralFilesRules.GitInFolder(snapshot, @"C:\repo\app");
        Assert.Equal([@"C:\repo\app\a.cs", @"C:\repo\app\sub\", @"C:\repo\app\"], inFolder.Changed.Select(c => c.Path));
        Assert.Equal(3, inFolder.ChangedTotal);
        Assert.Equal(("main", 7, 1), (inFolder.Branch, inFolder.Version, inFolder.Commits.Count));   // sonst unverändert

        // Alles im Ordner (Ordner = Wurzel): derselbe Stand.
        Assert.Same(snapshot, CentralFilesRules.GitInFolder(snapshot, @"C:\repo"));

        // Gekürzte Liste (mehr als GitStatusReader.MaxChanges): wo die übrigen liegen, ist unbekannt – sie zählen weiter mit.
        var cut = snapshot with { ChangedTotal = 2005 };
        Assert.Equal(3 + 2000, CentralFilesRules.GitInFolder(cut, @"C:\repo\app").ChangedTotal);
    }

    [Fact]
    public void Ende_einer_Suche_aus_search_results()
    {
        Assert.True(CentralFilesRules.IsSearchDone(HostMessages.SearchResults(new SearchBatch(8, [], [], true, true, 0, "nicht lesbar"))));
        Assert.True(CentralFilesRules.IsSearchDone(HostMessages.SearchResults(new SearchBatch(9, [], [], true, false, 12, null))));
        Assert.False(CentralFilesRules.IsSearchDone(HostMessages.SearchResults(new SearchBatch(9, [], [], false, false, 12, null))));
        // „done“ im Ausschnitt einer Datei oder in einem Treffer zählt nicht.
        var hit = new SearchFileHit(@"C:\p\a.json", "a.json", false, 0, 1, [new LineHit(3, "{\"done\":true}", 1, 4)]);
        Assert.False(CentralFilesRules.IsSearchDone(HostMessages.SearchResults(new SearchBatch(9, [], [hit], false, false, 12, null))));
        Assert.False(CentralFilesRules.IsSearchDone("""{"type":"search-results","names":[{"done":true}],"done":false}"""));
        Assert.False(CentralFilesRules.IsSearchDone(HostMessages.SearchPaused(3, true)));
        Assert.False(CentralFilesRules.IsSearchDone("""{"type":"preview","done":true}"""));
        Assert.False(CentralFilesRules.IsSearchDone("kein json"));
        Assert.False(CentralFilesRules.IsSearchDone("""{"type":"search-results","done":tru"""));
        Assert.False(CentralFilesRules.IsSearchDone(""));
    }

    [Fact]
    public void Pausiert_als_search_results_mit_paused()
    {
        // Form eines leeren Batches (die Bausteine der Seite führen ihn ohne Änderung zusammen), dazu paused.
        Assert.Equal(
            """{"type":"search-results","id":3,"names":[],"content":[],"done":false,"truncated":false,"scanned":0,"error":null,"paused":true}""",
            HostMessages.SearchPaused(3, paused: true));
        Assert.Equal(
            """{"type":"search-results","id":4,"names":[],"content":[],"done":false,"truncated":false,"scanned":0,"error":null,"paused":false}""",
            HostMessages.SearchPaused(4, paused: false));
    }

    [Fact]
    public void Dienste_bereit_und_vergessen_als_central_files()
    {
        // ready nach jedem gelungenen Anlegen, lost nach dem Vergessen wegen eines unbekannten Ordners.
        Assert.Equal("""{"type":"central-files","state":"ready"}""", HostMessages.CentralFiles(CentralFilesStates.Ready));
        Assert.Equal("""{"type":"central-files","state":"lost"}""", HostMessages.CentralFiles(CentralFilesStates.Lost));
    }
}
