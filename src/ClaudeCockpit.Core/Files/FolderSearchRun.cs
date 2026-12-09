// FolderSearchRun.cs – ein Durchlauf der Ordnersuche ohne Dateisystem: Namenstreffer sofort, Inhalt Datei für Datei
//                      aus Strömen, Grenzen und Teilergebnisse höchstens alle 250 ms
// Stand: 2026-10-25
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Files;

public sealed class FolderSearchRun
{
    /// <summary>Höchstens so viele Namenstreffer: die Hälfte der Grenze gesamt.</summary>
    public const int MaxNameHits = SearchLimits.MaxResults / 2;

    /// <summary>Blockgröße beim Lesen; je Block wird der Abbruch geprüft.</summary>
    private const int BlockBytes = 64 * 1024;

    private static readonly TimeSpan BatchInterval = TimeSpan.FromMilliseconds(SearchLimits.BatchIntervalMs);

    private readonly int _id;
    private readonly string _query;
    private readonly string? _root;
    private readonly Func<string, bool> _isWorkfile;
    private readonly Func<TimeSpan> _clock;
    private readonly List<SearchFileHit> _names = [];
    private readonly List<SearchFileHit> _content = [];
    private byte[]? _buffer;
    private TimeSpan _lastBatch;
    private int _results;
    private int _scanned;
    private bool _truncated;
    private bool _namesMatched;
    private bool _finished;

    /// <param name="id">Kennung der Anfrage (<c>search.id</c>), steht in jedem Batch.</param>
    /// <param name="query">Suchtext der Seite (einfacher Text); leer findet nichts.</param>
    /// <param name="checkedRoot">Arbeitsordner der Sitzung nach der Pfadregel; null = gesperrt.</param>
    /// <param name="isWorkfile">Workfile der Sitzung (Abzeichen „in der Sitzung“), mit einem geprüften Pfad.</param>
    /// <param name="clock">monotone Zeit für den Takt der Batches.</param>
    public FolderSearchRun(int id, string query, string? checkedRoot, Func<string, bool> isWorkfile, Func<TimeSpan> clock)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(isWorkfile);
        ArgumentNullException.ThrowIfNull(clock);
        _id = id;
        _query = query;
        _root = UrlPolicy.CheckLocalPath(checkedRoot);
        _isWorkfile = isWorkfile;
        _clock = clock;
        _lastBatch = clock();
    }

    /// <summary>Die Grenze <see cref="SearchLimits.MaxResults"/> ist erreicht: Der Host liest keine weitere Datei.</summary>
    public bool Full => _results >= SearchLimits.MaxResults;

    /// <summary>
    /// Namenstreffer über die ganze Liste (sofort, ohne Dateizugriff), höchstens <see cref="MaxNameHits"/>; liefert den
    /// ersten Batch. Nur einmal je Suche und vor <see cref="Finish"/>.
    /// </summary>
    public SearchBatch MatchNames(IReadOnlyList<string> checkedFiles)
    {
        ArgumentNullException.ThrowIfNull(checkedFiles);
        if (_namesMatched || _finished) throw new InvalidOperationException("Namen werden je Suche einmal abgeglichen, vor dem Ende.");
        _namesMatched = true;

        if (_query.Length > 0 && _root is not null)
        {
            foreach (var file in checkedFiles)
            {
                if (file is null || SessionPaths.Relative(file, _root) is not { } relPath) continue;
                var rank = TextSearch.NameMatchRank(relPath, _query);
                if (rank == 0) continue;
                if (_names.Count >= MaxNameHits)
                {
                    _truncated = true;   // es gibt mehr Namen, als gezeigt werden
                    break;
                }
                _names.Add(new SearchFileHit(file, relPath, _isWorkfile(file), rank, HitCount: 0, Hits: []));
            }
        }
        _results += _names.Count;
        return TakeBatch(done: false, error: null);
    }

    /// <summary>
    /// Inhalt einer Datei (Regeln im Kopf); liefert einen Batch, wenn seit dem letzten mindestens
    /// <see cref="SearchLimits.BatchIntervalMs"/> vergangen sind, sonst null. Nach <see cref="Full"/> oder
    /// <see cref="Finish"/> liest und zählt sie nichts mehr (null).
    /// </summary>
    public SearchBatch? ScanContent(string checkedFile, Stream? content, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(checkedFile);
        ct.ThrowIfCancellationRequested();
        if (_finished || Full) return null;
        _scanned++;

        if (content is not null && _query.Length > 0 && SessionPaths.Relative(checkedFile, _root) is { } relPath
            && ReadText(content, ct) is { } text)
        {
            var rest = SearchLimits.MaxResults - _results;
            var deliver = Math.Min(TextSearch.MaxHitsPerFile, rest);
            var found = TextSearch.FindInText(text, _query, deliver + 1);   // einer mehr: „20+“ bzw. Grenze erreicht
            if (found.Count > 0)
            {
                IReadOnlyList<LineHit> hits = found.Count > deliver ? [.. found.Take(deliver)] : found;
                if (found.Count > rest) _truncated = true;
                _content.Add(new SearchFileHit(checkedFile, relPath, _isWorkfile(checkedFile), NameRank: 0, found.Count, hits));
                _results += hits.Count;
                if (Full) _truncated = true;   // die übrigen Dateien werden nicht mehr durchsucht
            }
        }
        return _clock() - _lastBatch >= BatchInterval ? TakeBatch(done: false, error: null) : null;
    }

    /// <summary>Letzter Batch mit <c>Done</c> und allen noch nicht gelieferten Treffern; <paramref name="error"/> ist ein
    /// deutscher Satz (z. B. <see cref="HostTexts.SearchRootUnreadable"/>), <paramref name="listTruncated"/> = die Liste
    /// der Dateien wurde gekürzt (setzt <c>Truncated</c>).</summary>
    public SearchBatch Finish(string? error, bool listTruncated)
    {
        _finished = true;
        if (listTruncated) _truncated = true;
        return TakeBatch(done: true, error);
    }

    private SearchBatch TakeBatch(bool done, string? error)
    {
        var batch = new SearchBatch(_id, [.. _names], [.. _content], done, _truncated, _scanned, error);
        _names.Clear();
        _content.Clear();
        _lastBatch = _clock();
        return batch;
    }

    /// <summary>Text der Datei oder null (zu groß, binär, Lesefehler).</summary>
    private string? ReadText(Stream content, CancellationToken ct)
    {
        try
        {
            if (content.CanSeek && content.Length > SearchLimits.MaxContentFileBytes) return null;   // nie gelesen
            var buffer = _buffer ??= new byte[SearchLimits.MaxContentFileBytes + 1];
            var head = Fill(content, buffer, 0, TextFileDecoder.SniffBytes, ct);
            if (TextFileDecoder.LooksBinary(buffer.AsSpan(0, head))) return null;
            var length = head < TextFileDecoder.SniffBytes ? head : Fill(content, buffer, head, buffer.Length, ct);
            if (length > SearchLimits.MaxContentFileBytes) return null;   // ohne Länge oder gewachsen: zu groß
            return TextFileDecoder.Decode(buffer.AsSpan(0, length)).Text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Liest ab <paramref name="start"/> bis <paramref name="end"/> oder zum Ende des Stroms in Blöcken;
    /// liefert die erreichte Stelle.</summary>
    private static int Fill(Stream stream, byte[] buffer, int start, int end, CancellationToken ct)
    {
        var position = start;
        while (position < end)
        {
            ct.ThrowIfCancellationRequested();
            var n = stream.Read(buffer, position, Math.Min(BlockBytes, end - position));
            if (n <= 0) break;
            position += n;
        }
        return position;
    }
}
