// CentralArchiveSourceTests.cs – Quelltext-Tests des Archivfensters der Zentrale (nur lesen, Anspringen der Fundstelle) im Host (App)
// Stand: 2026-12-17
using System.Text.RegularExpressions;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class CentralArchiveSourceTests
{
    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    [GeneratedRegex(@"\bcase\s+([A-Z][A-Za-z0-9]*)\b")]
    private static partial Regex CaseType();

    private static readonly string[] Tools = ["Preview", "PackAsync", "CancelPack", "MoveAsync", "OpenPackedAsync", "RequestRebuild"];

    private static string App(params string[] parts) =>
        File.ReadAllText(Path.Combine([Repository.Root(), "src", "ClaudeCockpit.App", .. parts]));

    private static string Core(params string[] parts) =>
        File.ReadAllText(Path.Combine([Repository.Root(), "src", "ClaudeCockpit.Core", .. parts]));

    /// <summary>Quelltext ohne Zeilenkommentare (Kommentare dürfen die Namen nennen).</summary>
    private static string Code(string text) => LineComment().Replace(text, "");

    /// <summary>Rumpf des Mitglieds, dessen Kopf <paramref name="head"/> enthält: bis zur nächsten Zeile, die mit vier Leerzeichen und
    /// einem Zugriffswort oder „///“ beginnt.</summary>
    private static string Body(string text, string head)
    {
        var from = text.IndexOf(head, StringComparison.Ordinal);
        Assert.True(from >= 0, $"„{head}“ nicht gefunden");
        var next = Regex.Match(text[(from + head.Length)..], @"\n    (private|public|internal|///)");
        return next.Success ? text.Substring(from, head.Length + next.Index) : text[from..];
    }

    private static readonly string[] WriterNames =
        ["ArchiveSite.Open(", "ArchiveService", "ArchiveWorker", "ArchiveLock", "archive.lock", "ConfigWriter", "ConfigStore",
         "config.json", "SaveJsonValues", "TryUpgrade", "Reopen(", "RequestSync"];

    [Fact]
    public void Zentrale_oeffnet_Orte_nur_lesend()
    {
        var source = Code(App("Hosting", "CentralArchiveSource.cs"));
        Assert.Contains("ArchiveSite.OpenReadOnly(", source);
        Assert.Contains("ArchiveAccess.Read", source);              // nur Orte, die sich wirklich lesen ließen
        Assert.Contains("CentralArchive.ReadOnlyStatus(", source);  // ruhender Stand ohne Ordnerwahl
        Assert.Matches(@"sealed class CentralArchiveSource\s*:\s*IArchiveWindowSource\b", source);
        Assert.DoesNotContain("IArchiveWindowActions", source);    // keine Werkzeuge
        foreach (var name in WriterNames)
        {
            Assert.DoesNotContain(name, source);
            Assert.DoesNotContain(name, Code(App("CentralWindow.Archive.cs")));
        }

        // Die Quelle des Fensters ist nur lesend; die Werkzeuge stehen in der zweiten Schnittstelle.
        var both = Code(App("Hosting", "IArchiveWindowSource.cs"));
        var at = both.IndexOf("interface IArchiveWindowActions", StringComparison.Ordinal);
        var from = both.IndexOf("interface IArchiveWindowSource", StringComparison.Ordinal);
        Assert.True(from >= 0 && at > from, "beide Schnittstellen in dieser Reihenfolge");
        var read = both[from..at];
        var tools = both[at..];
        foreach (var tool in Tools)
        {
            Assert.DoesNotContain(tool, read);
            Assert.Contains(tool + "(", tools);
        }
        foreach (var member in new[] { "LiveIndexes", "ArchiveStatus Status", "StatusChanged", "string DefaultFolder", "ClaudeRoots" })
            Assert.Contains(member, read);
    }

    [Fact]
    public void Archivfenster_ohne_Werkzeuge_verwirft_IsToolMessage()
    {
        var window = Code(App("ArchiveWindow.xaml.cs"));
        var route = Body(window, "private protected override void RouteCore(WebMessage message)");
        var accepts = route.IndexOf("ArchiveWindowMessages.Accepts(message", StringComparison.Ordinal);
        var tool = route.IndexOf("ArchiveWindowMessages.IsToolMessage(message)", StringComparison.Ordinal);
        var check = route.IndexOf("_actions is not { } actions", StringComparison.Ordinal);
        var reject = route.IndexOf("RejectTool(", StringComparison.Ordinal);
        var call = route.IndexOf("RouteTool(message, actions)", StringComparison.Ordinal);
        var main = route.IndexOf("switch (message)", StringComparison.Ordinal);
        Assert.True(accepts >= 0 && tool > accepts && check > tool && reject > check && call > reject && main > call,
                    "Tür, dann Werkzeug? dann ohne Werkzeuge verwerfen, dann erst der Weg der Werkzeuge, dann der übrige switch");

        // Der übrige switch kennt kein Werkzeug; jeder Fall des Werkzeug-Wegs ist eine Nachricht aus IsToolMessage.
        var mainCases = new SortedSet<string>(CaseType().Matches(route[main..]).Select(m => m.Groups[1].Value), StringComparer.Ordinal);
        var toolRoute = Body(window, "private void RouteTool(WebMessage message, IArchiveWindowActions actions)");
        var toolCases = new SortedSet<string>(CaseType().Matches(toolRoute).Select(m => m.Groups[1].Value), StringComparer.Ordinal);
        var isTool = Body(Code(Core("Bridge", "ArchiveWindowMessages.cs")), "public static bool IsToolMessage(");
        var toolTypes = new SortedSet<string>(Regex.Matches(isTool, @"\b(Archive[A-Za-z]+(?:Request|Message))\b").Select(m => m.Groups[1].Value),
                                              StringComparer.Ordinal);
        Assert.Equal(12, toolTypes.Count);
        Assert.Equal(toolTypes, toolCases);
        Assert.Empty(mainCases.Intersect(toolTypes));

        // Feste Zeile ohne Inhalt der Nachricht, nur der Typ; ohne Werkzeuge mit dem Vorsatz „Zentrale: Archivfenster: “.
        Assert.Contains("nur lesen, {type} verworfen.", Body(window, "private void RejectTool("));
        Assert.Contains("CentralPrefix = \"Zentrale: \"", window);
        Assert.Contains("ArchivePrefix = \"Archivfenster: \"", window);
        Assert.Contains("CentralArchivePrefix = CentralPrefix + ArchivePrefix", window);
        Assert.Matches(@"if \(actions is null\)[^\n]*\n\s*return new SideWindowOptions\(log, CentralArchivePrefix, CockpitOrigin\.ArchivePage \+ ReadOnlyFragment,",
                       Body(window, "private static SideWindowOptions Options("));

        // Werkzeuge nur über den geprüften Parameter: kein Feld des Dienstes, kein Zugriff über das Feld _actions.
        Assert.DoesNotContain("_service", window);
        Assert.DoesNotMatch(@"_actions\s*\??\.", window);
        foreach (Match m in Regex.Matches(window, @"(\w+)\s*\.\s*(Preview|PackAsync|CancelPack|MoveAsync|OpenPackedAsync|RequestRebuild)\s*\("))
            Assert.True(m.Groups[1].Value is "actions" or "ArchiveConfigEdit", $"Werkzeug über „{m.Groups[1].Value}“ statt „actions“");

        // Lesemodus: Startseite mit #readonly, ohne Werkzeuge keine Abfrage der Orte nach einer neuen Konfiguration.
        Assert.Contains("CockpitOrigin.ArchivePage + ReadOnlyFragment", window);
        Assert.Contains("ReadOnlyFragment = \"#readonly\"", window);
        Assert.Contains("_actions is not null", Body(window, "internal void ApplyConfig("));
    }

    [Fact]
    public void Lesequelle_gibt_nie_auf_dem_UI_Thread_frei()
    {
        var source = Code(App("Hosting", "CentralArchiveSource.cs"));
        Assert.Contains("Task.Run(", Body(source, "public ValueTask DisposeAsync()"));
        Assert.Contains("Task.Run(", Body(source, "internal static Task<CentralArchiveSource?> OpenAsync("));

        // Jedes Dispose steht in einer Methode, die nur über Task.Run aufgerufen wird.
        var disposers = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match d in Regex.Matches(source, @"\.Dispose\(\)"))
        {
            var head = Regex.Matches(source[..d.Index], @"\n    (?:private|internal|public)[^\n(]*?\s(\w+)\(").LastOrDefault();
            Assert.NotNull(head);
            disposers.Add(head.Groups[1].Value);
        }
        Assert.NotEmpty(disposers);
        foreach (var name in disposers)
        {
            Assert.DoesNotContain(name, new[] { "DisposeAsync", "OpenAsync" });
            var calls = Regex.Matches(source, $@"(?<!\w){name}\(").Count;
            var declared = Regex.Matches(source, $@"\n    (?:private|internal|public)[^\n(]*\s{name}\(").Count;
            var onPool = Regex.Matches(source, $@"Task\.Run\(\(\) => {name}\(").Count;
            Assert.True(onPool >= 1 && calls == declared + onPool, $"„{name}“ läuft nicht nur auf dem Thread-Pool");
        }

        // In der Zentrale nie ein Dispose der Orte und nie ein Warten darauf auf dem UI-Thread.
        var central = Code(App("CentralWindow.Archive.cs"));
        Assert.DoesNotContain(".Dispose()", central);
        Assert.DoesNotMatch(@"await[^;]*DisposeAsync", central);
        Assert.DoesNotContain(".Wait(", central);
        Assert.DoesNotContain(".Result", central);
        Assert.DoesNotContain("GetResult()", central);
        Assert.Matches(@"_ = \w+\.DisposeAsync\(\)", central);
    }

    [Fact]
    public void Zentrale_hat_keinen_ArchiveService()
    {
        var root = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App");
        var files = Directory.GetFiles(root, "CentralWindow*.cs");
        Assert.True(files.Length >= 12, $"nur {files.Length} Teildateien der Zentrale gefunden");
        foreach (var file in files)
        {
            var code = Code(File.ReadAllText(file));
            foreach (var name in new[] { "ArchiveService", "ArchiveWorker", "ArchiveSite.Open(", "ArchiveLock", "RequestSync" })
                Assert.False(code.Contains(name, StringComparison.Ordinal), $"{Path.GetFileName(file)} nennt {name}");
        }

        // Zentrale: Lesequelle ohne Werkzeuge, eigene Lage, Titel mit „Zentrale“.
        var central = Code(App("CentralWindow.Archive.cs"));
        Assert.Contains("new ArchiveWindow(source, null,", central);
        Assert.Contains("WindowPlacementStore.DefaultCentralArchiveWindowPath", central);
        Assert.Contains("AgentWindowPlacement.Choose(", central);
        Assert.Contains("CentralArchiveSource.OpenAsync(", central);
        Assert.Contains("\"central-archive-window.json\"", Code(App("Platform", "WindowPlacementStore.cs")));

        // Cockpit: der Dienst als Quelle und als Werkzeuge, Lage wie bisher (Verhalten gleich).
        var cockpit = Body(Code(App("MainWindow.xaml.cs")), "private void OpenOrFocusArchiveWindow()");
        Assert.Contains("new ArchiveWindow(archive, archive, _config, placement, _log, _files, _folderName, WindowPlacementStore.DefaultArchiveWindowPath,", cockpit);
        Assert.Matches(@"sealed class ArchiveService\s*:\s*IDisposable,\s*IArchiveWindowSource,\s*IArchiveWindowActions\b",
                       Code(App("Hosting", "ArchiveService.cs")));
    }

    [Fact]
    public void Im_Archiv_oeffnen_geht_ueber_den_Router_nach_dem_Loslassen_der_Tasten()
    {
        var router = Code(App("CentralWindow.xaml.cs"));
        Assert.Matches(@"case ArchiveAgentRequest (\w+):\s*\n\s*OpenArchiveAt\(\1\.Key, \1\.Query\);", router);
        Assert.DoesNotContain("noch ohne Weg", router);

        var central = Code(App("CentralWindow.Archive.cs"));
        var open = Body(central, "internal void OpenArchiveAt(string key, string? query)");
        // Form und Länge des Schlüssels prüft der Host, bevor irgendetwas öffnet.
        var valid = open.IndexOf("WebMessageParser.IsValidArchiveKey(key)", StringComparison.Ordinal);
        var wish = open.IndexOf("_archiveWish =", StringComparison.Ordinal);
        Assert.True(valid >= 0 && wish > valid, "erst prüfen, dann merken");
        Assert.Contains("_archiveOpening", open);   // ein zweiter Wunsch während des Öffnens gilt als letzter Wunsch

        var flow = Body(central, "private async Task OpenArchiveAsync()");
        var keys = flow.IndexOf("WaitArchiveKeysAsync(", StringComparison.Ordinal);   // erstes Warten, vor allem anderen
        var front = flow.IndexOf(".BringToFront()", StringComparison.Ordinal);
        var places = flow.IndexOf("ArchivePlaces(", StringComparison.Ordinal);
        var show = flow.IndexOf("ShowArchiveWindow(", StringComparison.Ordinal);
        Assert.True(keys >= 0 && front > keys && places > keys && show > places, "erst die Tasten los, dann nach vorn bzw. öffnen");
        Assert.Contains("HostTexts.CentralArchiveUnreadable", flow);   // kein lesbarer Ort → kein Fenster, Hinweis
        Assert.Contains("GoTo(", flow);

        // Ein zweiter Wunsch während des Öffnens wartet vor dem Zeigen noch einmal
        // auf die Tasten (kein keyup ins neue Fenster), und zwischen den Orten und dem Öffnen prüft der Ablauf das Schließen.
        var openAsync = flow.IndexOf("CentralArchiveSource.OpenAsync(", StringComparison.Ordinal);
        var keysAgain = flow.IndexOf("WaitArchiveKeysAsync(", openAsync < 0 ? 0 : openAsync, StringComparison.Ordinal);
        Assert.True(openAsync > places && keysAgain > openAsync && show > keysAgain, "vor dem Zeigen noch einmal auf die Tasten warten");
        var closingBetween = flow.IndexOf("ArchiveWindowClosing", places, StringComparison.Ordinal);
        Assert.True(closingBetween > places && closingBetween < openAsync, "nach den Orten prüfen, ob die Zentrale schließt");
        var afterKeys = flow.IndexOf("ArchiveWindowClosing", keysAgain, StringComparison.Ordinal);
        Assert.True(afterKeys > keysAgain && afterKeys < show, "nach dem Warten erneut prüfen, ob die Zentrale schließt");
        Assert.Contains("HeldKeys.WaitForEnterAndSpaceRelease(", Body(central, "private async Task WaitArchiveKeysAsync()"));

        // Titel und Startseite des Lesemodus.
        var showWindow = Body(central, "private void ShowArchiveWindow(");
        Assert.Contains("CentralArchiveFolder", showWindow);
        Assert.Contains("CentralArchiveFolder => WindowTexts.Current.Hub", central);
        Assert.Contains("ShowByHand()", showWindow);

        // Schließen der Zentrale: das Archivfenster nach dem Merker und vor dem Ende der Beobachtung von config.json.
        var closing = Body(router, "private void OnCentralClosing(");
        var merker = closing.IndexOf("_closingSideWindows = true", StringComparison.Ordinal);
        var archive = closing.IndexOf("CloseArchiveWindowForExit", StringComparison.Ordinal);
        var watcher = closing.IndexOf("_watcher.Dispose", StringComparison.Ordinal);
        Assert.True(merker >= 0 && archive > merker && watcher > archive, "Merker, Archivfenster zu, dann config.json nicht mehr beobachten");
    }

    [Fact]
    public void Grund_zu_wenig_Platz_aus_der_Statusdatei()
    {
        // Zentrale: der Grund kommt nur aus den Statusdateien der Cockpits (RoomOf), nie aus einer eigenen Zählung oder Platzprüfung.
        var sessions = Code(App("CentralWindow.Sessions.cs"));
        var read = Body(sessions, "private void OnCockpitsRead(");
        Assert.Contains("CentralArchive.RoomOf(cockpits)", read);
        Assert.Contains("SendArchiveState(force: false)", read);
        // Wegfall des Raums (gesetzt → null): die Orte neu nach der Regel der geänderten Konfiguration (Stufe Poll sofort,
        // minimiert beim Wiederherstellen), über denselben Weg wie config.json – das Lesen selbst läuft im Thread-Pool.
        Assert.Contains("ReloadArchivePlaces(", read);
        var reload = Body(sessions, "private void ReloadArchivePlaces(");
        Assert.Contains("CentralConfigChange.ArchiveReload(", reload);
        Assert.Contains("LoadArchivePastAsync(force: true)", reload);
        Assert.Contains("_archiveReloadPending = true", reload);
        Assert.Contains("ReloadArchivePlaces(", Body(sessions, "private void OnSessionsConfigChanged("));
        Assert.Contains("_archiveRoom", Body(Code(App("CentralWindow.Artifacts.cs")), "private void SendArchiveState("));
        Assert.Contains("HostMessages.CentralArchive(Config.ArchiveEnabled, places.Readable, places.Places, _archiveRoom)",
                        Code(App("CentralWindow.Artifacts.cs")));
        foreach (var file in Directory.GetFiles(Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App"), "CentralWindow*.cs"))
        {
            var code = Code(File.ReadAllText(file));
            foreach (var name in new[] { "ArchiveDefaultPlace", "ProjectsBytes", "DriveInfo", "FreeBytesOf" })
                Assert.False(code.Contains(name, StringComparison.Ordinal), $"{Path.GetFileName(file)} nennt {name} (AS16: die Zentrale zählt nie)");
        }

        // Cockpit: der Raum des Archivdienstes geht in den Schnappschuss; ein geänderter Raum stößt die Statusdatei über den
        // Dispatcher an (Vergleich unter _archiveBannerGate, vor dem frühen Ende der Hinweise).
        var central = Code(App("MainWindow.Central.cs"));
        Assert.Contains("CockpitStatusSnapshot.From(facts, _archive.Status.Room)", Body(central, "private CockpitStatus BuildCockpitStatus("));
        var offer = Body(central, "private void OfferArchiveRoomForCentral(");
        Assert.Contains("lock (_archiveBannerGate)", offer);
        Assert.Contains("Dispatcher.BeginInvoke(", offer);
        Assert.Contains("UpdateCockpitStatus", offer);
        var status = Body(Code(App("MainWindow.xaml.cs")), "private void OnArchiveStatus(");
        var room = status.IndexOf("OfferArchiveRoomForCentral(status)", StringComparison.Ordinal);
        var early = status.IndexOf("return;", StringComparison.Ordinal);
        Assert.True(room >= 0 && (early < 0 || room < early), "Raum für die Statusdatei vor dem frühen Ende der Hinweise");
    }

    [Fact]
    public void Zentrale_liest_nach_dem_Einrichten_neu()
    {
        // Das Einrichten am Standardort ändert config.json nie und meldet bei genug Platz keinen Raum: Die Zentrale sieht im
        // Takt der Statusdateien nach (CentralArchiveDefaultProbe: nur Archiv an, ohne archive.folder, ohne gelesenen Standardort,
        // nicht minimiert, höchstens eine Prüfung, höchstens alle 10 s), die Datei nur auf dem Thread-Pool, und liest beim Wechsel
        // auf „vorhanden“ die Orte über denselben Weg wie config.json neu.
        var sessions = Code(App("CentralWindow.Sessions.cs"));
        Assert.Contains("private readonly CentralArchiveDefaultProbe _defaultProbe = new();", sessions);
        var read = Body(sessions, "private void OnCockpitsRead(");
        Assert.Contains("ProbeArchiveDefault()", read);
        Assert.DoesNotContain("HasArchive", read);   // nie auf dem UI-Thread
        var probe = Body(sessions, "private void ProbeArchiveDefault(");
        Assert.Contains("_defaultProbe.TryBegin(Config, _stages, Now())", probe);
        Assert.Contains("_startup.ArchiveDefaultFolder", probe);   // auch --cockpit-archive-default (StartupState)
        Assert.DoesNotContain("HasArchive", probe);
        var check = Body(sessions, "private async Task ProbeArchiveDefaultAsync(");
        var pool = check.IndexOf("await Task.Run(() => ArchiveRequests.HasArchive(", StringComparison.Ordinal);
        var end = check.IndexOf("_defaultProbe.End(", StringComparison.Ordinal);
        var reload = check.IndexOf("ReloadArchivePlaces(new CentralConfigChange(ClaudePath: false, Archive: true))", StringComparison.Ordinal);
        Assert.True(pool >= 0 && end > pool && reload > end, "erst auf dem Thread-Pool prüfen, dann End, nur beim Wechsel neu lesen");
        Assert.Single(Regex.Matches(sessions, @"_defaultProbe\.TryBegin\("));
        Assert.Single(Regex.Matches(sessions, @"_defaultProbe\.End\("));
        // Jedes Lesen der Orte sagt dem Nachsehen, ob es den Standardort gesehen hat (sonst prüfte die Zentrale ihn ewig weiter).
        var load = Body(sessions, "private async Task LoadArchivePastAsync(");
        Assert.Contains("_defaultProbe.Seen(", load);
        Assert.Contains("ArchiveRequests.HasArchive(archiveDefault)", Body(sessions, "private static (IReadOnlyList<PastSession> Past,"));
    }
}
