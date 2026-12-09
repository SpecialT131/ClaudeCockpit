// CentralFrameBook.cs – Stand des Rahmens der Zentrale: Plan (FramePlan), Fläche, zuletzt gesendete Rechtecke, Fenster der
//                       Cockpits, erwartete Starts; Entscheidungen je Handlung, Folgen, Abgleich mit den Statusdateien und die
//                       Marken für central-state
// Stand: 2026-11-22
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Central;

/// <summary>Rahmen der Zentrale in physischen Pixeln mit Prüfung und Spaltenzahl (F4).</summary>
public sealed record CentralFrameArea(PixelRect Rect, FrameRectCheck Check, int MaxColumns)
{
    /// <summary>Auf einem Bildschirm und groß genug.</summary>
    public bool Ok => Check == FrameRectCheck.Ok;

    /// <summary>Fläche zum Rechteck <paramref name="rect"/> (Kopf, „Fläche“).</summary>
    public static CentralFrameArea For(PixelRect rect, IReadOnlyList<ScreenInfo> screens)
    {
        ArgumentNullException.ThrowIfNull(screens);
        var scale = AgentWindowPlacement.Largest(screens, rect)?.Scale ?? 1.0;
        return new CentralFrameArea(rect, FrameLayout.Check(rect, screens), FrameLayout.MaxColumnsFor(rect, scale));
    }
}

/// <summary>Ein Befehl an das Cockpit <paramref name="Key"/> mit seinem Fenster: mit <paramref name="Raise"/> Frame (legen und
/// heben), sonst FrameStay (legen ohne die Z-Reihenfolge zu ändern; Kopf, „Heben“).</summary>
public readonly record struct FrameSend(CockpitKey Key, long Hwnd, PixelRect Rect, bool Raise = false);

/// <summary>Rolle eines im Rahmen gestarteten Cockpits: vorn, nächste Spalte (Strg+Klick) bzw. Spalte 1 eines neuen
/// Nebeneinanders neben einem lebenden Cockpit.</summary>
public enum FrameStartRole { Front, Column, FirstColumn }

/// <summary>Ergebnis einer Entscheidung: Art, Befehle in Sendefolge, das Cockpit, das danach nach vorn käme (mit Fenster), eine
/// Spaltennummer (abgelehnt: die Höchstzahl; geschrumpft: die erste Spalte dahinter), beim Abgleich, wann neu zu lesen ist, und die Cockpits, deren FrameStay
/// auch minimiert hinausgeht.</summary>
public sealed record FrameDecision(FrameChangeKind Kind, IReadOnlyList<FrameSend> Sends, FrameSend? Front = null, int? Column = null,
                                   TimeSpan? Recheck = null, IReadOnlySet<CockpitKey>? KeepMinimized = null, int? LastColumn = null)
{
    /// <summary>Nichts zu tun.</summary>
    public static FrameDecision Nothing { get; } = new(FrameChangeKind.None, []);
}

/// <summary>Stand des Rahmens (Kopf). Thread-sicher.</summary>
public sealed class CentralFrameBook
{
    /// <summary>So lange nach einem eigenen Frame gilt eine Statusdatei ohne „framed“ als noch nicht nachgeführt.</summary>
    public static readonly TimeSpan SentGrace = TimeSpan.FromSeconds(3);

    /// <summary>So lange wartet ein erwarteter Start auf seine Statusdatei.</summary>
    public static readonly TimeSpan ExpectLimit = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private readonly Func<TimeSpan> _now;
    private readonly Dictionary<CockpitKey, Placed> _placed = [];
    private readonly Dictionary<CockpitKey, long> _windows = [];
    private readonly Dictionary<CockpitKey, DateTimeOffset?> _seen = [];
    private readonly Dictionary<CockpitKey, string> _ids = [];          // Kennung aus der Statusdatei
    private readonly Dictionary<int, Expected> _expected = [];
    private readonly Dictionary<CockpitKey, TimeSpan> _promised = [];   // entschieden, Sendung steht noch aus (Wettlauf 1)
    private readonly Dictionary<CockpitKey, TimeSpan> _released = [];   // eben gelöst; die Statusdatei folgt (Wettlauf 2)
    private FramePlan _plan = FramePlan.Empty;
    private CentralFrameArea? _area;
    private int _version;

    private readonly record struct Placed(PixelRect Rect, TimeSpan At);

    private readonly record struct Expected(FrameStartRole Role, PixelRect Rect, bool Raise, TimeSpan At, CockpitKey? Partner = null);

    /// <param name="now">Monotone Uhr (Frist nach eigenem Frame, Verfall der Erwartungen).</param>
    public CentralFrameBook(Func<TimeSpan> now)
    {
        ArgumentNullException.ThrowIfNull(now);
        _now = now;
    }

    /// <summary>Jetziger Plan.</summary>
    public FramePlan Plan
    {
        get { lock (_gate) return _plan; }
    }

    /// <summary>Jetzige Fläche oder null (die Seite hat noch kein Rechteck gemeldet).</summary>
    public CentralFrameArea? Area
    {
        get { lock (_gate) return _area; }
    }

    /// <summary>Zählt jede Änderung von Plan oder Fläche (die Zentrale schickt danach central-state).</summary>
    public int Version
    {
        get { lock (_gate) return _version; }
    }

    /// <summary>Ob <paramref name="key"/> im Rahmen liegt.</summary>
    public bool IsFramed(CockpitKey key)
    {
        lock (_gate) return _plan.Framed.Contains(key);
    }

    /// <summary>Fenster, Kennung und Feld seen aus den Statusdateien (lebende Einträge) merken, ohne den Plan zu ändern; die
    /// Fenster gerahmter Cockpits, die in der Lesung fehlen, bleiben.</summary>
    public void Observe(IReadOnlyList<CockpitStatus> cockpits)
    {
        ArgumentNullException.ThrowIfNull(cockpits);
        var read = cockpits.Where(c => c is { Kind: CockpitStatusKinds.Session }).Select(KeyOf).ToHashSet();
        lock (_gate) ObserveLocked(cockpits, _plan.Framed.Where(k => !read.Contains(k)).ToHashSet());
    }

    /// <summary>Klick auf eine laufende Sitzung: in den Rahmen und nach vorn; Front = das Ziel. Es hebt, was danach
    /// vorn liegt: das Ziel bzw. bei einer Spalte alle Spalten.</summary>
    public FrameDecision Front(CockpitKey key)
    {
        lock (_gate)
        {
            SetPlan(_plan.Bring(key));
            return new FrameDecision(FrameChangeKind.None, SendsFor(_plan, raiseFront: true), SendOf(key));
        }
    }

    /// <summary>Strg+Klick (<paramref name="raise"/>: die Spalten heben) bzw. Strg+Leertaste: Spalte auf-
    /// oder herausnehmen; abgelehnt → Plan unverändert, Column = die Höchstzahl.</summary>
    public FrameDecision Toggle(CockpitKey key, bool raise)
    {
        lock (_gate)
        {
            var change = _plan.ToggleColumn(key, _area?.MaxColumns ?? 1);
            if (change.Kind == FrameChangeKind.Refused) return new FrameDecision(FrameChangeKind.Refused, [], null, change.Column);
            SetPlan(change.Plan);
            var sends = SendsFor(_plan, raiseFront: raise);
            return new FrameDecision(change.Kind, sends, FocusOf(_plan) is { } focus ? SendOf(focus) : null, change.Column);
        }
    }

    /// <summary>Alle Spalten nach vorn: Fokus = <paramref name="focus"/>, wenn es eine Spalte ist, sonst die
    /// vordere, sonst die letzte; alle Spalten heben. Ohne Nebeneinander nichts.</summary>
    public FrameDecision SideFront(CockpitKey? focus)
    {
        lock (_gate)
        {
            if (_plan.Columns.Count == 0) return FrameDecision.Nothing;
            var target = focus is { } f && _plan.Columns.Contains(f) ? f
                : _plan.Front is { } front && _plan.Columns.Contains(front) ? front
                : _plan.Columns[^1];
            SetPlan(_plan.Bring(target));
            return new FrameDecision(FrameChangeKind.None, SendsFor(_plan, raiseFront: true), SendOf(target));
        }
    }

    /// <summary>Nebeneinander beenden: die zuletzt aktive Spalte (seen) bzw. die vordere bleibt vorn, die übrigen
    /// dahinter im ganzen Rahmen; nichts nach vorn, nichts hebt.</summary>
    public FrameDecision EndSide()
    {
        lock (_gate)
        {
            if (_plan.Columns.Count == 0) return FrameDecision.Nothing;
            CockpitKey? last = null;
            DateTimeOffset? lastSeen = null;
            foreach (var column in _plan.Columns)
            {
                if (_seen.TryGetValue(column, out var seen) && seen is { } s && (lastSeen is null || s > lastSeen))
                    (last, lastSeen) = (column, s);
            }
            SetPlan(_plan.EndSide(last));
            return new FrameDecision(FrameChangeKind.Ended, SendsFor(_plan, raiseFront: false));
        }
    }

    /// <summary>Lösen: aus dem Plan; die übrigen Spalten teilen den Rahmen neu (ohne Aktivieren, ohne Heben).</summary>
    public FrameDecision Release(CockpitKey key)
    {
        lock (_gate)
        {
            var before = _plan;
            SetPlan(_plan.Release(key));
            _placed.Remove(key);
            _promised.Remove(key);
            _released[key] = _now();
            return new FrameDecision(FrameChangeKind.Removed, ColumnsChanged(before) ? SendsFor(_plan, raiseFront: false) : []);
        }
    }

    /// <summary>In den Rahmen: vorn im Rahmen, ein Nebeneinander endet; das Ziel hebt, nichts kommt nach
    /// vorn.</summary>
    public FrameDecision Reframe(CockpitKey key)
    {
        lock (_gate)
        {
            SetPlan(_plan.Reframe(key));
            return new FrameDecision(FrameChangeKind.None, SendsFor(_plan, raiseFront: true));
        }
    }

    /// <summary>Rechteck eines Starts im Rahmen (Kopf): ganzer Rahmen; als Spalte die nächste Spalte (ohne Cockpit vorn der ganze
    /// Rahmen). Voll oder ohne gültige Fläche null.</summary>
    public PixelRect? StartRect(FrameStartRole role)
    {
        lock (_gate)
        {
            if (_area is not { Ok: true } area) return null;
            if (role == FrameStartRole.Front) return area.Rect;
            // Spalte 1 eines neuen Nebeneinanders – nur ohne bestehendes und mit Platz für zwei.
            if (role == FrameStartRole.FirstColumn)
                return _plan.Columns.Count == 0 && area.MaxColumns >= 2 ? FrameLayout.Columns(area.Rect, 2)[0] : null;
            var count = _plan.Columns.Count;
            if (count == 0)
            {
                if (_plan.Front is null) return area.Rect;
                return area.MaxColumns >= 2 ? FrameLayout.Columns(area.Rect, 2)[1] : null;
            }
            return count < area.MaxColumns ? FrameLayout.Columns(area.Rect, count + 1)[count] : null;
        }
    }

    /// <summary>„Nebeneinander mit“: <paramref name="first"/> wird Spalte 1,
    /// <paramref name="second"/> Spalte 2; nichts hebt, kein Front, beide auch minimiert. Besteht schon
    /// ein Nebeneinander oder sind es dieselben: Kind None ohne Befehle; passt keine zweite Spalte: Refused, Column = die
    /// Höchstzahl.</summary>
    public FrameDecision SideWith(CockpitKey first, CockpitKey second)
    {
        lock (_gate)
        {
            var change = _plan.SideWith(first, second, _area?.MaxColumns ?? 1);
            if (change.Kind == FrameChangeKind.Refused) return new FrameDecision(FrameChangeKind.Refused, [], null, change.Column);
            if (change.Kind != FrameChangeKind.Added) return FrameDecision.Nothing;
            SetPlan(change.Plan);
            return new FrameDecision(FrameChangeKind.Added, SendsFor(_plan, raiseFront: false), null, change.Column,
                                     KeepMinimized: new HashSet<CockpitKey> { first, second });
        }
    }

    /// <summary>Ein Cockpit mit der Prozessnummer <paramref name="pid"/> startet mit <paramref name="rect"/> im Rahmen; meldet es
    /// sich gerahmt, wird es vorn bzw. Spalte (<paramref name="raise"/>: als Spalte heben alle Spalten, Strg+Klick).</summary>
    /// <param name="partner">Nur mit <see cref="FrameStartRole.FirstColumn"/> (Pflicht): das lebende Cockpit, das Spalte 2
    /// wird, sobald sich der Start meldet.</param>
    public FrameDecision Expect(int pid, FrameStartRole role, PixelRect rect, bool raise, CockpitKey? partner = null)
    {
        if (role == FrameStartRole.FirstColumn && partner is null)
            throw new ArgumentException("Ein Start als Spalte 1 braucht die gewählte als Spalte 2.", nameof(partner));
        lock (_gate)
        {
            var expected = new Expected(role, rect, raise, _now(), role == FrameStartRole.FirstColumn ? partner : null);
            // Wettlauf 3: Die Statusdatei des neuen Cockpits kam vor Expect, der Abgleich hat es ohne „vorn“ aufgenommen.
            var adopted = _plan.Framed.FirstOrDefault(k => k.Pid == pid);
            if (pid > 0 && adopted.Pid == pid)
            {
                var keep = new HashSet<CockpitKey>();
                SetPlan(Apply(_plan, adopted, expected, out var raiseColumns, keep));
                return new FrameDecision(FrameChangeKind.None, SendsFor(_plan, raiseFront: raiseColumns),
                                         KeepMinimized: keep.Count > 0 ? keep : null);
            }
            _expected[pid] = expected;
            return FrameDecision.Nothing;
        }
    }

    /// <summary>Ob ein WM_WINDOWPOSCHANGED der Zentrale (<paramref name="windowPosFlags"/> = WINDOWPOS.flags) Lage oder Größe
    /// geändert hat: nicht beide von SWP_NOMOVE (0x2) und SWP_NOSIZE (0x1) gesetzt. Nur dann folgen die Cockpits.</summary>
    public static bool MovesOrSizes(uint windowPosFlags) => (windowPosFlags & (SwpNoSize | SwpNoMove)) != (SwpNoSize | SwpNoMove);

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;

    /// <summary>Neue Fläche; <paramref name="restored"/> = die Zentrale kommt eben aus
    /// „minimiert“ zurück.</summary>
    public FrameDecision SetArea(CentralFrameArea? area, bool restored = false)
    {
        lock (_gate)
        {
            var previous = _area;
            if (area == previous)
            {
                // dieselbe Fläche legt beim Wiederherstellen der Zentrale nach, was minimiert nur geplant war – sonst nichts.
                return restored && area is { Ok: true }
                    ? new FrameDecision(FrameChangeKind.None, SendsFor(_plan, raiseFront: false))
                    : FrameDecision.Nothing;
            }
            _area = area;
            _version++;
            if (area is not { Ok: true } ok) return FrameDecision.Nothing;
            if (previous is null)
            {
                var now = _now();
                foreach (var p in _plan.Placements(ok.Rect))
                    _placed.TryAdd(p.Key, new Placed(p.Rect, now));
            }
            var shrink = _plan.Shrink(ok.MaxColumns);
            SetPlan(shrink.Plan);
            var sends = SendsFor(_plan, raiseFront: false);
            return shrink.Kind == FrameChangeKind.Shrunk
                ? new FrameDecision(FrameChangeKind.Shrunk, sends, null, shrink.Column, LastColumn: shrink.LastColumn)
                : new FrameDecision(FrameChangeKind.None, sends);
        }
    }

    /// <summary>Abgleich mit den lebenden Einträgen der Statusdateien (Kopf, „Reconcile“): <paramref name="isAlive"/> fragt für
    /// ein Cockpit des Plans, das in der Lesung fehlt, ob es noch lebt (Prozessnummer, Startzeit); mit <paramref name="send"/> =
    /// false nur der Plan, keine Befehle.</summary>
    public FrameDecision Reconcile(IReadOnlyList<CockpitStatus> cockpits, Func<int, long, bool> isAlive, bool send = true)
    {
        ArgumentNullException.ThrowIfNull(cockpits);
        ArgumentNullException.ThrowIfNull(isAlive);
        var sessions = cockpits.Where(c => c is { Kind: CockpitStatusKinds.Session }).ToList();
        var read = sessions.Select(KeyOf).ToHashSet();
        List<CockpitKey> missing;
        lock (_gate) missing = _plan.Framed.Where(k => !read.Contains(k)).ToList();
        // nur ein Cockpit, das nicht mehr lebt, fällt heraus (Prozessabfrage außerhalb des Locks; meist keine).
        var kept = missing.Where(k => isAlive(k.Pid, k.Started)).ToHashSet();
        lock (_gate)
        {
            var now = _now();
            foreach (var pid in _expected.Where(e => now - e.Value.At > ExpectLimit).Select(e => e.Key).ToList())
                _expected.Remove(pid);
            foreach (var key in _promised.Where(p => now - p.Value >= SentGrace).Select(p => p.Key).ToList())
                _promised.Remove(key);
            foreach (var key in _released.Where(p => now - p.Value >= SentGrace).Select(p => p.Key).ToList())
                _released.Remove(key);
            ObserveLocked(cockpits, kept);
            var alive = new HashSet<CockpitKey>(read);
            alive.UnionWith(kept);
            var before = _plan;
            var plan = _plan.Prune(alive);
            var raise = false;
            var expected = false;
            var keep = new HashSet<CockpitKey>();   // die gewählte eines Starts als Spalte 1, auch minimiert
            TimeSpan? recheck = null;
            foreach (var s in sessions)
            {
                var key = KeyOf(s);
                var framedNow = s.Frame == CockpitFrameStates.Framed;
                if (plan.Framed.Contains(key))
                {
                    if (framedNow) continue;
                    if (GraceLeft(key, now) is { } left)
                    {
                        // noch in der Frist eines eigenen Frame – nach ihrem Ende neu lesen, sonst bliebe die Lücke.
                        recheck = recheck is { } r && r >= left ? r : left;
                        continue;
                    }
                    plan = plan.Release(key);
                    _placed.Remove(key);
                    continue;
                }
                if (!framedNow) continue;
                if (_expected.Remove(s.Pid, out var e))
                {
                    expected = true;
                    plan = Apply(plan, key, e, out var raiseColumns, keep);
                    raise |= raiseColumns;
                    continue;
                }
                if (_released.ContainsKey(key)) continue;   // Wettlauf 2: eben gelöst, die Statusdatei folgt noch
                plan = Adopt(plan, key);
                if (_area is { Ok: true } area) _placed[key] = new Placed(area.Rect, now);
            }
            foreach (var key in _placed.Keys.Where(k => !alive.Contains(k)).ToList())
                _placed.Remove(key);
            foreach (var key in _seen.Keys.Where(k => !alive.Contains(k)).ToList())
                _seen.Remove(key);
            foreach (var key in _ids.Keys.Where(k => !alive.Contains(k)).ToList())
                _ids.Remove(key);
            foreach (var key in _promised.Keys.Where(k => !alive.Contains(k)).ToList())
                _promised.Remove(key);
            SetPlan(plan);
            IReadOnlyList<FrameSend> sends = send && (ColumnsChanged(before) || expected) ? SendsFor(_plan, raiseFront: raise) : [];
            return sends.Count == 0 && recheck is null
                ? FrameDecision.Nothing
                : new FrameDecision(FrameChangeKind.None, sends, Recheck: recheck, KeepMinimized: keep.Count > 0 ? keep : null);
        }
    }

    /// <summary>Ein Befehl ging hinaus (der Ablauf meldet jede gelungene Sendung).</summary>
    public void Sent(FrameSend send)
    {
        lock (_gate)
        {
            _placed[send.Key] = new Placed(send.Rect, _now());
            _promised.Remove(send.Key);
        }
    }

    /// <summary>Alle gerahmten Cockpits mit bekanntem Fenster.</summary>
    public IReadOnlyList<FrameSend> FramedWindows()
    {
        lock (_gate)
        {
            return _plan.Framed.Where(k => _windows.TryGetValue(k, out var h) && h != 0)
                       .Select(k => new FrameSend(k, _windows[k], default))
                       .ToList();
        }
    }

    /// <summary>Marken front und column je Zeile über die Prozessnummer der Zeile, eine Zeile ohne
    /// Prozessnummer über die Kennung ihres gerahmten Cockpits.</summary>
    public IReadOnlyList<CentralRowView> Decorate(IReadOnlyList<CentralRowView> views)
    {
        ArgumentNullException.ThrowIfNull(views);
        FramePlan plan;
        Dictionary<CockpitKey, string> ids;
        lock (_gate)
        {
            plan = _plan;
            ids = new Dictionary<CockpitKey, string>(_ids);
        }
        var result = new CentralRowView[views.Count];
        for (var i = 0; i < views.Count; i++)
        {
            var view = views[i];
            var key = FramedKeyOf(view.Row, plan, ids);
            var column = key is { } k ? IndexOf(plan.Columns, k) : -1;
            var front = key is { } f && plan.Columns.Count == 0 && plan.Front == f;
            int? number = column >= 0 ? column + 1 : null;
            result[i] = view.Front == front && view.Column == number ? view : view with { Front = front, Column = number };
        }
        return result;
    }

    /// <summary>Stand central-state.frame; ohne Fläche null. Die Zeile einer Spalte über ihre Prozessnummer,
    /// sonst über die Kennung des gerahmten Cockpits.</summary>
    public CentralFrameView? View(IReadOnlyList<CentralRowView> views)
    {
        ArgumentNullException.ThrowIfNull(views);
        FramePlan plan;
        CentralFrameArea? area;
        Dictionary<CockpitKey, string> known;
        lock (_gate)
        {
            plan = _plan;
            area = _area;
            known = new Dictionary<CockpitKey, string>(_ids);
        }
        if (area is null) return null;
        var ids = new List<string>();
        foreach (var column in plan.Columns)
        {
            var row = views.FirstOrDefault(v => v.Row.Pid == column.Pid)
                      ?? (known.TryGetValue(column, out var id)
                          ? views.FirstOrDefault(v => v.Row.Pid is null && SameId(v.Row.SessionId, id))
                          : null);
            if (row is not null && !string.IsNullOrWhiteSpace(row.Row.SessionId)) ids.Add(row.Row.SessionId);
        }
        return new CentralFrameView(area.MaxColumns, ids);
    }

    // ── intern (unter dem Lock) ───────────────────────────────────────────────────────────────────────────────

    private static CockpitKey KeyOf(CockpitStatus c) => new(c.Pid, c.Started);

    private static int IndexOf(IReadOnlyList<CockpitKey> keys, CockpitKey key)
    {
        for (var i = 0; i < keys.Count; i++)
            if (keys[i] == key) return i;
        return -1;
    }

    /// <summary>Das gerahmte Cockpit einer Zeile: mit Prozessnummer das gerahmte mit dieser Nummer, ohne das gerahmte, dessen Statusdatei die Kennung der Zeile trägt; sonst null.</summary>
    private static CockpitKey? FramedKeyOf(CentralSessionRow row, FramePlan plan, IReadOnlyDictionary<CockpitKey, string> ids)
    {
        foreach (var key in plan.Framed)
        {
            if (row.Pid is { } pid ? key.Pid == pid : ids.TryGetValue(key, out var id) && SameId(row.SessionId, id))
                return key;
        }
        return null;
    }

    private static bool SameId(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Aufnehmen ohne „vorn“ (Neustart der Zentrale, Spalten voll); liegt danach keins vorn, wählt SetPlan das zuletzt aktive.</summary>
    private static FramePlan Adopt(FramePlan plan, CockpitKey key) =>
        plan.Framed.Contains(key) ? plan : plan with { Framed = plan.Framed.Append(key).ToArray() };

    /// <summary>Erwarteten Start anwenden: sein Rechteck gilt als gesendet; vorn (Bring) bzw. Spalte (voll: nur aufgenommen) bzw.
    /// Spalte 1 neben dem Partner.</summary>
    private FramePlan Apply(FramePlan plan, CockpitKey key, Expected e, out bool raiseColumns, HashSet<CockpitKey> keep)
    {
        _placed[key] = new Placed(e.Rect, _now());
        raiseColumns = false;
        if (e.Role == FrameStartRole.Front) return plan.Bring(key);
        if (e.Role == FrameStartRole.FirstColumn)
        {
            if (e.Partner is not { } partner || !_windows.ContainsKey(partner)) return Adopt(plan, key);
            var side = plan.SideWith(key, partner, _area?.MaxColumns ?? 1);
            if (side.Kind != FrameChangeKind.Added) return Adopt(plan, key);
            keep.Add(partner);
            return side.Plan;
        }
        var change = plan.ToggleColumn(key, _area?.MaxColumns ?? 1);
        if (change.Kind == FrameChangeKind.Refused) return Adopt(plan, key);
        raiseColumns = e.Raise;
        return change.Plan;
    }

    /// <summary>Fokus wie in FramePlan.Placements: mit Spalten die vordere Spalte bzw. die letzte, sonst die vordere.</summary>
    private static CockpitKey? FocusOf(FramePlan plan) => plan.Columns.Count > 0
        ? (plan.Front is { } f && plan.Columns.Contains(f) ? f : plan.Columns[^1])
        : plan.Front;

    /// <summary>Fenster, Kennung und seen aus der Lesung; die Fenster der Cockpits in <paramref name="keep"/> bleiben.</summary>
    private void ObserveLocked(IReadOnlyList<CockpitStatus> cockpits, IReadOnlySet<CockpitKey>? keep)
    {
        List<KeyValuePair<CockpitKey, long>> kept = keep is { Count: > 0 }
            ? _windows.Where(w => keep.Contains(w.Key)).ToList()
            : [];
        _windows.Clear();
        foreach (var (key, hwnd) in kept) _windows[key] = hwnd;
        foreach (var c in cockpits)
        {
            if (c is not { Kind: CockpitStatusKinds.Session }) continue;
            var key = KeyOf(c);
            _windows[key] = c.Hwnd;
            _seen[key] = c.Seen;
            if (string.IsNullOrWhiteSpace(c.SessionId)) _ids.Remove(key);
            else _ids[key] = c.SessionId;
        }
    }

    /// <summary>Neuen Plan übernehmen; liegt danach ohne Nebeneinander keins vorn (das vordere ging weg, oder nach einem Neustart
    /// der Zentrale aufgenommen), wird das zuletzt aktive gerahmte vorn.</summary>
    private void SetPlan(FramePlan plan)
    {
        if (plan.Front is null && plan.Columns.Count == 0 && plan.Framed.Count > 0)
            plan = plan with { Front = LastActive(plan.Framed) };
        if (ReferenceEquals(plan, _plan) || Same(plan, _plan)) return;
        _plan = plan;
        _version++;
    }

    /// <summary>Das gerahmte Cockpit mit dem jüngsten seen; ohne seen das zuletzt aufgenommene.</summary>
    private CockpitKey LastActive(IReadOnlyList<CockpitKey> framed)
    {
        CockpitKey? last = null;
        DateTimeOffset? lastSeen = null;
        foreach (var key in framed)
        {
            if (_seen.TryGetValue(key, out var seen) && seen is { } s && (lastSeen is null || s > lastSeen))
                (last, lastSeen) = (key, s);
        }
        return last ?? framed[^1];
    }

    private static bool Same(FramePlan a, FramePlan b) =>
        a.Front == b.Front && a.Framed.SequenceEqual(b.Framed) && a.Columns.SequenceEqual(b.Columns);

    private bool ColumnsChanged(FramePlan before) => !before.Columns.SequenceEqual(_plan.Columns);

    /// <summary>Rest der Frist nach dem letzten eigenen Frame bzw. einer Zusage (Wettlauf 1); null = keine Frist mehr.</summary>
    private TimeSpan? GraceLeft(CockpitKey key, TimeSpan now)
    {
        TimeSpan? left = null;
        if (_placed.TryGetValue(key, out var placed) && now - placed.At < SentGrace)
            left = SentGrace - (now - placed.At);
        if (_promised.TryGetValue(key, out var promised) && now - promised < SentGrace
            && (left is null || SentGrace - (now - promised) > left))
            left = SentGrace - (now - promised);
        return left;
    }

    private FrameSend? SendOf(CockpitKey key)
    {
        if (!_windows.TryGetValue(key, out var hwnd) || hwnd == 0) return null;
        var rect = _area is { } area
            ? _plan.Placements(area.Rect).FirstOrDefault(p => p.Key == key).Rect
            : default;
        return new FrameSend(key, hwnd, rect);
    }

    /// <summary>Befehle in Sendefolge (Kopf, „Befehle“ und „Heben“): jedes geänderte Rechteck; mit <paramref name="raiseFront"/>
    /// dazu und hebend, was danach vorn liegt – alle Spalten bzw. ohne Nebeneinander das vordere Cockpit.</summary>
    private List<FrameSend> SendsFor(FramePlan plan, bool raiseFront)
    {
        var list = new List<FrameSend>();
        if (_area is not { Ok: true } area) return list;
        var hasColumns = plan.Columns.Count > 0;
        var focus = FocusOf(plan);
        foreach (var p in plan.Placements(area.Rect))
        {
            if (!_windows.TryGetValue(p.Key, out var hwnd) || hwnd == 0) continue;
            var raise = raiseFront && (hasColumns ? p.IsColumn : p.Key == focus);
            var changed = !_placed.TryGetValue(p.Key, out var was) || was.Rect != p.Rect;
            if (changed || raise) list.Add(new FrameSend(p.Key, hwnd, p.Rect, raise));
        }
        var now = _now();
        foreach (var send in list) _promised[send.Key] = now;   // Wettlauf 1: bis Sent bzw. SentGrace
        return list;
    }
}
