// RoutineFileWriter.cs – schreibt routine.json nur bei Änderung
// Zweck: Resolve → ToJson → WriteAtomic, wenn die Bytes von der zuletzt geschriebenen Fassung abweichen oder das Ziel fehlt
//        (Aufräumen). Die Bytes werden erst nach erfolgreichem Schreiben gemerkt; Fehler wirft der Schreiber, der Aufrufer fängt.
//        Nicht thread-sicher: der Aufrufer ruft nacheinander auf.
// Stand: 2026-12-21
namespace ClaudeCockpit.Core.Handover;

public sealed class RoutineFileWriter(Func<string, bool> isNetworkDrive)
{
    private readonly Func<string, bool> _isNetworkDrive = isNetworkDrive ?? throw new ArgumentNullException(nameof(isNetworkDrive));
    private byte[]? _last;
    private string? _lastPath;

    /// <summary>true = geschrieben.</summary>
    public bool WriteIfNeeded(RoutineRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var bytes = RoutineFile.Resolve(request, _isNetworkDrive, File.Exists).ToJson();
        if (_last is not null && string.Equals(_lastPath, request.Path, StringComparison.Ordinal)
            && bytes.AsSpan().SequenceEqual(_last) && File.Exists(request.Path))
            return false;
        HandoverFiles.WriteAtomic(request.Path, bytes);
        _last = bytes;
        _lastPath = request.Path;
        return true;
    }
}
