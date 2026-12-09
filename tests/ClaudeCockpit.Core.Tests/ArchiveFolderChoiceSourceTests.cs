// ArchiveFolderChoiceSourceTests.cs – Quelltext-Tests der Ordnerwahl des Archivs im Host (Archivfenster und Hinweisleiste)
// Stand: 2026-12-05
using System.Text.RegularExpressions;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class ArchiveFolderChoiceSourceTests
{
    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    // Beginn eines Mitglieds: vier Leerzeichen, dann weder Leerraum noch Kommentar, Attribut oder Klammer.
    [GeneratedRegex(@"\n    (?![\s/{}\[])[^\n]*")]
    private static partial Regex MemberStart();

    // Protokollzeile mit Interpolation (Log.… im Archivfenster, _log.… im Hauptfenster).
    [GeneratedRegex(@"\b_?[Ll]og\.(?:Info|Warn|Error)\(\$""(?<text>(?:[^""\\]|\\.)*)""")]
    private static partial Regex LogLine();

    // Löcher einer Interpolation, die einen Pfad tragen könnten (gewählter, bisheriger und neuer Ort, Projekt).
    [GeneratedRegex(@"\{[^{}]*\b(?:target|old|chosen|project|From|To|FolderName|folder|start)\b[^{}]*\}")]
    private static partial Regex PathHole();

    private static string App(params string[] parts) =>
        File.ReadAllText(Path.Combine([Repository.Root(), "src", "ClaudeCockpit.App", .. parts]));

    /// <summary>Quelltext ohne Zeilenkommentare (Kommentare dürfen die Namen nennen).</summary>
    private static string Code(string text) => LineComment().Replace(text, "");

    private static string Window() => Code(App("ArchiveWindow.xaml.cs"));

    private static string Banner() => Code(App("MainWindow.ArchiveFolder.cs"));

    private static string Choice() => Code(App("Hosting", "ArchiveFolderChoice.cs"));

    /// <summary>Rumpf des Mitglieds, dessen Kopf <paramref name="head"/> enthält: bis zum Beginn des nächsten Mitglieds.</summary>
    private static string Body(string text, string head)
    {
        var from = text.IndexOf(head, StringComparison.Ordinal);
        Assert.True(from >= 0, $"„{head}“ nicht gefunden");
        var next = MemberStart().Match(text, from + head.Length);
        return next.Success ? text[from..next.Index] : text[from..];
    }

    /// <summary>Text vom Kopf des Mitglieds, in dem <paramref name="index"/> liegt, bis <paramref name="index"/>.</summary>
    private static string Before(string text, int index)
    {
        var head = MemberStart().Matches(text[..index]).LastOrDefault();
        Assert.NotNull(head);
        return text[head.Index..index];
    }

    private static int Count(string text, string part) => Regex.Matches(text, Regex.Escape(part)).Count;

    [Fact]
    public void ArchiveWindow_prueft_nur_ueber_ArchiveFolderChoice()
    {
        var window = Window();
        Assert.DoesNotContain("CheckFolderOnDisk(", window);
        Assert.DoesNotContain("SaveJsonValues(", window);
        Assert.DoesNotContain("private static string? CheckFolder(", window);    // gewandert nach ArchiveFolderChoice
        Assert.DoesNotContain("private static bool IsNetworkDrive(", window);
        Assert.DoesNotContain("private static List<string> FinalRoots(", window);
        Assert.Contains("ArchiveFolderChoice.SaveAsync(", window);

        // Prüfen nur auf dem Thread-Pool (Dateizugriffe; Netzlaufwerk zuerst, Endpfad gegen Claudes Ordner).
        foreach (var file in new[] { window, Banner() })
        {
            var checks = Count(file, "ArchiveFolderChoice.Check(");
            Assert.True(checks >= 1, "ArchiveFolderChoice.Check fehlt");
            Assert.Equal(checks, Count(file, "Task.Run(() => ArchiveFolderChoice.Check("));
        }

        // ArchiveFolderChoice: Regeln aus Core, Schreiben gezielt und mit zweitem Versuch auf dem Thread-Pool.
        var choice = Choice();
        Assert.Contains("internal static class ArchiveFolderChoice", choice);
        Assert.Contains("ArchivePathRules.CheckFolderOnDisk(chosen, IsNetworkDrive, Directory.Exists, FinalPath.OfDirectory, FinalRoots(", choice);
        var save = Body(choice, "public static Task<string?> SaveAsync(");
        Assert.Contains("Task.Run(", save);
        Assert.Contains("ArchiveConfigEdit.SaveWithRetry(() => ConfigStore.SaveJsonValues(StartupState.ConfigPath,", save);
        Assert.Contains("DriveType.Network", Body(choice, "public static bool IsNetworkDrive("));
        Assert.Contains("FinalPath.OfDirectory(", Body(choice, "public static List<string> FinalRoots("));
    }

    [Fact]
    public void Hauptfenster_schreibt_ueber_ArchiveFolderChoice()
    {
        var banner = Banner();
        Assert.Contains("ArchiveFolderChoice.SaveAsync", banner);
        Assert.Contains("ArchiveConfigEdit.SetDefault", banner);
        Assert.DoesNotContain("SaveJsonValues(", banner);
        Assert.DoesNotContain("ConfigStore", banner);
        // Ohne Frage, aber mit dem geltenden Ort: ein inzwischen von einem anderen Cockpit gesetzter archive.folder
        // mit Archiv wird früherer Ort statt still überschrieben. Berechnet im Lambda von SaveAsync (Thread-Pool, dort liest
        // HasArchive die Platte); den Standardort liest der Aufrufer vorher auf dem UI-Thread.
        var save = Body(banner, "private async Task ApplyBannerArchiveFolderAsync(");
        var suggested = save.IndexOf("var suggested = _archive.DefaultFolder;", StringComparison.Ordinal);
        var saveCall = save.IndexOf("ArchiveFolderChoice.SaveAsync(", StringComparison.Ordinal);
        Assert.True(suggested >= 0 && saveCall > suggested, "Standardort vor dem Thread-Pool lesen");
        Assert.Contains("ArchiveConfigEdit.SetDefault(c, ArchiveConfigEdit.EffectiveDefault(c, suggested, ArchiveRequests.HasArchive), target, moved: false, ArchiveRequests.HasArchive)", save);
        Assert.DoesNotContain("SetDefault(c, null,", banner);
        Assert.DoesNotContain("MoveAsync(", banner);
        Assert.Contains("HostTexts.ArchiveLocationsNotSaved(", banner);

        // Keine anderen MainWindow-Teile schreiben archive.* (nur über ArchiveFolderChoice).
        var others = Directory.EnumerateFiles(Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App"), "MainWindow*.cs")
            .Where(file => Path.GetFileName(file) != "MainWindow.ArchiveFolder.cs");
        foreach (var file in others)
            Assert.DoesNotContain("ArchiveConfigEdit.", Code(File.ReadAllText(file)));
    }

    [Fact]
    public void Ordnerwahl_ohne_Frage_leert_eine_offene_Frage()
    {
        // Eine Antwort auf die alte Frage darf keinen neueren Ort überschreiben.
        var apply = Body(Window(), "private async Task ApplyFolderAsync(");
        var branch = apply.IndexOf("if (plan.Old is not { } old)", StringComparison.Ordinal);
        var clear = apply.IndexOf("_folderPending.Clear()", branch < 0 ? 0 : branch, StringComparison.Ordinal);
        var write = apply.IndexOf("SaveLocationsAsync(", branch < 0 ? 0 : branch, StringComparison.Ordinal);
        var open = apply.IndexOf("_folderPending.Open(", StringComparison.Ordinal);
        Assert.True(branch >= 0 && clear > branch && write > clear && clear < open,
                    "Zweig ohne Frage: _folderPending.Clear() vor dem Schreiben");
    }

    [Fact]
    public void Ohne_Verschieben_mit_dem_Ort_der_beim_Schreiben_gilt()
    {
        // Die Frage kann lange offen sein. Ändert sich archive.folder in der Zeit (eigenes Verschieben, ein anderes Cockpit), darf
        // „Nein“ den neuen Ort nicht ohne Spur überschreiben: Den geltenden Ort rechnet das Lambda von SaveAsync aus der
        // Konfiguration beim Schreiben (ArchiveConfigEdit.SetWithoutMove, Thread-Pool – HasArchive liest die Platte); den Standardort
        // liest das Fenster vorher auf dem UI-Thread. Der gemerkte Ort der Frage gilt nur noch für „Ja“.
        var window = Window();
        const string write = "ArchiveConfigEdit.SetWithoutMove(c, defaultFolder, isDefault, ";
        Assert.DoesNotContain("moved: false", window);   // jedes Schreiben ohne Verschieben geht über SetWithoutMove

        const string keepCase = "case ArchiveFolderAnswerMessage.Keep:";
        var keep = window.IndexOf(keepCase, StringComparison.Ordinal);
        Assert.True(keep >= 0, "Fall „Nein“ fehlt");
        var rest = window[(keep + keepCase.Length)..];
        var end = Regex.Match(rest, @"\bcase\b|\bdefault\b|\n    \}");
        var keepBody = end.Success ? rest[..end.Index] : rest;
        Assert.Contains(write + "q.Project, q.To, ArchiveRequests.HasArchive)", keepBody);
        Assert.DoesNotContain("effectiveDefault", keepBody);
        var answer = Body(window, "private void AnswerFolder(");
        var read = answer.IndexOf("var defaultFolder = _source.DefaultFolder;", StringComparison.Ordinal);
        Assert.True(read >= 0 && read < answer.IndexOf(keepCase, StringComparison.Ordinal), "Standardort vor dem Thread-Pool lesen");
        Assert.Contains("MoveFolderAsync(q, effectiveDefault, reply, actions)", answer);   // „Ja“ behält den Ort von vor der Frage

        var apply = Body(window, "private async Task ApplyFolderAsync(");
        var branch = apply.IndexOf("if (plan.Old is not { } old)", StringComparison.Ordinal);
        var open = apply.IndexOf("_folderPending.Open(", StringComparison.Ordinal);
        Assert.True(branch >= 0 && open > branch, "Zweig ohne Frage vor der Frage");
        var noQuestion = apply[branch..open];
        Assert.Contains(write + "project, target, ArchiveRequests.HasArchive)", noQuestion);
        Assert.DoesNotContain("plan.EffectiveDefault", noQuestion);
        var readApply = apply.IndexOf("var defaultFolder = _source.DefaultFolder;", StringComparison.Ordinal);
        Assert.True(readApply >= 0 && readApply < branch, "Standardort vor dem Thread-Pool lesen");
    }

    [Fact]
    public void Ablageorte_wissen_ob_der_Dienst_einrichtet()
    {
        // „wird eingerichtet“ nur, wenn dieser Archivdienst den Standardort einrichten wird (ArchiveWorker.SetsUpDefault), sonst
        // „nicht eingerichtet“; die Zentrale (nur lesen) richtet nie ein.
        Assert.Contains("ArchiveRequests.Locations(Config, _source.DefaultFolder, _source.Status.Room, ArchiveSpace.FreeBytesOf, setsUp: _source.SetsUpDefault)",
                        Window());
        Assert.Contains("bool SetsUpDefault { get; }", Code(App("Hosting", "IArchiveWindowSource.cs")));
        Assert.Contains("public bool SetsUpDefault => _worker.SetsUpDefault;", Code(App("Hosting", "ArchiveService.cs")));
        Assert.Contains("public bool SetsUpDefault => false;", Code(App("Hosting", "CentralArchiveSource.cs")));
    }

    [Fact]
    public void Antwort_nur_in_RouteTool()
    {
        var window = Window();
        var answers = Regex.Matches(window, @"\bcase ArchiveFolderAnswerMessage\b(?!\.)");   // der Fall des Typs, nicht die Wahl
        Assert.Single(answers);
        var at = answers[0].Index;
        const string routeHead = "private void RouteTool(WebMessage message, IArchiveWindowActions actions)";
        var route = window.IndexOf(routeHead, StringComparison.Ordinal);
        var routeEnd = route + Body(window, routeHead).Length;
        Assert.True(route >= 0 && at > route && at < routeEnd, "archive-folder-answer nur im Weg der Werkzeuge (RouteTool)");

        // Die offene Frage löst nur die Antwort ein (genau einmal), Handschlag und Schließen verwerfen sie.
        Assert.Equal(1, Count(window, "_folderPending.Take("));
        Assert.Equal(1, Count(window, "_folderPending.Open("));
        Assert.Contains("_folderPending.Clear()", Body(window, "private void SendHandshake()"));
        Assert.Contains("_folderPending.Clear()", Body(window, "private protected override void ReleaseOwnResources()"));
        Assert.Contains("private readonly ArchiveFolderPending _folderPending", window);

        // Frage nur, wenn ArchiveMoveRules.Ask es sagt (auf dem Thread-Pool), „Ja“ erst nach erneutem Lesen des Platzes und erst
        // nach dem Verschieben schreiben (moved: true), „Abbrechen“ schreibt nichts.
        Assert.Contains("ArchiveMoveRules.Ask(", window);
        Assert.Contains("HostMessages.ArchiveFolderAsk(", window);
        Assert.Contains("ArchiveFolderAnswerMessage.Cancel", window);
        Assert.Contains("ArchiveFolderAnswerMessage.Keep", window);
        Assert.Contains("ArchiveFolderAnswerMessage.Move", window);
        Assert.Contains("HostTexts.ArchiveMoveNoRoom", window);
        var move = window.IndexOf("actions.MoveAsync(q.From, q.To)", StringComparison.Ordinal);
        var free = window.LastIndexOf("ArchiveSpace.FreeBytesOf(q.To)", move < 0 ? 0 : move, StringComparison.Ordinal);
        var canMove = window.IndexOf("ArchiveMoveRules.CanMove(", free < 0 ? 0 : free, StringComparison.Ordinal);
        var saved = window.IndexOf("moved: true", move < 0 ? 0 : move, StringComparison.Ordinal);
        Assert.True(free >= 0 && canMove > free && move > canMove && saved > move,
                    "„Ja“: Platz am Ziel neu lesen, CanMove, verschieben, erst dann mit moved: true schreiben");

        // Der Fall „Abbrechen“ schreibt nichts und verschiebt nichts.
        const string cancelCase = "case ArchiveFolderAnswerMessage.Cancel:";
        var cancel = window.IndexOf(cancelCase, StringComparison.Ordinal);
        Assert.True(cancel >= 0, "Fall „Abbrechen“ fehlt");
        var rest = window[(cancel + cancelCase.Length)..];
        var end = Regex.Match(rest, @"\bcase\b|\bdefault\b|\n    \}");
        var body = end.Success ? rest[..end.Index] : rest;
        Assert.DoesNotContain("Save", body);
        Assert.DoesNotContain("MoveAsync", body);
    }

    [Fact]
    public void Kein_Dialog_ohne_Loslassen()
    {
        var banner = Banner();
        Assert.Equal(1, Count(banner, "new OpenFolderDialog"));
        var dialog = banner.IndexOf("new OpenFolderDialog", StringComparison.Ordinal);
        var head = Regex.Match(Before(banner, dialog), @"\s(\w+)\(");
        Assert.True(head.Success, "Methode mit dem Dialog nicht gefunden");
        var name = head.Groups[1].Value;
        Assert.Contains("ShowDialog(this)", Body(banner, name + "("));   // Besitzer: das Hauptfenster

        // Jeder Verweis auf die Methode mit dem Dialog steht in einer Methode, die vorher auf das Loslassen wartet und dann über den
        // Dispatcher geht (Muster WaitThenOpenTasksWindowAsync); sonst nirgends.
        var callers = 0;
        foreach (Match use in Regex.Matches(banner, $@"\b{name}\b"))
        {
            var before = Before(banner, use.Index);
            if (!before.TrimStart('\n').Contains('\n')) continue;   // auf der Kopfzeile: die Deklaration selbst
            callers++;
            var wait = before.IndexOf("HeldKeys.WaitForEnterRelease(", StringComparison.Ordinal);
            var dispatcher = before.IndexOf("Dispatcher.BeginInvoke(", StringComparison.Ordinal);
            Assert.True(wait >= 0 && dispatcher > wait, $"„{name}“ ohne vorheriges Warten auf HeldKeys und den Dispatcher");
        }
        Assert.True(callers >= 1, $"„{name}“ wird nicht aufgerufen");
        foreach (var other in new[] { Code(App("MainWindow.TasksWindow.cs")), Code(App("MainWindow.xaml.cs")) })
            Assert.DoesNotMatch($@"\b{name}\b", other);

        // Ist der Platzmangel vorbei, nur das Archivfenster (Frage 10); sonst der Dialog mit dem Titel und dem Elternordner.
        var method = Body(banner, name + "(");
        var room = method.IndexOf("_archive.Status.Room", StringComparison.Ordinal);
        var window = method.IndexOf("OpenOrFocusArchiveWindow()", StringComparison.Ordinal);
        Assert.True(room >= 0 && window > room && method.IndexOf("new OpenFolderDialog", StringComparison.Ordinal) > window,
                    "erst Room prüfen und ggf. nur das Archivfenster öffnen, dann der Dialog");
        Assert.Contains("CockpitTexts.Current.ArchiveFolderDialogTitle", method);
        Assert.Contains("Path.GetDirectoryName(", method);
    }

    [Fact]
    public void Frage_ohne_Pfad_im_Protokoll()
    {
        foreach (var (file, text) in new[] { ("ArchiveWindow.xaml.cs", Window()), ("MainWindow.ArchiveFolder.cs", Banner()) })
        {
            var lines = LogLine().Matches(text).Select(m => m.Groups["text"].Value).ToList();
            Assert.NotEmpty(lines);
            foreach (var line in lines)
                Assert.False(PathHole().IsMatch(line), $"{file}: Protokollzeile mit Pfad: {line}");
            // Auch was SaveLocationsAsync ins Protokoll schreibt (Parameter what), trägt keinen Pfad.
            foreach (Match what in Regex.Matches(text, @"\$""(?<text>Ablageort[^""]*)"""))
                Assert.False(PathHole().IsMatch(what.Groups["text"].Value), $"{file}: Text mit Pfad: {what.Value}");
        }

        // Die festen Zeilen des Ablaufs – wörtlich.
        var window = Window();
        Assert.Contains("{LogPrefix}Ablageort – Frage gestellt.", window);
        Assert.Contains("{LogPrefix}Ablageort – Antwort ohne offene Frage verworfen.", window);
        Assert.Contains("{LogPrefix}Ablageort – Wechsel abgebrochen.", window);
        var banner = Banner();
        Assert.Contains("\"Hinweisleiste: Ordner wählen – Archivfenster geöffnet.\"", banner);
        Assert.Contains("\"Hinweisleiste: Ablageort gewählt (Standard).\"", banner);
    }

    [Fact]
    public void Hinweisleiste_mit_Knopf_und_Warnsymbol()
    {
        var main = Code(App("MainWindow.xaml.cs"));
        var show = Body(main, "private void ShowArchiveBanners(");
        Assert.Contains("banner.ChooseFolder", show);
        Assert.Contains("new BannerAction(BannerActions.ArchiveFolder, HostTexts.ArchiveChooseFolderAction, \"default\")", show);

        // Warnsymbol: OnArchiveStatus rechnet ArchiveSchedule.Alert vor dem frühen Ende der Hinweise, der Handschlag schickt den
        // letzten Wert; der Vergleich unter _archiveBannerGate.
        var status = Body(main, "private void OnArchiveStatus(");
        var alert = status.IndexOf("OfferArchiveAlert(status)", StringComparison.Ordinal);
        var early = status.IndexOf("return;", StringComparison.Ordinal);
        Assert.True(alert >= 0 && (early < 0 || alert < early), "Warnsymbol vor dem frühen Ende der Hinweise");
        Assert.Contains("SendArchiveAlert(", Body(main, "private void SendHandshake()"));
        var banner = Banner();
        var offer = Body(banner, "private void OfferArchiveAlert(");
        Assert.Contains("ArchiveSchedule.Alert(status)", offer);
        Assert.Contains("lock (_archiveBannerGate)", offer);
        Assert.Contains("Dispatcher.BeginInvoke(", offer);
        Assert.Contains("HostMessages.ArchiveAlert(", Body(banner, "private void SendArchiveAlert("));

        // banner-action verzweigt nach id: archive-folder vor keep-cron.
        var action = Body(Code(App("MainWindow.TasksWindow.cs")), "void IRouterWindow.BannerAction(string id, string data)");
        var archive = action.IndexOf("BannerActions.ArchiveFolder", StringComparison.Ordinal);
        var keep = action.IndexOf("BannerActions.KeepCron", StringComparison.Ordinal);
        Assert.True(archive >= 0 && keep > archive, "banner-action: archive-folder vor keep-cron");
    }
}
