// TranscriptFileScan.cs – gemeinsamer Teil eines Laufs über die Protokolle eines Projekts für das Artefakt-Verzeichnis und die
//                         Statistik: Planung je Datei, Öffnen mit Anfang, Marken der Zips samt Stand „versucht“, Zeilenende
// Zweck: Plan plant die Dateien eines Projekts mit Arbeit (über TranscriptSources.PlanProject) und führt die Marken der
//        aufgelisteten Zips; Open öffnet eine geplante Datei mit ihrem Anfang und ihrem Startpunkt; LineEnd und SafePosition helfen
//        den Zeilenschleifen. Je Leser eigen bleiben die Schleife über die Dateien und über die Zeilen, das Sammeln der Stücke und
//        die Commits samt Transaktion – hier wird nichts gelesen außer dem Anfang, nichts geschrieben und nichts protokolliert.
// Stand: 2026-11-25
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Transcripts;

/// <summary>Eine Datei mit Arbeit: eigener Stand, Stand des Originals (nur ohne eigenen, für eine Kopie) und die vor dem Lauf
/// erwarteten Bytes.</summary>
public sealed record TranscriptPlanned(TranscriptItem Item, CatalogFileState? Own, CatalogFileState? Original, long Bytes);

/// <summary>Eine zum Lesen geöffnete Datei: Stream (gehört dieser Hülle), Länge beim Öffnen, gelesener Anfang und Startpunkt.</summary>
public sealed class TranscriptOpenFile : IDisposable
{
    internal TranscriptOpenFile(TranscriptPlanned planned, Stream stream, long length, byte[] head, long from)
    {
        Planned = planned;
        Stream = stream;
        Length = length;
        Head = head;
        From = from;
    }

    public TranscriptPlanned Planned { get; }

    /// <summary>Lesbar und suchbar; seine Stellung ist nach dem Öffnen unbestimmt (der Leser sucht selbst den Startpunkt).</summary>
    public Stream Stream { get; }

    public long Length { get; }

    public byte[] Head { get; }

    /// <summary>Ab hier liest der Leser (Kopf von <see cref="TranscriptFileScan"/>).</summary>
    public long From { get; }

    /// <summary>Stand nach dem Lesen: Länge beim Öffnen (mindestens bis wohin gelesen), Änderungszeit der Planung,
    /// <paramref name="resume"/> und der gelesene Anfang.</summary>
    public CatalogFileState State(long resume, long bytesRead) =>
        new(Math.Max(Length, From + bytesRead), Planned.Item.MTimeTicks, resume, Head);

    public void Dispose() => Stream.Dispose();
}

/// <summary>Plan eines Laufs über die Protokolle eines Projekts samt Marken der Zips (Regeln im Kopf).</summary>
public sealed class TranscriptFileScan
{
    /// <summary>Offset im Stand eines beschädigten Zip-Eintrags; ein echter Lesestand ist nie negativ.</summary>
    public const long DamagedOffset = -1;

    private const int StreamBuffer = 64 * 1024;

    private readonly Dictionary<string, ZipMark> _marks = new(StringComparer.OrdinalIgnoreCase);   // Pfad des Zips → Marke

    private TranscriptFileScan(IReadOnlyList<TranscriptPlanned> files, bool cancelled)
    {
        Files = files;
        Cancelled = cancelled;
    }

    /// <summary>Die Dateien mit Arbeit in Lesefolge (leer, wenn der Abbruch kam).</summary>
    public IReadOnlyList<TranscriptPlanned> Files { get; private set; }

    /// <summary>Der Abbruch kam bei der Planung (dann ist <see cref="Files"/> leer).</summary>
    public bool Cancelled { get; private set; }

    /// <summary>Plant das Projekt <paramref name="projectDir"/> (Regeln im Kopf; Quellen wie
    /// <see cref="TranscriptSources.PlanProject"/>). <paramref name="fileState"/> liefert den gemerkten Stand einer Quelle;
    /// <paramref name="zipOpened"/> hört vor jedem Öffnen eines Zips zum Auflisten mit (Tests). Abbruch über das Token bei der
    /// Planung und je Datei → <see cref="Cancelled"/>. <paramref name="order"/>: Lesefolge der Sitzungen
    /// (<see cref="TranscriptOrder"/>, Standard wie bisher).</summary>
    public static TranscriptFileScan Plan(string? projectsDir, string? projectDir, IReadOnlyList<string>? archiveFolders,
        Func<string, CatalogFileState?> fileState, CancellationToken ct, Action<string>? zipOpened = null,
        TranscriptOrder order = TranscriptOrder.ChangedNewestFirst)
    {
        ArgumentNullException.ThrowIfNull(fileState);
        var sources = TranscriptSources.PlanProject(projectsDir, projectDir, archiveFolders, fileState, ct, zipOpened, order);
        var scan = new TranscriptFileScan([], sources.Cancelled);
        if (sources.Cancelled) return scan;
        foreach (var zip in sources.Zips) scan._marks[zip.Path] = new ZipMark(zip.MarkKey, zip.Mark);
        var files = new List<TranscriptPlanned>();
        foreach (var item in sources.Items)
        {
            if (ct.IsCancellationRequested)
            {
                scan.Cancelled = true;
                return scan;
            }
            if (scan.PlanItem(item, fileState) is { } planned) files.Add(planned);
        }
        scan.Files = files;
        return scan;
    }

    /// <summary>Öffnet eine geplante Datei (Regeln im Kopf); null = nicht lesbar, übergangen (<paramref name="damaged"/>: ein
    /// Eintrag des Zips ließ sich nicht entpacken). <paramref name="wrap"/> ersetzt den Stream vor dem Lesen (nur Tests: Quelle,
    /// Stream → Stream).</summary>
    public static TranscriptOpenFile? Open(TranscriptPlanned planned, TranscriptZipReader zips, Func<string, Stream, Stream>? wrap,
        out bool damaged)
    {
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentNullException.ThrowIfNull(zips);
        damaged = false;
        var item = planned.Item;
        Stream stream;
        try
        {
            stream = item.Origin == TranscriptOrigin.Zip
                ? zips.Open(item.Path, item.Entry!)
                : new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, StreamBuffer,
                    FileOptions.SequentialScan);
        }
        catch (ArchiveEntryDamagedException)
        {
            damaged = true;
            return null;
        }
        catch (Exception e) when (TranscriptSources.IsReadError(e))
        {
            return null;
        }
        if (wrap is not null) stream = wrap(item.Key, stream);
        var handedOver = false;
        try
        {
            var length = stream.Length;
            var head = TranscriptSources.ReadHead(stream);
            // null: seit der Planung unverändert geworden – ab dem Ende (gleich dem gemerkten Offset)
            var from = TranscriptSources.StartOffset(planned.Own, planned.Original, length, item.MTimeTicks, head) ?? length;
            var file = new TranscriptOpenFile(planned, stream, length, head, from);
            handedOver = true;
            return file;
        }
        catch (Exception e) when (TranscriptSources.IsReadError(e))
        {
            return null;
        }
        finally
        {
            if (!handedOver) stream.Dispose();
        }
    }

    /// <summary>Eine geplante Datei ließ sich nicht lesen: Ist sie ein Eintrag eines Zips, bekommt das Zip in diesem Lauf keine
    /// Marke; ein beschädigter Eintrag bekommt den Stand „versucht“ (Rückgabe, der Leser schreibt ihn mit seinem Stück). Sonst
    /// null (der Stand bleibt, der nächste Lauf versucht es wieder).</summary>
    public (string Source, CatalogFileState State)? Failed(TranscriptItem item, bool damaged)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Origin != TranscriptOrigin.Zip) return null;
        if (_marks.TryGetValue(item.Path, out var mark)) mark.Clean = false;
        return damaged ? (item.Key, new CatalogFileState(item.Length, item.MTimeTicks, DamagedOffset, [])) : null;
    }

    /// <summary>Die Marken der Zips, deren gewählte Einträge alle ohne Fehler gelesen wurden; nur am Ende eines Laufs ohne
    /// Abbruch zu schreiben.</summary>
    public IEnumerable<(string Source, CatalogFileState State)> CleanMarks() =>
        _marks.Values.Where(m => m.Clean).Select(m => (m.Key, m.State)).ToList();

    /// <summary>Ende der Zeile samt „\n“ (bzw. „\r\n“), wenn hinter <paramref name="contentEnd"/> wirklich ein Zeilenende steht;
    /// sonst null (halbe letzte Zeile). Wirft nie.</summary>
    internal static long? LineEnd(Stream stream, long contentEnd, long endOfData)
    {
        if (contentEnd >= endOfData) return null;
        try
        {
            stream.Seek(contentEnd, SeekOrigin.Begin);
            var b = stream.ReadByte();
            if (b == '\n') return contentEnd + 1;
            if (b == '\r' && contentEnd + 1 < endOfData && stream.ReadByte() == '\n') return contentEnd + 2;
            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Stellung des Streams; nicht lesbar → <paramref name="fallback"/>. Wirft nie.</summary>
    internal static long SafePosition(Stream stream, long fallback)
    {
        try
        {
            return stream.Position;
        }
        catch
        {
            return fallback;
        }
    }

    private TranscriptPlanned? PlanItem(TranscriptItem item, Func<string, CatalogFileState?> fileState)
    {
        var own = fileState(item.Key);
        if (item.Origin == TranscriptOrigin.Zip && own is { Offset: DamagedOffset } && own.Length == item.Length
            && own.MTimeTicks == item.MTimeTicks)
        {
            // beschädigter Eintrag, schon versucht: nicht neu entpacken, bis sich das Zip ändert; das Zip bleibt ohne Marke
            if (_marks.TryGetValue(item.Path, out var mark)) mark.Clean = false;
            return null;
        }
        // eine Kopie ohne eigenen Stand erbt den von Claudes Datei (dieselbe Datei, bevor Claude aufräumte)
        var original = own is null && !string.Equals(item.InheritKey, item.Key, StringComparison.Ordinal)
            ? fileState(item.InheritKey)
            : null;
        // der Anfang ist noch unbekannt: der gemerkte gilt als gleich
        if (TranscriptSources.StartOffset(own, original, item.Length, item.MTimeTicks, (own ?? original)?.Head) is not { } from)
            return null;   // unverändert
        return new TranscriptPlanned(item, own, original, Math.Max(0, item.Length - from));
    }

    /// <summary>Marke eines Zips für das Projekt: geschrieben am Ende eines Laufs ohne Abbruch, wenn die Liste gelang und jeder
    /// gewählte eigene Eintrag ohne Fehler gelesen wurde (<see cref="Clean"/>).</summary>
    private sealed class ZipMark(string key, CatalogFileState state)
    {
        public string Key { get; } = key;
        public CatalogFileState State { get; } = state;
        public bool Clean { get; set; } = true;
    }
}
