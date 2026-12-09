// TranscriptSources.cs – Quellen und Lesestand der Protokolle eines Projekts, gemeinsam für das Artefakt-Verzeichnis und die
//                        Statistik
// Zweck: PlanProject (bzw. Plan, nur die Dateien) plant die Protokolle eines Projekts (projectDir = Claudes Projektordner, Name
//        unter projects) in Lesefolge; StartOffset sagt, ab wo eine Datei zu lesen ist (null = unverändert); ReadHead liest
//        ihren Anfang; TranscriptZipReader hält beim Lesen höchstens ein Zip offen. Nichts hier liest Inhalte, schreibt oder
//        protokolliert. Planung je Datei, Öffnen mit Anfang, Marken der Zips und Stand „versucht“ führt TranscriptFileScan
//        für beide Leser; die Schleife je Datei, die Zeilen und die Commits führt jeder Leser
//        selbst.
// Stand: 2026-11-25
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Transcripts;

/// <summary>Herkunft einer Protokolldatei: Claudes Ordner, Rohkopie im Archiv, Eintrag eines gepackten Zeitraums.</summary>
public enum TranscriptOrigin { Claude, Archive, Zip }

/// <summary>Lesefolge der Sitzungen eines Projekts: Standard nach Änderungszeit, die jüngste zuerst (Artefakt-Verzeichnis); die
/// Statistik liest nach Entstehung, die älteste zuerst.</summary>
public enum TranscriptOrder { ChangedNewestFirst = 0, CreatedOldestFirst = 1 }

/// <summary>Eine Protokolldatei in Lesefolge. <paramref name="Key"/>: Quelle für den Lesestand; <paramref name="InheritKey"/>:
/// Quelle, deren Stand eine Kopie ohne eigenen erbt (bei Claudes Dateien = Key); <paramref name="Path"/>: voller Pfad (bei
/// Zip der des Zips); <paramref name="Entry"/>: Pfad im Zip, sonst null; <paramref name="Rel"/>: ‹projekt›\…;
/// <paramref name="MetaPath"/>/<paramref name="MetaEntry"/>: die Meta-Datei eines Agenten (wie Path/Entry, null ohne sie);
/// <paramref name="Length"/>: Länge beim Aufzählen (Zip: des Eintrags); <paramref name="MTimeTicks"/>: Änderungszeit in
/// UTC-Ticks (Zip: des Zips).</summary>
public sealed record TranscriptItem(TranscriptOrigin Origin, string Key, string InheritKey, string Path, string? Entry,
    string Rel, string SessionId, bool IsAgent, string? AgentId, string? MetaPath, string? MetaEntry, long Length, long MTimeTicks);

/// <summary>Ein aufgelistetes Zip: Pfad, Schlüssel seiner Marke für das Projekt (zip:‹zip›|‹projekt›\) und die Marke (Länge,
/// Änderungszeit, Offset = Länge, ohne Anfang), die der Leser nach einem fehlerfreien Lauf schreibt.</summary>
public sealed record TranscriptZip(string Path, string MarkKey, CatalogFileState Mark);

/// <summary>Plan eines Projekts: die Dateien in Lesefolge, die aufgelisteten Zips, und ob der Abbruch kam (dann beide leer).</summary>
public sealed record TranscriptPlan(IReadOnlyList<TranscriptItem> Items, IReadOnlyList<TranscriptZip> Zips, bool Cancelled);

public static class TranscriptSources
{
    /// <summary>So viele Bytes vom Anfang einer Datei merkt sich der Lesestand (<see cref="CatalogFileState.Head"/>).</summary>
    internal const int HeadBytes = ArtifactCatalogStore.MaxHeadBytes;

    private const string ClaudePrefix = "claude:";
    private const string ArchivePrefix = "archive:";
    private const string ZipPrefix = "zip:";
    private const string Jsonl = ".jsonl";
    private const string MetaSuffix = ".meta.json";
    private const string ZipExtension = ".zip";
    private const string AgentPrefix = "agent-";
    private const string Subagents = "subagents";

    private static readonly TranscriptPlan Empty = new([], [], false);
    private static readonly TranscriptPlan Stopped = new([], [], true);

    // wie ArtifactTranscriptReader und AgentTracker.IsSafeId: nur Buchstaben, Ziffern, „_“ und „-“ gehen in einen Pfad
    private static readonly Regex SafeSession = new(@"^[A-Za-z0-9_-]{1,128}\z", RegexOptions.CultureInvariant);

    private static readonly EnumerationOptions Here = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    private static readonly EnumerationOptions Below = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = true,
    };

    /// <summary>Die Dateien des Projekts <paramref name="projectDir"/> in Lesefolge (Regeln im Kopf); Abbruch → leer.
    /// <paramref name="zipMark"/> liefert den gemerkten Stand einer Quelle (Marke eines Zips).</summary>
    public static IReadOnlyList<TranscriptItem> Plan(string? projectsDir, string? projectDir,
        IReadOnlyList<string>? archiveFolders, Func<string, CatalogFileState?> zipMark, CancellationToken ct,
        TranscriptOrder order = TranscriptOrder.ChangedNewestFirst) =>
        PlanProject(projectsDir, projectDir, archiveFolders, zipMark, ct, null, order).Items;

    /// <summary>Wie <see cref="Plan"/>, dazu die aufgelisteten Zips (für ihre Marken) und ob der Abbruch kam.
    /// <paramref name="projectsDir"/>: Claudes Ordner <c>projects</c> (leer oder ungültig = nur das Archiv);
    /// <paramref name="zipOpened"/> hört vor jedem Öffnen eines Zips zum Auflisten mit dessen Pfad mit (Tests).</summary>
    public static TranscriptPlan PlanProject(string? projectsDir, string? projectDir, IReadOnlyList<string>? archiveFolders,
        Func<string, CatalogFileState?> zipMark, CancellationToken ct, Action<string>? zipOpened = null,
        TranscriptOrder order = TranscriptOrder.ChangedNewestFirst)
    {
        ArgumentNullException.ThrowIfNull(zipMark);
        if (ct.IsCancellationRequested) return Stopped;
        if (!IsProjectName(projectDir)) return Empty;
        return new Planner(projectDir, zipMark, zipOpened, order, ct).Run(projectsDir, archiveFolders ?? []);
    }

    /// <summary>Ab wo eine Datei zu lesen ist (Regeln im Kopf): null = unverändert, übergehen. <paramref name="own"/>: eigener
    /// Stand; <paramref name="inherited"/>: Stand des Originals (InheritKey), nur gewertet ohne eigenen Stand;
    /// <paramref name="length"/>/<paramref name="mtimeTicks"/>: Länge und Änderungszeit der Datei; <paramref name="head"/>: ihr
    /// Anfang (<see cref="ReadHead"/>) – in der Planung der gemerkte Anfang des gewerteten Stands.</summary>
    public static long? StartOffset(CatalogFileState? own, CatalogFileState? inherited, long length, long mtimeTicks,
        ReadOnlySpan<byte> head)
    {
        if (own is not null)
        {
            if (own.Length == length && own.MTimeTicks == mtimeTicks && own.Offset == own.Length && HeadMatches(own.Head, head))
                return null;
            return From(own, inherited: false, length, head);
        }
        return inherited is null ? 0 : From(inherited, inherited: true, length, head);
    }

    /// <summary>Die ersten bis zu <see cref="HeadBytes"/> (64) Bytes, gleich wo der Stream steht (er muss suchbar sein).</summary>
    public static byte[] ReadHead(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        stream.Seek(0, SeekOrigin.Begin);
        var buffer = new byte[HeadBytes];
        var read = 0;
        int n;
        while (read < buffer.Length && (n = stream.Read(buffer, read, buffer.Length - read)) > 0) read += n;
        return read == buffer.Length ? buffer : buffer[..read];
    }

    /// <summary>Gültiger Name eines Projektordners: ein einzelner Ordnername ohne Trenner, Laufwerk, „.“/„..“, ohne Leerzeichen
    /// oder Punkt am Rand, höchstens 255 Zeichen (nur Zeichenkette, kein Dateizugriff). Dieselbe Regel nutzen die Planung,
    /// ArtifactCatalogScanner und der Durchgang über mehrere Projekte (ArtifactCatalogSweep).</summary>
    public static bool IsProjectName([NotNullWhen(true)] string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 255 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && name is not ("." or "..") && name.Trim() == name && !name.EndsWith('.');

    /// <summary>Ende des Zeitraums aus dem Namen <c>archiv-‹von›_‹bis›[-n].zip</c> als UTC-Ticks (letzter Tick des Tages);
    /// null = ohne Zeitraum: Name passt nicht, Datum ungültig, Anfang nach dem Ende oder Ende nach morgen. Wirft nie.</summary>
    internal static long? PeriodEnd(string zipName, DateTime utcNow)
    {
        var (from, to) = PackedArchive.DatesOf(zipName);
        if (from is not { } start || to is not { } end || start > end) return null;
        var latest = DateOnly.FromDateTime(utcNow < DateTime.MaxValue.AddDays(-2) ? utcNow.AddDays(1) : DateTime.MaxValue);
        return end > latest ? null : end.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc).Ticks;
    }

    /// <summary>Fehler beim Lesen einer Datei, eines Ordners oder Zips, die einen Leser die Datei übergehen lassen.</summary>
    internal static bool IsReadError(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException
            or System.Security.SecurityException;

    // ------------------------------------------------------------------ Lesestand

    private static long From(CatalogFileState state, bool inherited, long length, ReadOnlySpan<byte> head)
    {
        if (state.Offset < 0 || length < state.Offset || (!inherited && length < state.Length)) return 0;
        return HeadMatches(state.Head, head) ? state.Offset : 0;
    }

    private static bool HeadMatches(byte[]? stored, ReadOnlySpan<byte> current)
    {
        stored ??= [];
        return current.Length >= stored.Length && current[..stored.Length].SequenceEqual(stored);
    }

    // ------------------------------------------------------------------ Planung

    /// <summary>Eine gefundene Datei mit der Zeit für die Reihenfolge der Sitzungen.</summary>
    private sealed record Found(TranscriptItem Item, long SortTicks, long BornTicks);

    private sealed class Session(string id)
    {
        public string Id { get; } = id;
        public Found? Main { get; set; }
        public List<Found> Agents { get; } = [];
        public long SortTicks => Main?.SortTicks ?? (Agents.Count == 0 ? 0 : Agents.Max(a => a.SortTicks));
        public long BornTicks => Main?.BornTicks ?? (Agents.Count == 0 ? 0 : Agents.Min(a => a.BornTicks));
    }

    private sealed class Planner(string projectDir, Func<string, CatalogFileState?> zipMark, Action<string>? zipOpened,
        TranscriptOrder order, CancellationToken ct)
    {
        private readonly List<TranscriptZip> _zips = [];
        private bool _cancelled;

        public TranscriptPlan Run(string? projectsDir, IReadOnlyList<string> archiveFolders)
        {
            var projectsRoot = UrlPolicy.CheckLocalPath(projectsDir) is { } p ? Path.TrimEndingDirectorySeparator(p) : null;
            var claude = ClaudeSessions(projectsRoot);
            var claudeRoot = projectsRoot is null ? null : ClaudeHome.RootOf(projectsRoot);
            var folders = new List<string>();
            foreach (var f in archiveFolders)
            {
                if (ArchiveLocations.CleanFolder(f) is not { } folder) continue;
                if (claudeRoot is not null && ClaudeHome.Contains(claudeRoot, folder)) continue;
                if (!folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) folders.Add(folder);
            }

            bool AtClaude(string id) => claude.TryGetValue(id, out var s) && s.Main is not null;
            var copies = new Dictionary<string, Session>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in folders)
            {
                if (Stop()) return Stopped;
                RawCopies(folder, id => AtClaude(id) || copies.ContainsKey(id), copies);
            }
            foreach (var folder in folders)
            {
                if (Stop()) return Stopped;
                PackedCopies(folder, id => AtClaude(id) || copies.ContainsKey(id), copies);
            }
            if (_cancelled) return Stopped;

            var sessions = new List<Session>();
            foreach (var s in claude.Values)
            {
                if (s.Main is null && copies.Remove(s.Id, out var copy))
                {
                    // nur der Ordner ist bei Claude: dazu die Kopie (doppelte Agentendateien entdoppelt der Leser)
                    s.Main = copy.Main;
                    s.Agents.AddRange(copy.Agents);
                }
                sessions.Add(s);
            }
            sessions.AddRange(copies.Values);
            if (order == TranscriptOrder.CreatedOldestFirst)
                sessions.Sort((a, b) => a.BornTicks != b.BornTicks ? a.BornTicks.CompareTo(b.BornTicks) : string.CompareOrdinal(a.Id, b.Id));
            else
                sessions.Sort((a, b) => b.SortTicks != a.SortTicks ? b.SortTicks.CompareTo(a.SortTicks) : string.CompareOrdinal(a.Id, b.Id));

            var items = new List<TranscriptItem>();
            foreach (var s in sessions)
            {
                if (s.Main is not null) items.Add(Of(s, s.Main));   // das Hauptprotokoll vor seinen Agenten
                foreach (var agent in s.Agents.OrderBy(a => a.Item.Rel, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Item.Origin))
                    items.Add(Of(s, agent));
            }
            return new TranscriptPlan(items, _zips, false);
        }

        /// <summary>Entstehung einer Datei: die frühere von Erstellungs- und Änderungszeit (eine Rohkopie ist neu erstellt, aber alt
        /// geändert); beim Aufzählen schon gelesen, kein weiterer Zugriff.</summary>
        private static long Born(FileSystemInfo file, long changedTicks) => Math.Min(file.CreationTimeUtc.Ticks, changedTicks);

        /// <summary>Die Datei mit der Kennung ihrer Sitzung (eine Kopie zu Claudes Ordner trägt dessen Schreibweise).</summary>
        private static TranscriptItem Of(Session s, Found found) =>
            string.Equals(found.Item.SessionId, s.Id, StringComparison.Ordinal) ? found.Item : found.Item with { SessionId = s.Id };

        private bool Stop()
        {
            if (ct.IsCancellationRequested) _cancelled = true;
            return _cancelled;
        }

        /// <summary>Claudes Sitzungen des Projekts: Hauptprotokolle und Ordner mit Agentenprotokollen.</summary>
        private Dictionary<string, Session> ClaudeSessions(string? projectsRoot)
        {
            var map = new Dictionary<string, Session>(StringComparer.OrdinalIgnoreCase);
            if (projectsRoot is null || Checked(Path.Combine(projectsRoot, projectDir)) is not { } root) return map;
            foreach (var info in Entries(root))
            {
                if (Stop()) break;
                if (info is FileInfo file)
                {
                    if (MainId(file.Name) is not { } id || Checked(file.FullName) is not { } path) continue;
                    var rel = projectDir + "\\" + file.Name;
                    var ticks = file.LastWriteTimeUtc.Ticks;
                    var key = ClaudePrefix + rel;
                    Get(map, id).Main = new Found(new TranscriptItem(TranscriptOrigin.Claude, key, key, path, null, rel, id, false, null,
                        null, null, file.Length, ticks), ticks, Born(file, ticks));
                }
                else if (info is DirectoryInfo dir && SafeSession.IsMatch(dir.Name))
                {
                    var agents = AgentFiles(TranscriptOrigin.Claude, ClaudePrefix, dir.FullName, projectDir + "\\" + dir.Name, dir.Name);
                    if (agents.Count > 0) Get(map, dir.Name).Agents.AddRange(agents);
                }
            }
            return map;
        }

        /// <summary>Rohkopien eines Ablageorts für Sitzungen, die <paramref name="taken"/> noch nicht hat.</summary>
        private void RawCopies(string folder, Func<string, bool> taken, Dictionary<string, Session> copies)
        {
            if (Checked(Path.Combine(folder, ArchiveStore.SessionsFolderName, projectDir)) is not { } root) return;
            var prefix = ArchivePrefix + folder + "|";
            var found = new Dictionary<string, Session>(StringComparer.OrdinalIgnoreCase);
            foreach (var info in Entries(root))
            {
                if (Stop()) return;
                if (info is FileInfo file)
                {
                    if (MainId(file.Name) is not { } id || taken(id) || Checked(file.FullName) is not { } path) continue;
                    var rel = projectDir + "\\" + file.Name;
                    var ticks = file.LastWriteTimeUtc.Ticks;
                    Get(found, id).Main = new Found(new TranscriptItem(TranscriptOrigin.Archive, prefix + rel, ClaudePrefix + rel, path,
                        null, rel, id, false, null, null, null, file.Length, ticks), ticks, Born(file, ticks));
                }
                else if (info is DirectoryInfo dir && SafeSession.IsMatch(dir.Name) && !taken(dir.Name))
                {
                    var agents = AgentFiles(TranscriptOrigin.Archive, prefix, dir.FullName, projectDir + "\\" + dir.Name, dir.Name);
                    if (agents.Count > 0) Get(found, dir.Name).Agents.AddRange(agents);
                }
            }
            foreach (var (id, session) in found) copies[id] = session;
        }

        /// <summary>Gepackte Zeiträume eines Ablageorts (größter Name zuerst) für Sitzungen, die <paramref name="taken"/> noch
        /// nicht hat; Zips mit unveränderter Marke für dieses Projekt werden nicht geöffnet.</summary>
        private void PackedCopies(string folder, Func<string, bool> taken, Dictionary<string, Session> copies)
        {
            if (Checked(Path.Combine(folder, ArchivePacker.PackedFolderName)) is not { } packed) return;
            var zips = Entries(packed).OfType<FileInfo>()
                .Where(f => f.Name.EndsWith(ZipExtension, StringComparison.OrdinalIgnoreCase))   // nicht *.zip.part, *.zipx
                .OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var zip in zips)
            {
                if (Stop()) return;
                if (Checked(zip.FullName) is not { } path) continue;
                long length, mtime;
                try
                {
                    length = zip.Length;
                    mtime = zip.LastWriteTimeUtc.Ticks;
                }
                catch (Exception e) when (IsReadError(e))
                {
                    continue;
                }
                var markKey = ZipPrefix + path + "|" + projectDir + "\\";
                if (zipMark(markKey) is { } seen && seen.Length == length && seen.MTimeTicks == mtime && seen.Offset == seen.Length)
                    continue;   // dieses Zip ist für das Projekt schon ganz gelesen
                var sort = PeriodEnd(zip.Name, DateTime.UtcNow) ?? mtime;
                List<(string Rel, long Length)> entries;
                try
                {
                    zipOpened?.Invoke(path);
                    using var source = new ZipSource(path);
                    entries = source.Files(projectDir + "\\").Select(rel => (rel, source.Length(rel))).ToList();
                }
                catch (Exception e) when (IsReadError(e))
                {
                    continue;   // kaputt oder gesperrt: keine Marke, der nächste Lauf versucht es wieder
                }
                _zips.Add(new TranscriptZip(path, markKey, new CatalogFileState(length, mtime, length, [])));
                var metas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (rel, _) in entries)
                    if (rel.EndsWith(MetaSuffix, StringComparison.OrdinalIgnoreCase)) metas[rel] = rel;
                var found = new Dictionary<string, Session>(StringComparer.OrdinalIgnoreCase);
                foreach (var (rel, entryLength) in entries)
                {
                    if (entryLength < 0 || ClassifyIn(rel[(projectDir.Length + 1)..]) is not { } c || taken(c.Session)) continue;
                    var meta = c.IsAgent && metas.TryGetValue(rel[..^Jsonl.Length] + MetaSuffix, out var m) ? m : null;
                    var item = new TranscriptItem(TranscriptOrigin.Zip, ZipPrefix + path + "|" + rel, ClaudePrefix + rel, path, rel, rel,
                        c.Session, c.IsAgent, c.AgentId, meta is null ? null : path, meta, entryLength, mtime);
                    var session = Get(found, c.Session);
                    if (c.IsAgent) session.Agents.Add(new Found(item, sort, sort));
                    else session.Main = new Found(item, sort, sort);
                }
                foreach (var (id, session) in found) copies[id] = session;
            }
        }

        /// <summary>Agentenprotokolle unter ‹sitzungsordner›\subagents (rekursiv, ohne Fassungen und halbe Kopien), je mit der
        /// Meta-Datei im selben Ordner, wenn es sie gibt.</summary>
        private static List<Found> AgentFiles(TranscriptOrigin origin, string keyPrefix, string sessionFolder, string sessionRel,
            string sessionId)
        {
            var list = new List<Found>();
            if (Checked(Path.Combine(sessionFolder, Subagents)) is not { } subagents) return list;
            var found = new List<(string Path, string Name, long Length, long Ticks, long Born)>();
            var metas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                // Below überspringt Verknüpfungen nur darunter; der Ordner subagents selbst darf auch keine sein
                var folder = new DirectoryInfo(subagents);
                if (!folder.Exists || (folder.Attributes & FileAttributes.ReparsePoint) != 0) return list;
                foreach (var file in folder.EnumerateFiles("*", Below))
                {
                    if (file.Name.EndsWith(MetaSuffix, StringComparison.OrdinalIgnoreCase))
                    {
                        if (Checked(file.FullName) is { } meta) metas[meta] = meta;
                        continue;
                    }
                    if (!IsAgentName(file.Name) || Checked(file.FullName) is not { } path) continue;
                    var changed = file.LastWriteTimeUtc.Ticks;
                    found.Add((path, file.Name, file.Length, changed, Born(file, changed)));
                }
            }
            catch (Exception e) when (IsReadError(e))
            {
                // Ordner verschwand oder ist gesperrt: was bis dahin gefunden wurde
            }
            foreach (var (path, name, length, ticks, born) in found)
            {
                var rel = sessionRel + "\\" + Subagents + path[subagents.Length..];
                var meta = metas.TryGetValue(path[..^Jsonl.Length] + MetaSuffix, out var m) ? m : null;
                list.Add(new Found(new TranscriptItem(origin, keyPrefix + rel, ClaudePrefix + rel, path, null, rel, sessionId, true,
                    AgentIdOf(name), meta, null, length, ticks), ticks, born));
            }
            return list;
        }
    }

    // ------------------------------------------------------------------ Regeln der Namen und Pfade

    /// <summary>Kennung eines Hauptprotokolls ‹sitzung›.jsonl (Fassungen haben einen Punkt im Namen und fallen so heraus).</summary>
    private static string? MainId(string name)
    {
        if (!name.EndsWith(Jsonl, StringComparison.OrdinalIgnoreCase)) return null;
        var stem = name[..^Jsonl.Length];
        return SafeSession.IsMatch(stem) ? stem : null;
    }

    /// <summary>*.jsonl, keine frühere Fassung (halbe Kopien enden auf .cockpit-part, nicht auf .jsonl).</summary>
    private static bool IsAgentName(string name) =>
        name.EndsWith(Jsonl, StringComparison.OrdinalIgnoreCase)
        && !name.EndsWith(ArchiveSync.PartSuffix, StringComparison.OrdinalIgnoreCase)
        && !name.Contains(ArchiveSync.VersionMarker, StringComparison.OrdinalIgnoreCase);

    private static string AgentIdOf(string name)
    {
        var stem = name[..^Jsonl.Length];
        return stem.StartsWith(AgentPrefix, StringComparison.Ordinal) && stem.Length > AgentPrefix.Length ? stem[AgentPrefix.Length..] : stem;
    }

    /// <summary>Ein Eintrag eines Zips unter ‹projekt›\: Hauptprotokoll ‹sitzung›.jsonl oder Agentenprotokoll
    /// ‹sitzung›\subagents\…\*.jsonl; sonst null.</summary>
    private static (string Session, bool IsAgent, string? AgentId)? ClassifyIn(string rest)
    {
        var cut = rest.IndexOf('\\');
        if (cut < 0) return MainId(rest) is { } id ? (id, false, null) : null;
        var session = rest[..cut];
        if (!SafeSession.IsMatch(session)) return null;
        var below = rest[(cut + 1)..];
        if (!below.StartsWith(Subagents + "\\", StringComparison.OrdinalIgnoreCase)) return null;
        var name = below[(below.LastIndexOf('\\') + 1)..];
        return IsAgentName(name) ? (session, true, AgentIdOf(name)) : null;
    }

    private static Session Get(Dictionary<string, Session> map, string id)
    {
        if (!map.TryGetValue(id, out var s)) map[id] = s = new Session(id);
        return s;
    }

    /// <summary>Pfad nach der Pfadregel, nur wenn die Normalisierung ihn nicht ändert; sonst null.</summary>
    private static string? Checked(string path) =>
        UrlPolicy.CheckLocalPath(path) is { } p && string.Equals(p, path, StringComparison.OrdinalIgnoreCase) ? p : null;

    /// <summary>Einträge eines Ordners ohne Verknüpfungen; fehlend, gesperrt oder verschwunden → was bis dahin gefunden wurde.</summary>
    private static List<FileSystemInfo> Entries(string folder)
    {
        var list = new List<FileSystemInfo>();
        try
        {
            if (!Directory.Exists(folder)) return list;
            foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", Here)) list.Add(info);
        }
        catch (Exception e) when (IsReadError(e))
        {
        }
        return list;
    }
}

/// <summary>Hält beim Lesen höchstens ein Zip offen: dasselbe für aufeinanderfolgende Einträge, freigegeben bei einer anderen
/// Quelle, ohne weitere Datei oder nach <see cref="ReleaseBytes"/> entpackten Bytes (der Zwischenspeicher von ZipSource wächst
/// sonst bis 64 MiB im Speicher und 2 GiB in temporären Dateien). Ein Eintrag wird beim Öffnen ganz entpackt (ZipSource, über
/// 64 MiB in eine temporäre Datei); das unterbricht kein Abbruch. <paramref name="opened"/> hört vor jedem Öffnen eines Zips mit
/// dessen Pfad mit (Tests). Nicht für mehrere Threads.</summary>
public sealed class TranscriptZipReader(Action<string>? opened = null) : IDisposable
{
    /// <summary>Freigabe nach so vielen entpackten Bytes (wie der Speicher von ZipSource, 64 MiB).</summary>
    internal const long DefaultReleaseBytes = 64L << 20;

    private ZipSource? _source;
    private string? _path;
    private long _unpacked;

    /// <summary>Schwelle der Freigabe (<see cref="DefaultReleaseBytes"/>); in Tests kleiner.</summary>
    internal long ReleaseBytes { get; init; } = DefaultReleaseBytes;

    /// <summary>Öffnet den Eintrag <paramref name="entry"/> des Zips <paramref name="zipPath"/> lesend und suchbar (Fehler wie
    /// <see cref="ZipSource.Open"/>, ein beschädigter Eintrag → <see cref="ArchiveEntryDamagedException"/>).</summary>
    public Stream Open(string zipPath, string entry)
    {
        if (_source is null || !string.Equals(_path, zipPath, StringComparison.OrdinalIgnoreCase))
        {
            Close();
            opened?.Invoke(zipPath);
            _source = new ZipSource(zipPath);
            _path = zipPath;
        }
        _unpacked += Math.Max(0, _source.Length(entry));
        return _source.Open(entry);
    }

    /// <summary>Nach jeder Datei: freigeben, wenn <paramref name="next"/> (null = keine weitere) nicht aus demselben Zip kommt
    /// oder schon viel entpackt wurde.</summary>
    public void After(TranscriptItem? next)
    {
        if (_source is null) return;
        if (_unpacked >= ReleaseBytes || next is null || next.Origin != TranscriptOrigin.Zip
            || !string.Equals(next.Path, _path, StringComparison.OrdinalIgnoreCase))
            Close();
    }

    public void Dispose() => Close();

    private void Close()
    {
        _source?.Dispose();
        _source = null;
        _path = null;
        _unpacked = 0;
    }
}
