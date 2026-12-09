// TaskListHolder.cs – Aufgabenliste eines Teams oder der Sitzung ohne Team, gehalten über das Löschen hinaus
// Zweck: Baut aus den gelesenen Aufgabendateien den Block der Oberfläche. Claude löscht eine Liste 5 s nach der letzten Erledigung Datei für Datei; der
//        Holder hält dann die erledigten Einträge mit AllDone („✓ alle ‹n› erledigt“), bis neue Aufgaben entstehen.
//        Der Tracker übergibt je Poll alle gelesenen Aufgaben (höchstens TeamFiles.MaxListed) und ruft ihn nur
//        unter seiner Sperre `_gate`; Reset beim Ende des Teams.
// Stand: 2026-10-28
namespace ClaudeCockpit.Core.Teams;

/// <summary>Hält die Aufgabenliste eines Teams oder einer Sitzung, auch nachdem Claude sie gelöscht hat. Nicht
/// thread-sicher.</summary>
public sealed class TaskListHolder
{
    /// <summary>Höchstzahl der Aufgaben in <see cref="TaskListDto.Items"/> (die höchsten Nummern).</summary>
    public const int MaxTasks = 500;

    /// <summary>Höchstzahl der offenen Blocker je Aufgabe (gemessen 0–2).</summary>
    public const int MaxBlockedBy = 50;

    private TaskListDto? _state;
    private HashSet<string> _stateIds = new(StringComparer.Ordinal);   // alle Nummern des Stands, auch über MaxTasks
    private bool _stateAllDone;                                         // alle Aufgaben des Stands erledigt

    /// <summary>Steigt bei jeder inhaltlichen Änderung des Stands; beginnt bei 0.</summary>
    public long Version { get; private set; }

    /// <summary>Übernimmt die aktuell gelesenen Aufgaben und liefert den Stand danach (auch unverändert).</summary>
    /// <param name="current">alle gelesenen Aufgaben der Liste (leer = Liste fehlt oder ist gelöscht).</param>
    /// <param name="ownerColor">Claudes Farbname zum Namen eines Besitzers oder null.</param>
    /// <returns>die Liste, die gehaltene Liste mit <c>AllDone</c> oder null (kein Block).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="current"/> oder <paramref name="ownerColor"/> ist null.</exception>
    public TaskListDto? Update(IReadOnlyList<TaskFile> current, Func<string?, string?> ownerColor)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(ownerColor);

        var byId = new Dictionary<string, TaskFile>(StringComparer.Ordinal);
        foreach (var task in current)
            if (task is not null) byId.TryAdd(task.Id, task);                 // doppelte Nummer: die erste gilt

        if (byId.Count == 0)
        {
            if (_state is not null && _stateAllDone && _state.Items.Count > 0)
                Set(_state.AllDone ? _state : _state with { AllDone = true }, _stateIds, allDone: true);
            else
                Set(null, new HashSet<string>(StringComparer.Ordinal), allDone: false);
            return _state;
        }

        var allCompleted = byId.Values.All(t => t.Status == TeamReader.StatusCompleted);
        if (_state is not null && _stateAllDone && allCompleted
            && byId.Count < _stateIds.Count && byId.Keys.All(_stateIds.Contains))
            return _state;                                                      // Löschen in Schritten: Stand bleibt

        Set(Build(byId, ownerColor), [.. byId.Keys], allCompleted);
        return _state;
    }

    /// <summary>Vergisst den Stand.</summary>
    public void Reset() => Set(null, new HashSet<string>(StringComparer.Ordinal), allDone: false);

    private static TaskListDto Build(Dictionary<string, TaskFile> byId, Func<string?, string?> ownerColor)
    {
        var sorted = byId.Values.OrderBy(t => t.Id, IdComparer.Instance).ToList();
        var shown = sorted.Skip(Math.Max(0, sorted.Count - MaxTasks));
        var items = shown.Select(t => new TaskItemDto(t.Id, t.Subject, t.Status, t.Owner,
            t.Owner is null ? null : ownerColor(t.Owner), OpenBlockers(t, byId))).ToList();
        return new TaskListDto(items, AllDone: false, Total: byId.Count);
    }

    /// <summary>Blocker, die in der Liste stehen und nicht erledigt sind, ohne Doppelte, höchstens
    /// <see cref="MaxBlockedBy"/>, in der Folge der Datei.</summary>
    private static List<string> OpenBlockers(TaskFile task, Dictionary<string, TaskFile> byId)
    {
        var open = new List<string>();
        foreach (var id in task.BlockedBy ?? [])
        {
            if (open.Count == MaxBlockedBy) break;
            if (id is not null && byId.TryGetValue(id, out var blocker)
                && blocker.Status != TeamReader.StatusCompleted && !open.Contains(id))
                open.Add(id);
        }
        return open;
    }

    private void Set(TaskListDto? state, HashSet<string> ids, bool allDone)
    {
        if (!Same(_state, state))
        {
            _state = state;
            Version++;
        }
        _stateIds = ids;
        _stateAllDone = allDone;
    }

    private static bool Same(TaskListDto? a, TaskListDto? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null || a.AllDone != b.AllDone || a.Total != b.Total || a.Items.Count != b.Items.Count)
            return false;
        for (var i = 0; i < a.Items.Count; i++)
        {
            var x = a.Items[i];
            var y = b.Items[i];
            if (x.Id != y.Id || x.Subject != y.Subject || x.Status != y.Status || x.Owner != y.Owner
                || x.OwnerColor != y.OwnerColor || !x.BlockedBy.SequenceEqual(y.BlockedBy))
                return false;
        }
        return true;
    }

    /// <summary>Nummern: reine Ziffernfolgen nach ihrem Zahlenwert (beliebig lang) vor allen anderen, bei Gleichstand
    /// und sonst ordinal.</summary>
    private sealed class IdComparer : IComparer<string>
    {
        public static readonly IdComparer Instance = new();

        public int Compare(string? a, string? b)
        {
            a ??= string.Empty;
            b ??= string.Empty;
            var numA = IsDigits(a);
            var numB = IsDigits(b);
            if (numA != numB) return numA ? -1 : 1;
            if (numA)
            {
                var ta = a.AsSpan().TrimStart('0');
                var tb = b.AsSpan().TrimStart('0');
                var byValue = ta.Length != tb.Length ? ta.Length.CompareTo(tb.Length) : ta.SequenceCompareTo(tb);
                if (byValue != 0) return byValue;
            }
            return string.CompareOrdinal(a, b);
        }

        private static bool IsDigits(string s) => s.Length > 0 && s.All(char.IsAsciiDigit);
    }
}
