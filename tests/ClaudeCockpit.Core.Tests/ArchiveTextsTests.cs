// ArchiveTextsTests.cs – Texte des Archivs im Kern in beiden Sprachen, Verweigerungen mit Code
// Zweck: Deutsch bleibt wortgleich (die Werte aus main als Literale), Englisch nach Glossar
//        und ohne deutsche Zeichen; Fassade gleich Texttyp; eine eigene Verweigerung kommt unter jeder Sprache als solche an
//        (Code statt verglichenem Satz), ein deutscher Satz allein ist keine; CombinePreviews entscheidet nach Code.
// Stand: 2026-12-07
using System.Globalization;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Texts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveTextsTests
{
    private static readonly CultureInfo DeDe = new("de-DE");
    private static readonly CultureInfo EnUs = new("en-US");
    private const long GiB = 1L << 30;

    private static IDisposable Language(UiLanguage language) => UiText.Use(language, language == UiLanguage.En ? EnUs : DeDe);

    /// <summary>Alle Mitglieder mit Beispielwerten: Name, Wert des Texttyps.</summary>
    private static IEnumerable<(string Name, string Value)> Members()
    {
        var t = ArchiveTexts.Current;
        yield return (nameof(t.NotRunningText), t.NotRunningText);
        yield return (nameof(t.BusyText), t.BusyText);
        yield return (nameof(t.UnreachableText), t.UnreachableText);
        yield return (nameof(t.InvalidPathText), t.InvalidPathText);
        yield return (nameof(t.PackedLaterText), t.PackedLaterText);
        yield return (nameof(t.OtherVersionText), t.OtherVersionText);
        yield return (nameof(t.FutureRefusal), t.FutureRefusal);
        yield return (nameof(t.EmptyRefusal), t.EmptyRefusal);
        yield return (nameof(t.SpaceError), t.SpaceError);
        yield return (nameof(t.IndexSpaceRefusal), t.IndexSpaceRefusal((2L << 30) + (100L << 20)));
        yield return (nameof(t.NestedError), t.NestedError);
        yield return (nameof(t.MissingError), t.MissingError);
        yield return (nameof(t.TargetArchiveError), t.TargetArchiveError);
        yield return (nameof(t.TargetBusyError), t.TargetBusyError);
        yield return (nameof(t.OpenDatabaseError), t.OpenDatabaseError);
        yield return (nameof(t.UnderClaudeFolder), t.UnderClaudeFolder);
        yield return (nameof(t.UnderClaudeZip), t.UnderClaudeZip);
        yield return (nameof(t.TargetNeedsRoom), t.TargetNeedsRoom(5L << 30));
        yield return (nameof(t.TargetNoRoom), t.TargetNoRoom);
        yield return (nameof(t.TargetNameTaken), t.TargetNameTaken);
        yield return (nameof(t.CopyMismatch), t.CopyMismatch);
        yield return (nameof(t.MoveFailedDetail), t.MoveFailedDetail("Access denied"));
        yield return (nameof(t.MoveLeftovers) + "(1)", t.MoveLeftovers(1));
        yield return (nameof(t.MoveLeftovers) + "(3)", t.MoveLeftovers(3));
        yield return (nameof(t.NotLocalText), t.NotLocalText);
        yield return (nameof(t.NetworkFolderText), t.NetworkFolderText);
        yield return (nameof(t.NetworkZipText), t.NetworkZipText);
        yield return (nameof(t.ZipNotLocalText), t.ZipNotLocalText);
        yield return (nameof(t.ChangedText), t.ChangedText);
        yield return (nameof(t.FailedText), t.FailedText);
        yield return (nameof(t.UnknownAgentText), t.UnknownAgentText);
        yield return (nameof(t.TermTooShort), t.TermTooShort);
        yield return (nameof(t.SetUpText), t.SetUpText(@"C:\U\archiv"));
        yield return (nameof(t.SpaceText) + "(zahl)", t.SpaceText(80L << 20, "F:"));
        yield return (nameof(t.SpaceText) + "(ohne)", t.SpaceText(null, "F:"));
        yield return (nameof(t.RoomText) + "(C:)", t.RoomText(new ArchiveRoom("C:", (long)(6.25 * GiB), 7 * GiB)));
        yield return (nameof(t.RoomText) + @"(D:\)", t.RoomText(new ArchiveRoom(@"D:\", 0, 7 * GiB + 1)));
        yield return (nameof(t.ArchiveFileGone), t.ArchiveFileGone("a.jsonl"));
        yield return (nameof(t.ArchivePackFailed), t.ArchivePackFailed);
        yield return (nameof(t.ArchiveOpenPackedFailed), t.ArchiveOpenPackedFailed);
        yield return (nameof(t.ArchiveMoveFailed), t.ArchiveMoveFailed);
        yield return (nameof(t.ArchiveMoved) + "(1)", t.ArchiveMoved(1));
        yield return (nameof(t.ArchiveMoved) + "(5)", t.ArchiveMoved(5));
        yield return (nameof(t.ArchiveMovedNotSaved), t.ArchiveMovedNotSaved(@"G:\Neu", "gesperrt"));
        yield return (nameof(t.ArchiveMoveNoRoom), t.ArchiveMoveNoRoom);
    }

    [Fact]
    public void ArchiveTexts_deutsch_wortgleich()
    {
        using var _ = Language(UiLanguage.De);
        var expected = new Dictionary<string, string>
        {
            ["NotRunningText"] = "Der Archivdienst läuft nicht.",
            ["BusyText"] = "Den Ablageort benutzt gerade ein anderes Cockpit.",
            ["UnreachableText"] = "Der Ablageort ist nicht erreichbar.",
            ["InvalidPathText"] = "Ungültiger Pfad.",
            ["PackedLaterText"] = "Den Index dieses gepackten Archivs legt gerade ein anderes Cockpit an; bitte später erneut öffnen.",
            ["OtherVersionText"] = "Dieses Archiv hat einen anderen Stand als dieses Cockpit.",
            ["FutureRefusal"] = "Der Zeitraum muss vor heute enden.",
            ["EmptyRefusal"] = "Im Zeitraum liegen keine Sitzungen.",
            ["SpaceError"] = "Zu wenig Platz zum Packen.",
            ["IndexSpaceRefusal"] = "Zu wenig Platz: Für das Aufräumen des Index werden 2,1 GB gebraucht.",
            ["NestedError"] = "Das Ziel darf weder der Ablageort sein noch in ihm liegen oder ihn enthalten.",
            ["MissingError"] = "Den Ablageort gibt es nicht.",
            ["TargetArchiveError"] = "Am Ziel liegt schon ein Archiv.",
            ["TargetBusyError"] = "Das Ziel ist belegt.",
            ["OpenDatabaseError"] = "Eine Datenbank am Ablageort ist noch geöffnet.",
            ["UnderClaudeFolder"] = "Das Ziel liegt in Claudes Ordner; dort legt das Cockpit nichts an.",
            ["UnderClaudeZip"] = "Dieses gepackte Archiv liegt in Claudes Ordner. Dort legt das Cockpit nichts an – bitte die Datei zuerst an einen anderen Ort kopieren.",
            ["TargetNeedsRoom"] = "Am Ziel ist nicht genug Platz: Gebraucht werden 5,0 GB.",
            ["TargetNoRoom"] = "Am Ziel ist nicht genug Platz.",
            ["TargetNameTaken"] = "Am Ziel liegt schon eine Datei mit demselben Namen.",
            ["CopyMismatch"] = "Die Kopie am Ziel stimmt nicht mit dem Original überein.",
            ["MoveFailedDetail"] = "Verschieben fehlgeschlagen: Access denied",
            ["MoveLeftovers(1)"] = "Verschoben; am alten Ort ließen sich 1 Dateien nicht löschen.",
            ["MoveLeftovers(3)"] = "Verschoben; am alten Ort ließen sich 3 Dateien nicht löschen.",
            ["NotLocalText"] = "Als Ablageort gehen nur Ordner auf einem lokalen Laufwerk.",
            ["NetworkFolderText"] = "Netzlaufwerke gehen nicht als Ablageort: Die Datenbank des Archivs braucht ein lokales Laufwerk.",
            ["NetworkZipText"] = "Gepackte Archive auf einem Netzlaufwerk öffnet das Cockpit nicht – bitte die Datei zuerst auf ein lokales Laufwerk kopieren.",
            ["ZipNotLocalText"] = "Gepackte Archive öffnet das Cockpit nur von einem lokalen Laufwerk.",
            ["ChangedText"] = "Das Archiv hat sich gerade geändert – bitte erneut suchen.",
            ["FailedText"] = "Die Anfrage an das Archiv ist gescheitert; Einzelheiten stehen im Protokoll.",
            ["UnknownAgentText"] = "Dieser Agent liegt nicht (mehr) im Archiv.",
            ["TermTooShort"] = "Jeder Suchbegriff braucht mindestens 3 Zeichen.",
            ["SetUpText"] = "Archiv eingerichtet: Gespräche werden in C:\\U\\archiv gesichert und sind in der Zentrale durchsuchbar – ändern über „Archiv“ › „Ablageorte …“.",
            ["SpaceText(zahl)"] = "Wenig Platz für das Archiv: 80 MB frei auf F: – Zeitraum packen oder Ablageort ändern",
            ["SpaceText(ohne)"] = "Wenig Platz für das Archiv auf F: – Zeitraum packen oder Ablageort ändern",
            ["RoomText(C:)"] = "Zu wenig Platz für das Archiv auf C: 6,2 GB frei, etwa 17 GB nötig – anderen Ordner wählen",
            ["RoomText(D:\\)"] = "Zu wenig Platz für das Archiv auf D:\\: 0 GB frei, etwa 18 GB nötig – anderen Ordner wählen",
            ["ArchiveFileGone"] = "Die Datei gibt es nicht mehr: a.jsonl",
            ["ArchivePackFailed"] = "Packen gescheitert; Einzelheiten stehen im Protokoll.",
            ["ArchiveOpenPackedFailed"] = "Das gepackte Archiv ließ sich nicht öffnen; Einzelheiten stehen im Protokoll.",
            ["ArchiveMoveFailed"] = "Verschieben gescheitert; Einzelheiten stehen im Protokoll.",
            ["ArchiveMoved(1)"] = "Archiv verschoben (1 Dateien).",
            ["ArchiveMoved(5)"] = "Archiv verschoben (5 Dateien).",
            ["ArchiveMovedNotSaved"] = "Das Archiv liegt jetzt in G:\\Neu, aber die Ablageorte wurden nicht gespeichert (gesperrt). Bitte G:\\Neu unter „Ablageorte …“ als Ort wählen.",
            ["ArchiveMoveNoRoom"] = "Am Ziel ist zu wenig Platz zum Mitnehmen – nichts verschoben.",
        };
        var members = Members().ToList();
        Assert.Equal(expected.Count, members.Count);
        foreach (var (name, value) in members)
            Assert.Equal(expected[name], value);
    }

    [Fact]
    public void ArchiveTexts_englisch_ohne_deutsche_Zeichen()
    {
        using var _ = Language(UiLanguage.En);
        foreach (var (name, value) in Members())
        {
            Assert.False(string.IsNullOrWhiteSpace(value), name);
            Assert.True(value.IndexOfAny("äöüÄÖÜß„“".ToCharArray()) < 0, $"{name}: deutsche Zeichen in '{value}'");
        }
    }

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void Fassaden_gleich_ArchiveTexts(UiLanguage language)
    {
        using var _ = Language(language);
        var t = ArchiveTexts.Current;
        Assert.Equal(t.ArchiveFileGone("x.jsonl"), HostTexts.ArchiveFileGone("x.jsonl"));
        Assert.Equal(t.ArchivePackFailed, HostTexts.ArchivePackFailed);
        Assert.Equal(t.ArchiveOpenPackedFailed, HostTexts.ArchiveOpenPackedFailed);
        Assert.Equal(t.ArchiveMoveFailed, HostTexts.ArchiveMoveFailed);
        Assert.Equal(t.ArchiveMoved(2), HostTexts.ArchiveMoved(2));
        Assert.Equal(t.ArchiveMovedNotSaved("T", "r"), HostTexts.ArchiveMovedNotSaved("T", "r"));
        Assert.Equal(t.ArchiveMoveNoRoom, HostTexts.ArchiveMoveNoRoom);
        // Die alten Konstanten sind Eigenschaften gleichen Namens und folgen der Sprache.
        Assert.Equal(t.NotRunningText, ArchiveWorker.NotRunningText);
        Assert.Equal(t.BusyText, ArchiveWorker.BusyText);
        Assert.Equal(t.UnreachableText, ArchiveWorker.UnreachableText);
        Assert.Equal(t.InvalidPathText, ArchiveWorker.InvalidPathText);
        Assert.Equal(t.PackedLaterText, ArchiveWorker.PackedLaterText);
        Assert.Equal(t.OtherVersionText, ArchiveWorker.OtherVersionText);
        Assert.Equal(t.FutureRefusal, ArchivePacker.FutureRefusal);
        Assert.Equal(t.EmptyRefusal, ArchivePacker.EmptyRefusal);
        Assert.Equal(t.SpaceError, ArchivePacker.SpaceError);
        Assert.Equal(t.NestedError, ArchiveMover.NestedError);
        Assert.Equal(t.MissingError, ArchiveMover.MissingError);
        Assert.Equal(t.TargetArchiveError, ArchiveMover.TargetArchiveError);
        Assert.Equal(t.TargetBusyError, ArchiveMover.TargetBusyError);
        Assert.Equal(t.OpenDatabaseError, ArchiveMover.OpenDatabaseError);
        Assert.Equal(t.UnderClaudeFolder, ArchiveMover.UnderClaudeError);
        Assert.Equal(t.UnderClaudeZip, PackedArchive.UnderClaudeError);
        Assert.Equal(t.NotLocalText, ArchivePathRules.NotLocalText);
        Assert.Equal(t.NetworkFolderText, ArchivePathRules.NetworkFolderText);
        Assert.Equal(t.NetworkZipText, ArchivePathRules.NetworkZipText);
        Assert.Equal(t.ZipNotLocalText, ArchivePathRules.ZipNotLocalText);
        Assert.Equal(t.ChangedText, ArchiveRequests.ChangedText);
        Assert.Equal(t.FailedText, ArchiveRequests.FailedText);
        Assert.Equal(t.UnknownAgentText, ArchiveRequests.UnknownAgentText);
        Assert.Equal(t.TermTooShort, ArchiveQuery.TooShort);
        Assert.Equal(t.SetUpText("F"), ArchiveSchedule.SetUpText("F"));
        Assert.Equal(t.SpaceText(null, "F:"), ArchiveSchedule.SpaceText(null, "F:"));
        var room = new ArchiveRoom("C:", 3 * GiB, 4 * GiB);
        Assert.Equal(t.RoomText(room), ArchiveSchedule.RoomText(room));
    }

    [Fact]
    public void ArchiveMoved_englisch_eins_und_viele()
    {
        using (Language(UiLanguage.En))
        {
            Assert.Equal("Archive moved (1 file).", HostTexts.ArchiveMoved(1));
            Assert.Equal("Archive moved (5 files).", HostTexts.ArchiveMoved(5));
        }
        using (Language(UiLanguage.De))
        {
            Assert.Equal("Archiv verschoben (1 Dateien).", HostTexts.ArchiveMoved(1));   // HostTexts.cs:891 unverändert
            Assert.Equal("Archiv verschoben (5 Dateien).", HostTexts.ArchiveMoved(5));
        }
    }

    [Fact]
    public void Platz_fuer_Index_mit_Zahl()
    {
        var needed = (2L << 30) + (100L << 20);   // wie im Beispiel von ArchivePackerTests: 2,1 GB
        using (Language(UiLanguage.De))
            Assert.Equal("Zu wenig Platz: Für das Aufräumen des Index werden 2,1 GB gebraucht.",
                ArchiveRefusals.Of(ArchiveRefusalCode.IndexSpace, needed).Text);
        using (Language(UiLanguage.En))
        {
            var text = ArchiveRefusals.Of(ArchiveRefusalCode.IndexSpace, needed).Text;
            Assert.Contains("2.1 GB", text, StringComparison.Ordinal);
            Assert.DoesNotContain("2,1", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Verweigerung_kommt_unter_Englisch_als_Verweigerung_an()
    {
        using var _ = Language(UiLanguage.En);
        var busy = ArchiveRefusals.Of(ArchiveRefusalCode.Busy);
        Assert.Equal(ArchiveTexts.Current.BusyText, busy.Text);
        Assert.DoesNotContain("Cockpit benutzt", busy.Text, StringComparison.Ordinal);
        Assert.Equal(busy.Text, ArchiveRequests.RefusalText(new ArchiveRefusalException(busy)));
        Assert.Equal(ArchiveRefusalCode.Busy, new ArchiveRefusalException(busy).Refusal.Code);
        Assert.Equal(busy.Text, new ArchiveRefusalException(busy).Message);
    }

    [Fact]
    public void Deutscher_Satz_allein_ist_keine_Verweigerung()
    {
        using var _ = Language(UiLanguage.De);
        Assert.Null(ArchiveRequests.RefusalText(new InvalidOperationException("Den Ablageort benutzt gerade ein anderes Cockpit.")));
        Assert.Null(ArchiveRequests.RefusalText(new InvalidOperationException(ArchivePacker.FutureRefusal)));
        Assert.Null(ArchiveRequests.RefusalText(new IOException("x")));
    }

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void CombinePreviews_entscheidet_nach_Code(UiLanguage language)
    {
        using var _ = Language(language);
        var from = new DateOnly(2026, 10, 1);
        var to = new DateOnly(2026, 10, 31);
        var future = new PackPreview(from, to, [], 0, 0, ArchiveRefusals.Of(ArchiveRefusalCode.Future));
        var empty = new PackPreview(from, to, [], 0, 0, ArchiveRefusals.Of(ArchiveRefusalCode.Empty));
        Assert.Equal(ArchiveRefusalCode.Future, ArchiveSchedule.CombinePreviews(from, to, [empty, future]).Refusal?.Code);
        Assert.Equal(ArchiveRefusalCode.Empty, ArchiveSchedule.CombinePreviews(from, to, [empty, empty]).Refusal?.Code);
        Assert.Equal(ArchiveRefusalCode.Empty, ArchiveSchedule.CombinePreviews(from, to, []).Refusal?.Code);
        // Ein Ort mit Sitzungen und Verweigerung (Platz) gilt für alle, mit seinem Code.
        var tight = new PackPreview(from, to, ["s4"], 10, 3, ArchiveRefusals.Of(ArchiveRefusalCode.IndexSpace, 3 * GiB));
        Assert.Equal(ArchiveRefusalCode.IndexSpace, ArchiveSchedule.CombinePreviews(from, to, [empty, tight]).Refusal?.Code);
    }

    [Fact]
    public async Task Packen_im_Arbeiter_wirft_Verweigerung()
    {
        using var bed = new WorkerBed();
        bed.Session("s1", "Erstfisch", old: true);
        bed.Start();
        bed.TickUntil(() => bed.Hits("Erstfisch") == 1 && bed.Worker.Status.Completeness >= 1);
        var future = DateOnly.FromDateTime(DateTime.Now).AddDays(1);

        var ex = await Assert.ThrowsAsync<ArchiveRefusalException>(() => bed.Worker.PackAsync(WorkerBed.OldDay, future));

        Assert.Equal(ArchiveRefusalCode.Future, ex.Refusal.Code);
        Assert.Equal(ArchivePacker.FutureRefusal, ex.Message);
    }

    private static readonly string[] EventTitlesDe =
    [
        "Befehl", "Überlegung", "Text", "API-Fehler", "Zusammenfassung", "Hinweis", "Du", "Auftrag", "Protokollnachricht",
        "Hintergrundaufgabe", "Agent", "Ergebnis", "Nachricht", "unterbrochen", "abgelehnt", "Sonstiges", "unbekannt", "Block",
    ];

    private static readonly string[] EventTitlesEn =
    [
        "Command", "Thinking", "Text", "API error", "Summary", "Note", "You", "Prompt", "Log message",
        "Background task", "Agent", "Result", "Message", "interrupted", "rejected", "Other", "unknown", "Block",
    ];

    private static string[] EventTitles(ArchiveTexts t) =>
    [
        t.EventCommand, t.EventThinking, t.EventText, t.EventApiError, t.EventSummary, t.EventNote, t.EventYou, t.EventPrompt,
        t.EventLogMessage, t.EventBackgroundTask, t.EventAgent, t.EventResult, t.EventMessage, t.EventInterrupted,
        t.EventRejected, t.EventOther, t.EventUnknown, t.EventBlock,
    ];

    [Fact]
    public void Ereignistitel_deutsch_wortgleich()
    {
        using var _ = Language(UiLanguage.De);
        Assert.Equal(EventTitlesDe, EventTitles(ArchiveTexts.Current));
        Assert.Equal("Ergebnis", ArchiveStrand.ResultTitle);
    }

    [Fact]
    public void Ereignistitel_englisch_nach_Glossar()
    {
        using var _ = Language(UiLanguage.En);
        Assert.Equal(EventTitlesEn, EventTitles(ArchiveTexts.Current));
        Assert.All(EventTitles(ArchiveTexts.Current), t => Assert.DoesNotContain(t, c => "äöüÄÖÜß„“".Contains(c)));
    }

    [Fact]
    public void Katalog_unabhaengig_von_der_Sprache()
    {
        static object[] Shape(CatalogSession s) =>
        [
            s.SessionId, s.Title ?? "", s.ProjectDir, s.Cwd ?? "", s.GitBranch ?? "",
            .. s.Agents.Select(a => (a.Key, a.Name, a.Role, a.CallerKey, a.AgentType, a.Description, a.FileRel, a.ToolUseId)),
        ];

        CatalogSession Read()
        {
            using var t = ArchiveTree.Family();
            return ArchiveCatalog.ReadSession(t.Source, t.MainRel);
        }

        object[] de, en;
        using (Language(UiLanguage.De)) de = Shape(Read());
        using (Language(UiLanguage.En)) en = Shape(Read());
        Assert.Equal(de, en);
        using var _ = Language(UiLanguage.En);
        Assert.Equal("Hauptsitzung", Assert.Single(Read().Agents, a => a.Role == AgentRole.Main).Name);   // gespeicherter Name
        Assert.Equal("Hauptsitzung", ArchiveCatalog.MainName);
    }

    [Fact]
    public void Protokoll_des_Archivs_bleibt_deutsch_unter_Englisch()
    {
        using var _ = Language(UiLanguage.En);
        Assert.False(ArchiveWindowMessages.Accepts(new InputMessage("main", "x"), out var reason));
        Assert.Equal("kein Terminal", reason);                                       // Grund geht ins Protokoll, nie auf die Seite
        Assert.Equal("Ein Eintrag des gepackten Archivs ist beschädigt oder nicht lesbar.",
            new ArchiveEntryDamagedException(new IOException()).Message);
    }

    [Fact]
    public void Dialogtexte_des_Archivs_englisch()
    {
        using var _ = Language(UiLanguage.En);
        var t = ArchiveTexts.Current;
        string[] all = [t.OpenPackedTitle, t.PackedFilter, t.ChooseProjectFolderTitle, t.ChooseProjectLocationTitle];
        Assert.All(all, v => Assert.True(v.Length > 0 && v.IndexOfAny("äöüÄÖÜß„“".ToCharArray()) < 0, v));
        Assert.EndsWith("|*.zip", t.PackedFilter);
        Assert.Equal("Packed archives (*.zip)|*.zip", t.PackedFilter);
    }

    [Fact]
    public void Dialogtexte_des_Archivs_deutsch_wortgleich()
    {
        using var _ = Language(UiLanguage.De);
        var t = ArchiveTexts.Current;
        Assert.Equal("Gepacktes Archiv öffnen", t.OpenPackedTitle);
        Assert.Equal("Gepackte Archive (*.zip)|*.zip", t.PackedFilter);
        Assert.Equal("Projektordner wählen", t.ChooseProjectFolderTitle);
        Assert.Equal("Ablageort für dieses Projekt wählen", t.ChooseProjectLocationTitle);
    }
}
