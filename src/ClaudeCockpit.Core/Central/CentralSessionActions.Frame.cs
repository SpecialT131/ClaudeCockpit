// CentralSessionActions.Frame.cs – Abläufe des Rahmens der Zentrale: Spalten auf- und herausnehmen, „Nebeneinander mit“,
//                                  alle nach vorn, beenden, lösen, in den Rahmen, folgen, abgleichen
// Stand: 2026-11-30
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Central;

public static partial class CentralSessionActions
{
    /// <summary>Strg+Klick (<paramref name="raise"/> = true) bzw. Strg+Leertaste auf eine Zeile: ein
    /// lebendes Cockpit als Spalte auf- oder herausnehmen, eine ruhende Sitzung (mit bekanntem Ordner,
    /// <paramref name="folderKnown"/>) in der nächsten Spalte fortsetzen. Genau eins von <paramref name="sessionId"/> und
    /// <paramref name="pid"/>.</summary>
    public static async Task<CentralActionOutcome> SideToggleAsync(string? sessionId, int? pid, bool raise, bool folderKnown,
        IReadOnlyList<ClaudeAgentEntry>? agents, CentralFrameBook frames, CentralActionSteps steps, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(steps);
        if (string.IsNullOrEmpty(sessionId) == pid is null || pid is <= 0)
            throw new ArgumentException("Genau eins von sessionId und pid (≥ 1).");
        ct.ThrowIfCancellationRequested();

        await WaitKeys(steps, true, ct).ConfigureAwait(false);
        var cockpits = await steps.ReadCockpits(ct).ConfigureAwait(false);
        frames.Observe(cockpits);
        CockpitStatus? cockpit;
        if (pid is { } number)
        {
            cockpit = SessionCockpit(cockpits, number);
            if (cockpit is null) return CentralActionOutcome.NotFound;
        }
        else
        {
            var open = CentralSessions.CheckOpen(sessionId!, cockpits, agents);
            // Gehört die Kennung zu einer Spalte, deren Cockpit beendet ist (die Zeile hat keine pid), nimmt die
            // Geste sie heraus wie eine lebende Spalte – nie ein Fortsetzen (sonst startete Claude ungefragt neu).
            var endedColumn = open.Kind == OpenKind.InCockpit ? null : EndedColumnOf(sessionId!, cockpits, frames);
            switch (open.Kind)
            {
                case OpenKind.InCockpit:
                    cockpit = open.Pid is { } p ? SessionCockpit(cockpits, p) : null;
                    if (cockpit is null) return CentralActionOutcome.NotFound;
                    break;
                case var _ when endedColumn is not null:
                    cockpit = endedColumn;
                    break;
                case OpenKind.Elsewhere:
                    Hint(steps, "info", HostTexts.CentralSideTerminal);
                    return CentralActionOutcome.Elsewhere;
                case OpenKind.BackgroundRunning:
                    Hint(steps, "info", HostTexts.CentralSideBackground);
                    return CentralActionOutcome.InBackground;
                case OpenKind.Gone:
                    Hint(steps, "info", HostTexts.CentralSessionGone);
                    return CentralActionOutcome.Gone;
                default:
                    cockpit = null;
                    break;
            }
        }
        if (cockpit is null && !folderKnown)
        {
            Hint(steps, "info", HostTexts.CentralSideNoFolder);
            return CentralActionOutcome.NotStarted;
        }
        if (frames.Area is not { Ok: true }) return Refuse(steps);
        if (cockpit is null) return await ResumeCore(sessionId!, steps, frames, column: true, raise, ct).ConfigureAwait(false);
        return await ToggleRunning(frames, cockpit, raise, steps, ct).ConfigureAwait(false);
    }

    /// <summary>„Nebeneinander mit“ der Detailseite: diese Sitzung
    /// (<paramref name="sessionId"/> bzw. <paramref name="pid"/>) wird Spalte 1, die gewählte (<paramref name="withSessionId"/>
    /// bzw. <paramref name="withPid"/>, ein lebendes Cockpit mit Ordner) Spalte 2; je genau eins von Kennung und Nummer, nie
    /// dieselbe. Eine ruhende Sitzung (mit bekanntem Ordner, <paramref name="folderKnown"/>) wird in Spalte 1 fortgesetzt. Nichts
    /// hebt, nichts kommt nach vorn.</summary>
    public static async Task<CentralActionOutcome> SideWithAsync(string? sessionId, int? pid, string? withSessionId, int? withPid,
        bool folderKnown, IReadOnlyList<ClaudeAgentEntry>? agents, CentralFrameBook frames, CentralActionSteps steps, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(steps);
        if (string.IsNullOrEmpty(sessionId) == pid is null || pid is <= 0)
            throw new ArgumentException("Genau eins von sessionId und pid (≥ 1).");
        if (string.IsNullOrEmpty(withSessionId) == withPid is null || withPid is <= 0)
            throw new ArgumentException("Genau eins von withSessionId und withPid (≥ 1).");
        if ((pid is not null && pid == withPid) || (sessionId is not null && string.Equals(sessionId, withSessionId, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Diese Sitzung und die gewählte sind dieselbe.");
        ct.ThrowIfCancellationRequested();

        // Besteht schon ein Nebeneinander, bietet die Seite „Zum Nebeneinander hinzufügen“ (central-side-toggle); kommt die
        // Nachricht trotzdem, bewegt sich nichts – ohne Warten und ohne Lesen.
        if (frames.Plan.Columns.Count > 0) return CentralActionOutcome.SideExists;

        await WaitKeys(steps, true, ct).ConfigureAwait(false);
        var cockpits = await steps.ReadCockpits(ct).ConfigureAwait(false);
        frames.Observe(cockpits);

        // Die gewählte: ein lebendes Cockpit (nicht beendet) mit Ordner.
        var (chosen, refused) = ChosenCockpit(withSessionId, withPid, cockpits, agents, steps);
        if (chosen is null) return refused;

        // Diese: ein lebendes Cockpit, sonst eine ruhende Sitzung mit Ordner (wie Strg+Klick).
        CockpitStatus? own = null;
        if (pid is { } number)
        {
            own = SessionCockpit(cockpits, number);
            if (own is null || own.State == CockpitStates.Ended)
            {
                Hint(steps, "warn", HostTexts.CentralFrameNoAnswer);
                return CentralActionOutcome.NotFound;
            }
        }
        else
        {
            var open = CentralSessions.CheckOpen(sessionId!, cockpits, agents);
            switch (open.Kind)
            {
                case OpenKind.InCockpit:
                    own = open.Pid is { } p ? SessionCockpit(cockpits, p) : null;
                    if (own is null) return CentralActionOutcome.NotFound;
                    break;
                case OpenKind.Elsewhere:
                    Hint(steps, "info", HostTexts.CentralSideTerminal);
                    return CentralActionOutcome.Elsewhere;
                case OpenKind.BackgroundRunning:
                    Hint(steps, "info", HostTexts.CentralSideBackground);
                    return CentralActionOutcome.InBackground;
                case OpenKind.Gone:
                    Hint(steps, "info", HostTexts.CentralSessionGone);
                    return CentralActionOutcome.Gone;
            }
        }
        if (own is null && !folderKnown)
        {
            Hint(steps, "info", HostTexts.CentralSideNoFolder);
            return CentralActionOutcome.NotStarted;
        }
        if (own is not null && KeyOf(own) == KeyOf(chosen)) return CentralActionOutcome.NothingToDo;   // dieselbe Zeile: verwerfen
        // Vor claude agents und vor jedem Start: Platz für ein neues Nebeneinander (sonst nichts bewegt, kein Aufruf von Claude).
        if (SideRoom(frames, steps) is { } noRoom) return noRoom;
        if (own is not null) return await PairRunning(frames, own, chosen, steps, ct).ConfigureAwait(false);
        return await ResumeBeside(sessionId!, chosen, steps, frames, ct).ConfigureAwait(false);
    }

    /// <summary>Alle Spalten nach vorn: höchstens eins von
    /// <paramref name="sessionId"/> und <paramref name="pid"/> nennt die Fokusspalte. Ohne Nebeneinander wie ein Klick auf diese
    /// Zeile; ohne Zeile und ohne Nebeneinander nichts.</summary>
    public static async Task<CentralActionOutcome> SideFrontAsync(string? sessionId, int? pid, IReadOnlyList<ClaudeAgentEntry>? agents,
        CentralFrameBook frames, CentralActionSteps steps, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(steps);
        if ((!string.IsNullOrEmpty(sessionId) && pid is not null) || pid is <= 0)
            throw new ArgumentException("Höchstens eins von sessionId und pid (≥ 1).");
        ct.ThrowIfCancellationRequested();

        await WaitKeys(steps, true, ct).ConfigureAwait(false);
        var cockpits = await steps.ReadCockpits(ct).ConfigureAwait(false);
        frames.Observe(cockpits);
        // „Cockpit nach vorn“ der Karte einer beendeten Spalte (Kennung ohne lebendes Cockpit) macht diese zur
        // Fokusspalte – ihr Fenster (Ende-Anzeige) lebt; sonst ginge Fokus und Vordergrund an eine andere Spalte.
        var cockpit = Target(sessionId, pid, cockpits, agents)
                      ?? (string.IsNullOrEmpty(sessionId) ? null : EndedColumnOf(sessionId, cockpits, frames));
        if (frames.Plan.Columns.Count == 0)
        {
            if (cockpit is not null) return await FrameAndFront(frames, cockpits, cockpit, steps, ct).ConfigureAwait(false);
            // ohne Nebeneinander und ohne Zeile gibt es nichts zu tun (kein „kein lebendes Cockpit“, kein Neulesen).
            return string.IsNullOrEmpty(sessionId) && pid is null ? CentralActionOutcome.NothingToDo : CentralActionOutcome.NotFound;
        }
        if (frames.Area is not { Ok: true }) return Refuse(steps);
        var decision = frames.SideFront(cockpit is null ? null : KeyOf(cockpit));
        // „alle nach vorn“ holt auch minimierte Spalten wieder (alle Spalten heben, SendAll).
        await SendAll(frames, decision.Sends, steps, keepMinimized: null, ct).ConfigureAwait(false);
        return decision.Front is { } front
            ? await Front(steps, front.Hwnd, front.Key.Pid, ct).ConfigureAwait(false)
            : CentralActionOutcome.Arranged;
    }

    /// <summary>Nebeneinander beenden: die zuletzt aktive Spalte bleibt vorn, die übrigen liegen dahinter im
    /// ganzen Rahmen; nichts nach vorn, nichts hebt, minimierte bleiben liegen (kein Warten auf Tasten nötig). Ohne
    /// Nebeneinander NothingToDo.</summary>
    public static async Task<CentralActionOutcome> SideEndAsync(CentralFrameBook frames, CentralActionSteps steps, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(steps);
        ct.ThrowIfCancellationRequested();
        var decision = frames.EndSide();
        if (decision.Kind != FrameChangeKind.Ended) return CentralActionOutcome.NothingToDo;
        await SendAll(frames, decision.Sends, steps, keepMinimized: null, ct).ConfigureAwait(false);
        return CentralActionOutcome.Arranged;
    }

    /// <summary>„Lösen“ aus der Zentrale: Release an das Cockpit der Zeile, dann teilen die übrigen Spalten den Rahmen neu. Erreicht der Befehl kein Cockpit: lebt es noch, Hinweis
    /// „warn“ und nichts bewegt sich; lebt es nicht mehr, still aus dem Plan und neu verteilen.</summary>
    public static async Task<CentralActionOutcome> ReleaseAsync(string? sessionId, int? pid, IReadOnlyList<ClaudeAgentEntry>? agents,
        CentralFrameBook frames, CentralActionSteps steps, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(steps);
        if (string.IsNullOrEmpty(sessionId) == pid is null || pid is <= 0)
            throw new ArgumentException("Genau eins von sessionId und pid (≥ 1).");
        ct.ThrowIfCancellationRequested();

        var cockpits = await steps.ReadCockpits(ct).ConfigureAwait(false);
        frames.Observe(cockpits);
        if (Target(sessionId, pid, cockpits, agents) is not { } cockpit)
        {
            Hint(steps, "warn", HostTexts.CentralFrameNoAnswer);
            return CentralActionOutcome.NotFound;
        }
        var released = steps.Release is { } release && await release(cockpit.Hwnd, cockpit.Pid, ct).ConfigureAwait(false);
        // Ohne Prozessabfrage gilt das Cockpit als lebend: dann bewegt sich nichts.
        if (!released && steps.IsAlive?.Invoke(cockpit.Pid, cockpit.Started) != false)
        {
            Hint(steps, "warn", HostTexts.CentralFrameNoAnswer);
            return CentralActionOutcome.NotFound;
        }
        var decision = frames.Release(KeyOf(cockpit));
        await SendAll(frames, decision.Sends, steps, keepMinimized: null, ct).ConfigureAwait(false);
        return released ? CentralActionOutcome.Arranged : CentralActionOutcome.NotFound;
    }

    /// <summary>„In den Rahmen“: vorn im Rahmen, ein
    /// Nebeneinander endet; Frame (hebt) ohne Front. Zuerst das Ziel: erreicht der Befehl es nicht, Hinweis
    /// „warn“, der Plan bleibt, und nichts sonst bewegt sich; sonst danach die übrigen ohne Heben.</summary>
    public static async Task<CentralActionOutcome> ReframeAsync(string? sessionId, int? pid, IReadOnlyList<ClaudeAgentEntry>? agents,
        CentralFrameBook frames, CentralActionSteps steps, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(steps);
        if (string.IsNullOrEmpty(sessionId) == pid is null || pid is <= 0)
            throw new ArgumentException("Genau eins von sessionId und pid (≥ 1).");
        ct.ThrowIfCancellationRequested();

        var cockpits = await steps.ReadCockpits(ct).ConfigureAwait(false);
        frames.Observe(cockpits);
        if (Target(sessionId, pid, cockpits, agents) is not { } cockpit)
        {
            Hint(steps, "warn", HostTexts.CentralFrameNoAnswer);
            return CentralActionOutcome.NotFound;
        }
        if (frames.Area is not { Ok: true } area) return Refuse(steps);
        var key = KeyOf(cockpit);
        // Nach Reframe liegt das Ziel allein vorn im ganzen Rahmen (FramePlan.Reframe): dieses Rechteck geht zuerst hinaus, auch
        // an ein minimiertes Ziel.
        var first = new FrameSend(key, cockpit.Hwnd, area.Rect, Raise: true);
        if (steps.Frame is not { } frame || cockpit.Hwnd == 0 || !await frame(first, ct).ConfigureAwait(false))
        {
            Hint(steps, "warn", HostTexts.CentralFrameNoAnswer);
            return CentralActionOutcome.NotFound;
        }
        var decision = frames.Reframe(key);
        frames.Sent(first);
        // das Rechteck des Ziels gilt so, wie Reframe es unter seinem Lock mit der Fläche von jetzt rechnet; fiel ein
        // Folgen zwischen den ersten Befehl und Reframe, geht der Befehl des Ziels noch einmal (hebend, zuletzt) hinaus.
        var rest = decision.Sends.Where(s => s.Key != key || s.Rect != first.Rect).ToList();
        await SendAll(frames, rest, steps, keepMinimized: null, ct).ConfigureAwait(false);   // das Ziel hebt: auch minimiert
        return CentralActionOutcome.Arranged;
    }

    /// <summary>Folgen: die neue Fläche <paramref name="area"/>; schmaler → Hinweis „info“, Befehle ohne Aktivieren und
    /// ohne Heben, minimierte Cockpits bleiben liegen. Nie nach vorn, nie ein Warten auf Tasten. Dieselbe Fläche legt nur
    /// mit <paramref name="restored"/> (Wiederherstellen der Zentrale) nach, was noch nicht gesendet ist.</summary>
    public static async Task FollowAsync(CentralFrameArea? area, CentralFrameBook frames, CentralActionSteps steps, CancellationToken ct,
        bool restored = false)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(steps);
        var decision = frames.SetArea(area, restored);
        if (decision is { Kind: FrameChangeKind.Shrunk, Column: { } column })
            steps.Notice?.Invoke("info", HostTexts.CentralFrameShrunk(column, decision.LastColumn ?? column), null);   // Folgen: kein scope; alle Spalten dahinter
        await SendAll(frames, decision.Sends, steps, keepMinimized: null, ct).ConfigureAwait(false);
    }

    /// <summary>Abgleich mit den Statusdateien (Plan Schritt 3; CentralFrameBook.Reconcile): Neuverteilen ohne Aktivieren und
    /// ohne Heben, minimierte bleiben liegen; ein Cockpit, das in der Lesung fehlt, nur nach IsAlive = false heraus; mit <paramref name="centralMinimized"/> nur der Plan, keine Befehle. Liefert
    /// die Entscheidung.</summary>
    public static async Task<FrameDecision> ReconcileAsync(IReadOnlyList<CockpitStatus> cockpits, CentralFrameBook frames, CentralActionSteps steps,
        CancellationToken ct, bool centralMinimized = false)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(steps);
        var decision = frames.Reconcile(cockpits, steps.IsAlive ?? ((_, _) => false), send: !centralMinimized);
        // die gewählte eines Starts als Spalte 1 bekommt ihr FrameStay auch minimiert.
        await SendAll(frames, decision.Sends, steps, decision.KeepMinimized, ct).ConfigureAwait(false);
        return decision;
    }

    /// <summary>Befehle einer Entscheidung senden (der Host nach CentralFrameBook.Expect eines eigenen Starts): ohne Aktivieren,
    /// minimierte bleiben liegen. Liefert die Cockpits, die der Befehl nicht erreichte.</summary>
    public static Task<IReadOnlyList<CockpitKey>> SendDecisionAsync(FrameDecision decision, CentralFrameBook frames,
        CentralActionSteps steps, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(decision);
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(steps);
        return SendAll(frames, decision.Sends, steps, decision.KeepMinimized, ct);
    }

    /// <summary>Ein lebendes Cockpit in den Rahmen und nach vorn (Kopf „Rahmen“): gelöst und nicht im Plan → nur nach vorn an
    /// seiner Lage; ohne Rechteck der Seite → nur nach vorn; Rechteck ungültig → Hinweis, nichts bewegt.</summary>
    private static async Task<CentralActionOutcome> FrameAndFront(CentralFrameBook frames, IReadOnlyList<CockpitStatus> cockpits,
        CockpitStatus cockpit, CentralActionSteps steps, CancellationToken ct)
    {
        frames.Observe(cockpits);
        var key = KeyOf(cockpit);
        if (cockpit.Frame == CockpitFrameStates.Detached && !frames.IsFramed(key))
            return await Front(steps, cockpit.Hwnd, cockpit.Pid, ct).ConfigureAwait(false);
        var area = frames.Area;
        if (area is null) return await Front(steps, cockpit.Hwnd, cockpit.Pid, ct).ConfigureAwait(false);
        if (!area.Ok) return Refuse(steps);
        var decision = frames.Front(key);
        // minimiert bekommt nur das Ziel einen Befehl – liegt es in einem Nebeneinander (F1 a: alle Spalten vorn), alle
        // Spalten; das sind genau die hebenden Befehle (SendAll).
        await SendAll(frames, decision.Sends, steps, keepMinimized: null, ct).ConfigureAwait(false);
        return await Front(steps, cockpit.Hwnd, cockpit.Pid, ct).ConfigureAwait(false);
    }

    /// <summary>Spalte auf- oder herausnehmen (Kopf „Rahmen“); voll → Hinweis „info“, nichts bewegt. Mit
    /// <paramref name="raise"/> (Strg+Klick) heben die Spalten und die Fokusspalte kommt nach vorn, sonst (Strg+Leertaste) hebt
    /// nichts.</summary>
    private static async Task<CentralActionOutcome> ToggleRunning(CentralFrameBook frames, CockpitStatus cockpit, bool raise,
        CentralActionSteps steps, CancellationToken ct)
    {
        var key = KeyOf(cockpit);
        var decision = frames.Toggle(key, raise);
        if (decision.Kind == FrameChangeKind.Refused)
        {
            SideFull(steps, decision.Column ?? 1);
            return CentralActionOutcome.FrameRefused;
        }
        // minimiert bekommen bei Strg+Klick alle Spalten ihr Frame (hebende Befehle, SendAll); bei Strg+Leertaste nur
        // das Ziel, und nur, wenn es danach Spalte bzw. vorn ist.
        var plan = frames.Plan;
        IReadOnlySet<CockpitKey>? keep = plan.Columns.Contains(key) || plan.Front == key ? new HashSet<CockpitKey> { key } : null;
        await SendAll(frames, decision.Sends, steps, keep, ct).ConfigureAwait(false);
        return raise && decision.Front is { } front
            ? await Front(steps, front.Hwnd, front.Key.Pid, ct).ConfigureAwait(false)
            : CentralActionOutcome.Arranged;
    }

    /// <summary>Die gewählte Zeile von „Nebeneinander mit“: mit Nummer das Cockpit der Art session, mit Kennung das lebende
    /// nach CheckOpen; weg oder beendet → CentralFrameNoAnswer („warn“, NotFound), in einem anderen Programm bzw. im Hintergrund
    /// → die Hinweise von Strg+Klick, ohne Ordner → CentralSideNoFolder (FrameRefused). Ohne Cockpit kommt der Ausgang mit.</summary>
    private static (CockpitStatus? Cockpit, CentralActionOutcome Outcome) ChosenCockpit(string? sessionId, int? pid,
        IReadOnlyList<CockpitStatus> cockpits, IReadOnlyList<ClaudeAgentEntry>? agents, CentralActionSteps steps)
    {
        CockpitStatus? cockpit = null;
        if (pid is { } number)
        {
            cockpit = SessionCockpit(cockpits, number);
        }
        else
        {
            var open = CentralSessions.CheckOpen(sessionId!, cockpits, agents);
            switch (open.Kind)
            {
                case OpenKind.InCockpit when open.Pid is { } p:
                    cockpit = SessionCockpit(cockpits, p);
                    break;
                case OpenKind.Elsewhere:
                    Hint(steps, "info", HostTexts.CentralSideTerminal);
                    return (null, CentralActionOutcome.Elsewhere);
                case OpenKind.BackgroundRunning:
                    Hint(steps, "info", HostTexts.CentralSideBackground);
                    return (null, CentralActionOutcome.InBackground);
                case OpenKind.Gone:
                    Hint(steps, "info", HostTexts.CentralSessionGone);
                    return (null, CentralActionOutcome.Gone);
            }
        }
        if (cockpit is null || cockpit.State == CockpitStates.Ended)
        {
            Hint(steps, "warn", HostTexts.CentralFrameNoAnswer);
            return (null, CentralActionOutcome.NotFound);
        }
        if (UrlPolicy.CheckLocalPath(cockpit.Cwd) is null)
        {
            Hint(steps, "info", HostTexts.CentralSideNoFolder);
            return (null, CentralActionOutcome.FrameRefused);
        }
        return (cockpit, CentralActionOutcome.Arranged);
    }

    /// <summary>Platz für ein neues Nebeneinander: schon eins → SideExists (ohne Hinweis); Fläche fehlt oder ungültig →
    /// CentralFrameRefused; passt keine zweite Spalte → CentralSideTooNarrow; sonst null.</summary>
    private static CentralActionOutcome? SideRoom(CentralFrameBook frames, CentralActionSteps steps)
    {
        if (frames.Plan.Columns.Count > 0) return CentralActionOutcome.SideExists;
        if (frames.Area is not { Ok: true } area) return Refuse(steps);
        if (area.MaxColumns >= 2) return null;
        SideFull(steps, area.MaxColumns);
        return CentralActionOutcome.FrameRefused;
    }

    /// <summary>Zwei lebende Cockpits nebeneinander: FrameStay an beide und an jedes, dessen
    /// Rechteck sich ändert; kein Heben, kein Front.</summary>
    private static async Task<CentralActionOutcome> PairRunning(CentralFrameBook frames, CockpitStatus own, CockpitStatus chosen,
        CentralActionSteps steps, CancellationToken ct)
    {
        var decision = frames.SideWith(KeyOf(own), KeyOf(chosen));
        if (decision.Kind == FrameChangeKind.Refused)
        {
            SideFull(steps, decision.Column ?? 1);
            return CentralActionOutcome.FrameRefused;
        }
        if (decision.Kind != FrameChangeKind.Added) return CentralActionOutcome.SideExists;   // inzwischen entstanden (Wettlauf)
        await SendAll(frames, decision.Sends, steps, decision.KeepMinimized, ct).ConfigureAwait(false);
        return CentralActionOutcome.Arranged;
    }

    /// <summary>Ruhende Sitzung in Spalte 1 neben <paramref name="chosen"/> fortsetzen:
    /// frisch claude agents, Statusdateien, CheckOpen – offen → noch einmal alle Tasten,
    /// dann wie zwei lebende –, die gewählte lebt noch, Platz, Startsperre, StartFramed mit dem Rechteck von Spalte 1, EndStart in
    /// jedem Fall, Expect (Spalte 1, Partner die gewählte), nach dem Start CloseEnded an jedes beendete Cockpit der Sitzung. Die
    /// gewählte rückt erst in Spalte 2, wenn sich das neue Cockpit meldet.</summary>
    private static async Task<CentralActionOutcome> ResumeBeside(string sessionId, CockpitStatus chosen, CentralActionSteps steps,
        CentralFrameBook frames, CancellationToken ct)
    {
        var fresh = await steps.FreshAgents(ct).ConfigureAwait(false);
        var agents = AgentsForCheck(fresh, fresh.State == CentralAgentsStates.Failed ? steps.LastGoodAgents?.Invoke() : null);
        var cockpits = await steps.ReadCockpits(ct).ConfigureAwait(false);
        frames.Observe(cockpits);
        var open = CentralSessions.CheckOpen(sessionId, cockpits, agents);
        switch (open.Kind)
        {
            case OpenKind.InCockpit when open.Pid is { } p:
                // Die frische Abfrage kann bis 5 s dauern; ein zweiter, gehaltener Druck ginge sonst an Claude.
                await WaitKeys(steps, true, ct).ConfigureAwait(false);
                if (SessionCockpit(cockpits, p) is not { } own) return CentralActionOutcome.NotFound;
                if (KeyOf(own) == KeyOf(chosen)) return CentralActionOutcome.NothingToDo;
                return await PairRunning(frames, own, chosen, steps, ct).ConfigureAwait(false);
            case OpenKind.InCockpit:
                return CentralActionOutcome.NotFound;   // ohne Prozessnummer kein Ziel (kommt bei CheckOpen nicht vor)
            case OpenKind.Elsewhere:
                Hint(steps, "info", HostTexts.CentralSideTerminal);
                return CentralActionOutcome.Elsewhere;
            case OpenKind.BackgroundRunning:
                Hint(steps, "info", HostTexts.CentralSideBackground);
                return CentralActionOutcome.InBackground;
            case OpenKind.Gone:
                Hint(steps, "info", HostTexts.CentralSessionGone);
                return CentralActionOutcome.Gone;
        }
        // Die gewählte kann während der Abfrage geschlossen worden sein: dann kein Start.
        if (SessionCockpit(cockpits, chosen.Pid) is not { } partner || KeyOf(partner) != KeyOf(chosen) || partner.State == CockpitStates.Ended)
        {
            Hint(steps, "warn", HostTexts.CentralFrameNoAnswer);
            return CentralActionOutcome.NotFound;
        }
        if (SideRoom(frames, steps) is { } noRoom) return noRoom;
        if (frames.StartRect(FrameStartRole.FirstColumn) is not { } slot || steps.StartFramed is not { } start
            || steps.BeginStart?.Invoke() == false)
            return CentralActionOutcome.NotStarted;
        int? startedPid;
        try
        {
            startedPid = await start(slot, ct).ConfigureAwait(false);
        }
        finally
        {
            steps.EndStart?.Invoke();
        }
        if (startedPid is not { } newPid) return CentralActionOutcome.NotStarted;
        var decision = frames.Expect(newPid, FrameStartRole.FirstColumn, slot, raise: false, partner: KeyOf(chosen));
        await SendAll(frames, decision.Sends, steps, decision.KeepMinimized, ct).ConfigureAwait(false);
        if (steps.CloseEnded is { } close)
            foreach (var ended in EndedCockpitsOf(sessionId, cockpits))
                await close(ended.Hwnd, ended.Pid, ct).ConfigureAwait(false);
        return CentralActionOutcome.Started;
    }

    /// <summary>Das beendete Cockpit (Ende-Anzeige) der Art session mit der Kennung <paramref name="sessionId"/> (Groß/Klein egal),
    /// das im Plan eine Spalte ist; sonst null.</summary>
    private static CockpitStatus? EndedColumnOf(string sessionId, IReadOnlyList<CockpitStatus> cockpits, CentralFrameBook frames)
    {
        var columns = frames.Plan.Columns;
        return cockpits.FirstOrDefault(c => c is { Kind: CockpitStatusKinds.Session, State: CockpitStates.Ended }
                                            && string.Equals(c.SessionId, sessionId, StringComparison.OrdinalIgnoreCase)
                                            && columns.Contains(KeyOf(c)));
    }

    /// <summary>Hinweis eines Ablaufs des Rahmens an die Seite, mit <c>scope</c> <see cref="HostMessages.FrameScope"/>. Ohne scope schicken das Folgen (keine Handlung) und – über
    /// <see cref="WithoutFrameScope"/> – „Fortsetzen“ und „Anhängen“.</summary>
    private static void Hint(CentralActionSteps steps, string level, string text) =>
        steps.Notice?.Invoke(level, text, HostMessages.FrameScope);

    /// <summary>Schritte, deren Hinweise keinen scope tragen: für Abläufe,
    /// die der Host nicht als Ablauf des Rahmens führt (ResumeAsync, AttachAsync) – ihr Hinweis gehört zu keiner wartenden
    /// Handlung des Rahmens.</summary>
    private static CentralActionSteps WithoutFrameScope(CentralActionSteps steps) =>
        steps.Notice is { } notice ? steps with { Notice = (level, text, _) => notice(level, text, null) } : steps;

    /// <summary>Nebeneinander voll (CentralSideFull mit der Höchstzahl) bzw. – passt nur eine Spalte – zu schmal; „info“.</summary>
    private static void SideFull(CentralActionSteps steps, int maxColumns) =>
        Hint(steps, "info", maxColumns <= 1 ? HostTexts.CentralSideTooNarrow : HostTexts.CentralSideFull(maxColumns));

    private static void StartedOutside(CentralFrameBook? frames, CentralActionSteps steps)
    {
        if (frames?.Area is { Ok: false }) Hint(steps, "info", HostTexts.CentralFrameStartOutside);
    }

    /// <summary>Rechteck ungültig: Hinweis „warn“, nichts bewegt, nichts nach vorn.</summary>
    private static CentralActionOutcome Refuse(CentralActionSteps steps)
    {
        Hint(steps, "warn", HostTexts.CentralFrameRefused);
        return CentralActionOutcome.FrameRefused;
    }

    /// <summary>Befehle in ihrer Folge senden; jede gelungene Sendung meldet der Stand zurück (Sent). Ein minimiertes Cockpit
    /// bekommt nur einen hebenden Befehl oder einen für ein Cockpit in
    /// <paramref name="keepMinimized"/> (das Ziel von Strg+Leertaste); sonst keinen. Liefert die Cockpits, die der Befehl nicht erreichte.</summary>
    private static async Task<IReadOnlyList<CockpitKey>> SendAll(CentralFrameBook frames, IReadOnlyList<FrameSend> sends,
        CentralActionSteps steps, IReadOnlySet<CockpitKey>? keepMinimized, CancellationToken ct)
    {
        if (steps.Frame is not { } frame || sends.Count == 0) return [];
        var failed = new List<CockpitKey>();
        foreach (var send in sends)
        {
            ct.ThrowIfCancellationRequested();
            if (!send.Raise && keepMinimized?.Contains(send.Key) != true && steps.IsMinimized?.Invoke(send.Hwnd) == true) continue;
            if (await frame(send, ct).ConfigureAwait(false)) frames.Sent(send);
            else failed.Add(send.Key);
        }
        return failed;
    }

    /// <summary>Erst die Eingabetaste, mit <paramref name="all"/> (Rahmen) danach die Leertaste und Strg.</summary>
    private static async Task WaitKeys(CentralActionSteps steps, bool all, CancellationToken ct)
    {
        await steps.WaitForEnterRelease(ct).ConfigureAwait(false);
        if (!all) return;
        if (steps.WaitForSpaceRelease is { } space) await space(ct).ConfigureAwait(false);
        if (steps.WaitForCtrlRelease is { } ctrl) await ctrl(ct).ConfigureAwait(false);
    }
}
