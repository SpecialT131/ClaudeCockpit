// ArchiveSchedule.cs – Takt, Ablageorte, Status und Hinweise des Archivdienstes
// Zweck: Die reine Logik hinter ArchiveService (App/Hosting), testbar ohne Fenster und Thread:
//        - Next: erster Lauf 5 s nach dem Start, danach alle archive.syncMinutes nach dem Ende des letzten
//          Laufs, auf Anfrage sofort.
//        - Locations: archive.folder geht vor. Ohne ihn gilt der Standardort (ArchiveDefaultPlace.Folder,
//          ohne Prüf-Option %LOCALAPPDATA%\ClaudeCockpit\archiv) nur bei archive.enabled = true und nur, wenn er nutzbar ist (defaultUsable): Lesende
//          (Zentrale, TranscriptStoreWorker, Archivfenster, Anfragen) geben „archive.db liegt dort“, der schreibende
//          Archivdienst zusätzlich „Platz geprüft“. Sonst kein Standardort; Orte je Projekt bekommen weiter
//          Kopien. Die Frage nach dem Ort gibt es nicht mehr.
//          FormerFolders
//          und InvalidFolders.
//        - Compose: Status aus den Orten (ArchiveSiteFacts) und dem letzten Lauf: Summen der Orte mit sichtbarem Index,
//          kleinste Vollständigkeit, knappster Platz samt Laufwerk, nicht erreichbare und fremd belegte
//          Orte, ausgelassene Dateien, ungültige Quelle, nicht löschbare Reste; dazu Room und SetUpFolder unverändert vom Dienst.
//        - Banners: Hinweisleiste des Hauptfensters (einmal je Sitzung je Schlüssel, das zählt das Fenster): „setup“, „room“, „space“; nie mehr „folder“. Alert: Grund des Warnsymbols am Knopf „Archiv“ – „room“ vor „space“.
//        - RecentSessions: laufende Sitzungen für das Packen – Hauptprotokoll in den letzten 10 min geändert.
//        - CombinePreviews: Vorschau eines Zeitraums über mehrere Orte.
// Stand: 2026-12-07
using System.Globalization;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Stand des Archivs für Fußzeile und Hinweise.</summary>
/// <param name="Phase"><see cref="ArchiveStatus.OffPhase"/>, <see cref="ArchiveStatus.IdlePhase"/> oder die Phase eines
/// laufenden Schritts (<c>scan</c>, <c>copy</c>, <c>index</c>, <c>rebuild</c>, <c>pack</c>, <c>verify</c>,
/// <c>cleanup</c>, <c>move</c>, <c>packed-index</c>).</param>
/// <param name="Done">Fortschritt der Phase (Sitzungen bzw. Bytes, je nach Phase).</param>
/// <param name="Completeness">Kleinste Vollständigkeit des Index der Orte.</param>
/// <param name="LastSync">Ende der letzten Übernahme.</param>
/// <param name="Sessions">Sitzungen im Index der sichtbaren Orte.</param>
/// <param name="Bytes">Rohkopien der sichtbaren Orte (Tabelle files).</param>
/// <param name="Space">Knappster Platz der Orte.</param>
/// <param name="FreeBytes">Freier Platz des knappsten Orts, null = unbekannt.</param>
/// <param name="Drive">Laufwerk des knappsten Orts, etwa <c>F:</c>.</param>
/// <param name="Room">Zu wenig Platz für die erste Übernahme am Standardort, null = kein solcher Zustand.</param>
/// <param name="Unreachable">Orte, die sich nicht öffnen lassen oder in Claudes Ordner liegen.</param>
/// <param name="SkippedFiles">Dateien, die der letzte Lauf nicht übernehmen konnte.</param>
/// <param name="InvalidSource">Angegebene Quelle (<c>--cockpit-archive-source</c>), wenn sie ungültig ist.</param>
/// <param name="Leftovers">Rohkopien gepackter Sitzungen, die sich nicht löschen ließen.</param>
/// <param name="Busy">Orte, an denen ein anderes Cockpit schreibt (dieses liest dort nur oder lässt sie aus).</param>
/// <param name="SetUpFolder">Standardort, den dieser Prozess eingerichtet hat, sonst null; geht nur an die
/// Hinweisleiste des Hauptfensters, nie an eine Seite.</param>
public sealed record ArchiveStatus(string Phase, long Done, long Total, double Completeness, DateTimeOffset? LastSync,
    int Sessions, long Bytes, int PackedCount, long PackedBytes, ArchiveSpaceState Space, long? FreeBytes, string? Drive,
    ArchiveRoom? Room, IReadOnlyList<string> Unreachable, int SkippedFiles, string? InvalidSource, int Leftovers,
    IReadOnlyList<string> Busy, string? SetUpFolder = null)
{
    public const string OffPhase = "off";
    public const string IdlePhase = "idle";
    public const string RebuildPhase = "rebuild";
    public const string MovePhase = ArchiveMover.MovePhase;
    public const string PackedIndexPhase = "packed-index";

    /// <summary>Stand ohne Orte: aus (archive.enabled = false) bzw. bereit; ohne <see cref="Room"/> und
    /// <see cref="SetUpFolder"/>.</summary>
    public static ArchiveStatus Empty(bool enabled, string? invalidSource) =>
        new(enabled ? IdlePhase : OffPhase, 0, 0, 1, null, 0, 0, 0, 0, ArchiveSpaceState.Ok, null, null,
            null, [], 0, invalidSource, 0, []);
}

/// <summary>Zugang eines Ablageorts für dieses Cockpit: schreiben (Sperre gehalten), nur lesen (ein anderes Cockpit
/// hält die Sperre, die Datenbank gibt es), auslassen (belegt, noch keine Datenbank) oder nicht erreichbar.
/// <see cref="OtherVersion"/>: die Datenbank hat einen anderen Schemastand, der Ort bleibt für dieses Cockpit aus.</summary>
public enum ArchiveAccess { Write, Read, Busy, Unreachable, OtherVersion }

/// <summary>Zahlen eines Orts für den Status (ArchiveSite.Facts); <see cref="Former"/> = früherer Ort.</summary>
public sealed record ArchiveSiteFacts(string Folder, ArchiveAccess Access, int Sessions, long Bytes, int PackedCount,
    long PackedBytes, double Completeness, long? FreeBytes, int Leftovers, bool Former = false);

/// <summary>Ein Hinweis für die Hinweisleiste des Hauptfensters; <see cref="Key"/> zeigt das Fenster einmal je Sitzung.
/// <see cref="ChooseFolder"/>: mit Knopf „Ordner wählen …“.</summary>
public sealed record ArchiveBanner(string Key, string Level, string Text, bool ChooseFolder = false);

public static class ArchiveSchedule
{
    /// <summary>Erster Lauf nach dem Start.</summary>
    public static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(5);

    /// <summary>Schlüssel der Hinweise (Kopf, „Banners“); <see cref="RoomBannerKey"/> und <see cref="SpaceBannerKey"/> sind
    /// zugleich die Gründe von <see cref="Alert"/>.</summary>
    public const string SetUpBannerKey = "setup", RoomBannerKey = "room", SpaceBannerKey = "space";

    /// <summary>Formatkultur der Ausgabe: Eigenschaft, nie ein Feld; bei Deutsch de-DE.</summary>
    private static CultureInfo German => UiText.FormatCulture;

    /// <summary>Zeitpunkt des nächsten Laufs. <paramref name="lastRun"/> = Ende des letzten Laufs, null = noch keiner;
    /// <paramref name="minutes"/> = archive.syncMinutes (auf 1–1440 begrenzt).</summary>
    public static DateTimeOffset Next(DateTimeOffset now, DateTimeOffset started, DateTimeOffset? lastRun, int minutes, bool requested)
    {
        if (requested) return now;
        if (lastRun is not { } last) return started + FirstDelay;
        return last + TimeSpan.FromMinutes(Math.Clamp(minutes, CockpitConfig.MinArchiveSyncMinutes, CockpitConfig.MaxArchiveSyncMinutes));
    }

    /// <summary>Standardort ohne Prüf-Option: <c>%LOCALAPPDATA%\ClaudeCockpit\archiv</c>.</summary>
    public static string SuggestedFolder(string localAppData) => Path.Combine(localAppData, "ClaudeCockpit", "archiv");

    /// <summary>Die Orte der Konfiguration, auch bei archive.enabled = false. archive.folder
    /// geht vor; ohne ihn gilt <paramref name="defaultFolder"/> nur bei eingeschaltetem Archiv und nur, wenn er nutzbar ist.</summary>
    /// <param name="defaultFolder">Standardort (<see cref="ArchiveDefaultPlace.Folder"/>).</param>
    /// <param name="defaultUsable">Lesende (Zentrale, TranscriptStoreWorker, Archivfenster, Anfragen) geben
    /// „<c>archive.db</c> liegt dort“; der schreibende Archivdienst zusätzlich „Platz geprüft“.</param>
    public static ArchiveLocations Locations(CockpitConfig c, string defaultFolder, bool defaultUsable)
    {
        ArgumentNullException.ThrowIfNull(c);
        var folder = !string.IsNullOrWhiteSpace(c.ArchiveFolder) ? c.ArchiveFolder
            : c.ArchiveEnabled && defaultUsable ? defaultFolder
            : null;
        return new ArchiveLocations(folder, c.ArchiveProjects);
    }

    /// <summary>Frühere Ablageorte in der Form von <see cref="ArchiveLocations.Folders"/>,
    /// ohne ungültige und ohne die jetzigen Orte.</summary>
    public static IReadOnlyList<string> FormerFolders(CockpitConfig c, ArchiveLocations current)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(current);
        return c.ArchiveFormerFolders
            .Select(ArchiveLocations.CleanFolder)
            .OfType<string>()
            .Where(f => !current.Folders.Contains(f, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Gesetzte, aber ungültige Orte in config.json: archive.folder, Pfad oder Ort eines
    /// Eintrags in archive.projects und archive.formerFolders, die die Pfadregel ablehnt (UNC, relativ, Gerätepfad). Der
    /// Text so, wie er in der Datei steht.</summary>
    public static IReadOnlyList<string> InvalidFolders(CockpitConfig c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var texts = new List<string?> { c.ArchiveFolder };
        foreach (var p in c.ArchiveProjects) texts.AddRange([p.Path, p.Folder]);
        texts.AddRange(c.ArchiveFormerFolders);
        return texts
            .Where(t => !string.IsNullOrWhiteSpace(t) && ArchiveLocations.CleanFolder(t) is null)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Status aus den Orten und dem letzten Lauf (<paramref name="report"/>, null = noch keiner).</summary>
    /// <param name="room">Zu wenig Platz am Standardort, unverändert in den Status.</param>
    /// <param name="invalidFolders">Ungültige Orte aus config.json (<see cref="InvalidFolders"/>); sie zählen als nicht
    /// erreichbar.</param>
    /// <param name="setUpFolder">Von diesem Prozess eingerichteter Standardort, unverändert in den Status.</param>
    public static ArchiveStatus Compose(string phase, long done, long total, IReadOnlyList<ArchiveSiteFacts> sites,
        SyncReport? report, DateTimeOffset? lastSync, ArchiveRoom? room, string? invalidSource, int extraLeftovers,
        IReadOnlyList<string>? invalidFolders = null, string? setUpFolder = null)
    {
        ArgumentNullException.ThrowIfNull(sites);
        var visible = sites.Where(s => s.Access is ArchiveAccess.Write or ArchiveAccess.Read).ToList();
        var unreachable = Distinct(sites.Where(s => s.Access is ArchiveAccess.Unreachable or ArchiveAccess.OtherVersion)
            .Select(s => s.Folder)
            .Concat(report?.Unreachable ?? [])
            .Concat(invalidFolders ?? []));
        // Fremd belegt: ein anderes Cockpit schreibt dort (frühere Orte liest dieses Cockpit nur von sich aus).
        var busy = Distinct(sites.Where(s => !s.Former && s.Access is ArchiveAccess.Read or ArchiveAccess.Busy).Select(s => s.Folder)
            .Concat((report?.Busy ?? []).Where(f => !unreachable.Contains(f, StringComparer.OrdinalIgnoreCase))));

        // Platz je Ort: gemessen, dazu das Urteil des letzten Laufs (Low/Paused, auch bei vollem Datenträger ohne Zahl).
        // Frühere Orte bekommen nichts mehr und zählen nicht.
        var space = new Dictionary<string, (ArchiveSpaceState State, long? Free)>(StringComparer.OrdinalIgnoreCase);
        foreach (var site in visible.Where(s => !s.Former))
            space[site.Folder] = (site.FreeBytes is { } free ? ArchiveSpace.Judge(free) : ArchiveSpaceState.Ok, site.FreeBytes);
        void Raise(IEnumerable<string>? folders, ArchiveSpaceState state)
        {
            foreach (var folder in folders ?? [])
            {
                var known = space.GetValueOrDefault(folder, (ArchiveSpaceState.Ok, null));
                space[folder] = (known.State > state ? known.State : state, known.Free);
            }
        }
        Raise(report?.Low, ArchiveSpaceState.Low);
        Raise(report?.Paused, ArchiveSpaceState.Paused);
        var worst = space
            .OrderByDescending(p => p.Value.State)
            .ThenBy(p => p.Value.Free ?? long.MaxValue)
            .Select(p => (Folder: p.Key, p.Value.State, p.Value.Free))
            .FirstOrDefault();

        return new ArchiveStatus(phase, done, total,
            visible.Count == 0 ? 1 : visible.Min(s => s.Completeness),
            lastSync,
            visible.Sum(s => s.Sessions),
            visible.Sum(s => s.Bytes),
            visible.Sum(s => s.PackedCount),
            visible.Sum(s => s.PackedBytes),
            worst.Folder is null ? ArchiveSpaceState.Ok : worst.State,
            worst.Free,
            worst.Folder is null ? null : ArchiveDefaultPlace.DriveOf(worst.Folder),
            room,
            unreachable,
            report?.SkippedFiles ?? 0,
            invalidSource,
            sites.Sum(s => s.Leftovers) + extraLeftovers,
            busy,
            setUpFolder);
    }

    /// <summary>Hinweise für die Hinweisleiste (Kopf): <c>setup</c>, <c>room</c> und <c>space</c>; nie
    /// <c>folder</c>.</summary>
    public static IReadOnlyList<ArchiveBanner> Banners(ArchiveStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        var list = new List<ArchiveBanner>();
        if (!string.IsNullOrWhiteSpace(status.SetUpFolder))
            list.Add(new ArchiveBanner(SetUpBannerKey, "info", SetUpText(status.SetUpFolder)));
        if (status.Room is { } room)
            list.Add(new ArchiveBanner(RoomBannerKey, "warn", RoomText(room), ChooseFolder: true));
        if (status.Space != ArchiveSpaceState.Ok && status.Drive is { } drive)
            list.Add(new ArchiveBanner(SpaceBannerKey, "warn", SpaceText(status.FreeBytes, drive)));
        return list;
    }

    /// <summary>Grund des Warnsymbols am Knopf „Archiv“: <c>room</c> (zu wenig Platz am Standardort) vor <c>space</c>, sonst null.</summary>
    public static string? Alert(ArchiveStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.Room is not null ? RoomBannerKey
            : status.Space != ArchiveSpaceState.Ok ? SpaceBannerKey
            : null;
    }

    /// <summary>„Zu wenig Platz für das Archiv auf ‹Laufwerk›: ‹n› GB frei, etwa ‹m› GB nötig – anderen Ordner wählen“;
    /// ‹n› in GiB mit einer Stelle, abgerundet (<see cref="Gigabytes"/>), ‹m› = <see cref="ArchiveRoom.NeededBytes"/> in GiB,
    /// aufgerundet auf eine ganze Zahl.</summary>
    public static string RoomText(ArchiveRoom room) => ArchiveTexts.Current.RoomText(room);

    /// <summary>„Archiv eingerichtet: Gespräche werden in ‹Ordner› gesichert und sind in der Zentrale durchsuchbar –
    /// ändern über „Archiv“ › „Ablageorte …“.“</summary>
    public static string SetUpText(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return ArchiveTexts.Current.SetUpText(folder);
    }

    /// <summary>„Wenig Platz für das Archiv: ‹n› GB frei auf ‹Laufwerk› – Zeitraum packen oder Ablageort ändern“;
    /// ‹n› in GiB mit einer Stelle, abgerundet. Ohne Zahl (voller Datenträger) ohne „‹n› GB frei“.</summary>
    public static string SpaceText(long? freeBytes, string drive) => ArchiveTexts.Current.SpaceText(freeBytes, drive);

    /// <summary>Wie oft der Stand während eines langen Index nachgeführt wird: Ein Veröffentlichen fragt je Ort
    /// zwei Zahlen aus der Datenbank (Sitzungen, Summe der Größen) und listet <c>gepackt</c>; das ist je Sitzung zu viel.</summary>
    public static readonly TimeSpan FactsEvery = TimeSpan.FromSeconds(10);

    /// <summary>Bytes → „3,4 GB“, „512 MB“, „12 KB“, „80 B“ (Basis 1024, abgerundet); wie <c>formatBytes</c> der Seite
    /// (archive-format.js), für Protokoll und Hinweise.</summary>
    public static string Size(long bytes)
    {
        const long kib = 1L << 10, mib = 1L << 20, gib = 1L << 30;
        var n = Math.Max(0, bytes);
        if (n >= gib) return Gigabytes(n) + " GB";
        if (n >= mib) return (n / mib).ToString(German) + " MB";
        if (n >= kib) return (n / kib).ToString(German) + " KB";
        return n.ToString(German) + " B";
    }

    /// <summary>„1 Sitzung“, „2 Sitzungen“: Zahl mit Einzahl bzw. Mehrzahl.</summary>
    public static string Counted(long n, string singular, string plural) => $"{n.ToString(German)} {(n == 1 ? singular : plural)}";

    /// <summary>Bytes in GiB mit einer Stelle, abgerundet, deutsch („8,5“).</summary>
    public static string Gigabytes(long bytes) =>
        (Math.Floor(Math.Max(0, bytes) * 10.0 / (1L << 30)) / 10).ToString("0.#", German);

    /// <summary>Laufende Sitzungen für das Packen: Kennungen der Hauptprotokolle <c>projects\*\‹id›.jsonl</c>, die
    /// in den letzten <see cref="ArchiveSync.SettleTime"/> geändert wurden. Ohne Ordner leer; liest nur Verzeichnisse.</summary>
    public static IReadOnlySet<string> RecentSessions(string? projectsDir, DateTimeOffset now)
    {
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (projectsDir is null) return running;
        var after = now.UtcDateTime - ArchiveSync.SettleTime;
        var top = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 };
        try
        {
            if (!Directory.Exists(projectsDir)) return running;
            var dir = new DirectoryInfo(projectsDir);
            foreach (var project in dir.EnumerateDirectories("*", top))
            {
                try
                {
                    foreach (var main in project.EnumerateFiles("*.jsonl", top))
                        if (main.LastWriteTimeUtc > after) running.Add(Path.GetFileNameWithoutExtension(main.Name));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return running;
    }

    /// <summary>Vorschau eines Zeitraums über mehrere Orte: Sitzungen und Größen zusammen; verweigert ein Ort mit
    /// Sitzungen (Platz), gilt seine Begründung für alle; ohne Sitzungen die Begründung der Orte (vor heute) bzw.
    /// <see cref="ArchiveRefusalCode.Empty"/>.</summary>
    public static PackPreview CombinePreviews(DateOnly from, DateOnly to, IReadOnlyList<PackPreview> previews)
    {
        ArgumentNullException.ThrowIfNull(previews);
        var sessions = previews.SelectMany(p => p.Sessions).ToList();
        if (sessions.Count == 0)
        {
            var refusal = ArchiveRefusals.Of(previews.Any(p => p.Refusal?.Code == ArchiveRefusalCode.Future) ? ArchiveRefusalCode.Future : ArchiveRefusalCode.Empty);
            return new PackPreview(from, to, [], 0, 0, refusal);
        }
        var blocked = previews.FirstOrDefault(p => p.Sessions.Count > 0 && p.Refusal is not null)?.Refusal;
        return new PackPreview(from, to, sessions, previews.Sum(p => p.Bytes), previews.Sum(p => p.EstimatedZipBytes), blocked);
    }

    private static List<string> Distinct(IEnumerable<string> folders) =>
        folders.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
