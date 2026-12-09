// CentralSessionActions.cs – Ablauf von „⧉ Cockpit nach vorn“ und „▶ Fortsetzen“ der Zentrale: erst das Loslassen der
//                            Eingabetaste, dann der Abgleich „doppelt offen“, dann nach vorn holen oder starten
// Stand: 2026-12-04
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Central;

/// <summary>Ergebnis eines Ablaufs (Kopf).</summary>
public enum CentralActionOutcome
{
    /// <summary>Das Cockpit ist nach vorn geholt.</summary>
    BroughtToFront,

    /// <summary>Das Cockpit kam nicht nach vorn (Fenster weg, hängt).</summary>
    FrontFailed,

    /// <summary>Kein passendes Cockpit in den Statusdateien.</summary>
    NotFound,

    /// <summary>Die Sitzung ist außerhalb des Cockpits offen; nichts gestartet.</summary>
    Elsewhere,

    /// <summary>Die Sitzung läuft im Hintergrund; nichts gestartet („⇢ Anhängen“).</summary>
    InBackground,

    /// <summary>Verwaiste Hintergrund-Sitzung, die sich nicht mehr öffnen lässt; nichts gestartet.</summary>
    Gone,

    /// <summary>Ein neues Cockpit wurde gestartet.</summary>
    Started,

    /// <summary>Kein Start (Claude fehlt, Ordner fehlt, Start gescheitert; der Start-Schritt meldet selbst).</summary>
    NotStarted,

    /// <summary>Rahmen: abgelehnt (Rechteck ungültig, Nebeneinander voll); nichts bewegt, der Hinweis ist gemeldet.</summary>
    FrameRefused,

    /// <summary>Rahmen: Cockpits gelegt bzw. gelöst, nichts nach vorn geholt.</summary>
    Arranged,

    /// <summary>Rahmen: nichts zu tun (etwa „Nebeneinander beenden“ ohne Nebeneinander); nichts bewegt, kein Neulesen.</summary>
    NothingToDo,

    /// <summary>„Nebeneinander mit“, obwohl schon ein Nebeneinander besteht: nichts bewegt, kein Hinweis.</summary>
    SideExists,
}

/// <summary>Die Schritte der Abläufe (Kopf). <paramref name="FreshAgents"/>, <paramref name="Start"/>,
/// <paramref name="CloseEnded"/> und <paramref name="LastGoodAgents"/> braucht <see cref="CentralSessionActions.ResumeAsync"/>;
/// <paramref name="Start"/> und <paramref name="CloseEnded"/> auch <see cref="CentralSessionActions.AttachAsync"/>.
/// <paramref name="FreshAgents"/> liefert ok mit Liste, failed oder off; <paramref name="LastGoodAgents"/> die letzte
/// gelungene Liste mit Alter oder null.</summary>
public sealed record CentralActionSteps(
    Func<CancellationToken, Task> WaitForEnterRelease,
    Func<CancellationToken, Task<IReadOnlyList<CockpitStatus>>> ReadCockpits,
    Func<CancellationToken, Task<CentralAgentsResult>> FreshAgents,
    Func<long, int, CancellationToken, Task<bool>> BringToFront,
    Func<CancellationToken, Task<bool>> Start,
    Func<long, int, CancellationToken, Task>? CloseEnded = null,
    Func<CentralAgentsList?>? LastGoodAgents = null,
    Func<CancellationToken, Task>? WaitForCtrlRelease = null,
    Func<FrameSend, CancellationToken, Task<bool>>? Frame = null,
    Func<long, int, CancellationToken, Task<bool>>? Release = null,
    Func<PixelRect, CancellationToken, Task<int?>>? StartFramed = null,
    Func<bool>? BeginStart = null,
    Action? EndStart = null,
    Func<long, bool>? IsMinimized = null,
    Action<string, string, string?>? Notice = null,
    Func<CancellationToken, Task>? WaitForSpaceRelease = null,
    Func<int, long, bool>? IsAlive = null);

public static partial class CentralSessionActions
{
    /// <summary>„⧉ Cockpit nach vorn“ für die Zeile <paramref name="sessionId"/> bzw. <paramref name="pid"/> (genau eins). Mit
    /// <paramref name="frames"/> (Rahmen der Zentrale, Kopf „Rahmen“) erst in den Rahmen, dann nach vorn.</summary>
    public static async Task<CentralActionOutcome> FrontAsync(string? sessionId, int? pid, IReadOnlyList<ClaudeAgentEntry>? agents,
        CentralActionSteps steps, CancellationToken ct, CentralFrameBook? frames = null)
    {
        ArgumentNullException.ThrowIfNull(steps);
        if (string.IsNullOrEmpty(sessionId) == pid is null || pid is <= 0)
            throw new ArgumentException("Genau eins von sessionId und pid (≥ 1).");
        ct.ThrowIfCancellationRequested();

        await WaitKeys(steps, frames is not null, ct).ConfigureAwait(false);
        var cockpits = await steps.ReadCockpits(ct).ConfigureAwait(false);
        long? hwnd;
        int target;
        if (pid is { } number)
        {
            var cockpit = SessionCockpit(cockpits, number);
            if (cockpit is null) return CentralActionOutcome.NotFound;
            (hwnd, target) = (cockpit.Hwnd, cockpit.Pid);
        }
        else
        {
            var open = CentralSessions.CheckOpen(sessionId!, cockpits, agents);
            if (open is not { Kind: OpenKind.InCockpit, Pid: { } p }) return CentralActionOutcome.NotFound;
            (hwnd, target) = (open.Hwnd, p);
        }
        if (frames is not null && steps.Frame is not null && SessionCockpit(cockpits, target) is { } framedTarget)
            return await FrameAndFront(frames, cockpits, framedTarget, steps, ct).ConfigureAwait(false);
        return await Front(steps, hwnd, target, ct).ConfigureAwait(false);
    }

    /// <summary>„▶ Fortsetzen“ der Sitzung <paramref name="sessionId"/> (Kopf). Mit <paramref name="frames"/>: ein offenes Cockpit
    /// erst in den Rahmen, ein Start mit dem Rechteck des Rahmens.</summary>
    public static async Task<CentralActionOutcome> ResumeAsync(string sessionId, CentralActionSteps steps, CancellationToken ct,
        CentralFrameBook? frames = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(steps);
        ct.ThrowIfCancellationRequested();

        steps = WithoutFrameScope(steps);   // kein Ablauf des Rahmens
        await WaitKeys(steps, frames is not null, ct).ConfigureAwait(false);
        return await ResumeCore(sessionId, steps, frames, column: false, raise: false, ct).ConfigureAwait(false);
    }

    /// <summary>Nach dem Loslassen der Eingabetaste: „Fortsetzen“ bzw. (<paramref name="column"/>) „ruhende Sitzung ins
    /// Nebeneinander“ (Kopf, Abläufe).</summary>
    private static async Task<CentralActionOutcome> ResumeCore(string sessionId, CentralActionSteps steps, CentralFrameBook? frames,
        bool column, bool raise, CancellationToken ct)
    {
        var fresh = await steps.FreshAgents(ct).ConfigureAwait(false);
        var agents = AgentsForCheck(fresh, fresh.State == CentralAgentsStates.Failed ? steps.LastGoodAgents?.Invoke() : null);
        var cockpits = await steps.ReadCockpits(ct).ConfigureAwait(false);
        var open = CentralSessions.CheckOpen(sessionId, cockpits, agents);
        switch (open.Kind)
        {
            case OpenKind.InCockpit when open.Pid is { } pid:
                // Die frische Abfrage kann bis 5 s dauern; ein zweiter, gehaltener Druck ginge sonst an Claude.
                await WaitKeys(steps, frames is not null, ct).ConfigureAwait(false);
                if (frames is null || steps.Frame is null || SessionCockpit(cockpits, pid) is not { } cockpit)
                    return await Front(steps, open.Hwnd, pid, ct).ConfigureAwait(false);
                frames.Observe(cockpits);
                return column
                    ? await ToggleRunning(frames, cockpit, raise, steps, ct).ConfigureAwait(false)
                    : await FrameAndFront(frames, cockpits, cockpit, steps, ct).ConfigureAwait(false);
            case OpenKind.InCockpit:
                return CentralActionOutcome.NotFound;   // ohne Prozessnummer kein Ziel (kommt bei CheckOpen nicht vor)
            case OpenKind.Elsewhere:
                if (column) Hint(steps, "info", HostTexts.CentralSideTerminal);
                return CentralActionOutcome.Elsewhere;
            case OpenKind.BackgroundRunning:
                if (column) Hint(steps, "info", HostTexts.CentralSideBackground);
                return CentralActionOutcome.InBackground;
            case OpenKind.Gone:
                if (column) Hint(steps, "info", HostTexts.CentralSessionGone);
                return CentralActionOutcome.Gone;
        }
        if (column)
        {
            if (frames!.StartRect(FrameStartRole.Column) is not { } slot)
            {
                SideFull(steps, frames.Area?.MaxColumns ?? 1);
                return CentralActionOutcome.FrameRefused;
            }
            if (steps.StartFramed is not { } startColumn || steps.BeginStart?.Invoke() == false) return CentralActionOutcome.NotStarted;
            int? startedPid;
            try
            {
                startedPid = await startColumn(slot, ct).ConfigureAwait(false);
            }
            finally
            {
                steps.EndStart?.Invoke();
            }
            if (startedPid is not { } columnPid) return CentralActionOutcome.NotStarted;
            await SendAll(frames, frames.Expect(columnPid, FrameStartRole.Column, slot, raise).Sends, steps, keepMinimized: null, ct).ConfigureAwait(false);
        }
        else if (frames is not null && steps.StartFramed is { } startFramed && frames.StartRect(FrameStartRole.Front) is { } rect)
        {
            if (await startFramed(rect, ct).ConfigureAwait(false) is not { } frontPid) return CentralActionOutcome.NotStarted;
            await SendAll(frames, frames.Expect(frontPid, FrameStartRole.Front, rect, raise: false).Sends, steps, keepMinimized: null, ct).ConfigureAwait(false);
        }
        else if (!await steps.Start(ct).ConfigureAwait(false))
        {
            return CentralActionOutcome.NotStarted;
        }
        else
        {
            StartedOutside(frames, steps);
        }
        if (steps.CloseEnded is { } close)
            foreach (var ended in EndedCockpitsOf(sessionId, cockpits))
                await close(ended.Hwnd, ended.Pid, ct).ConfigureAwait(false);
        return CentralActionOutcome.Started;
    }

    private static CockpitStatus? SessionCockpit(IReadOnlyList<CockpitStatus> cockpits, int pid) =>
        cockpits.FirstOrDefault(c => c is { Kind: CockpitStatusKinds.Session } && c.Pid == pid);

    /// <summary>Cockpit einer Zeile: mit <paramref name="pid"/> das der Art session mit dieser Nummer, mit
    /// <paramref name="sessionId"/> das lebende nach CheckOpen; sonst null.</summary>
    private static CockpitStatus? Target(string? sessionId, int? pid, IReadOnlyList<CockpitStatus> cockpits,
        IReadOnlyList<ClaudeAgentEntry>? agents)
    {
        if (pid is { } number) return SessionCockpit(cockpits, number);
        if (string.IsNullOrEmpty(sessionId)) return null;
        return CentralSessions.CheckOpen(sessionId, cockpits, agents) is { Kind: OpenKind.InCockpit, Pid: { } p }
            ? SessionCockpit(cockpits, p)
            : null;
    }

    private static CockpitKey KeyOf(CockpitStatus c) => new(c.Pid, c.Started);

    /// <summary>„Anhängen“ an die Hintergrund-Sitzung <paramref name="backgroundId"/> (Kopf): hängt schon ein lebendes Cockpit
    /// daran, kommt es nach vorn; sonst startet <see cref="CentralActionSteps.Start"/> ein neues, und erst nach einem gelungenen
    /// Start bekommt jedes beendete, das daran hing, <see cref="CentralActionSteps.CloseEnded"/>. <see cref="CentralActionSteps.FreshAgents"/>
    /// und <see cref="CentralActionSteps.LastGoodAgents"/> bleiben unbenutzt.</summary>
    public static async Task<CentralActionOutcome> AttachAsync(string backgroundId, CentralActionSteps steps, CancellationToken ct,
        CentralFrameBook? frames = null)
    {
        if (!HookOrigin.IsValidJobId(backgroundId))
            throw new ArgumentException("Keine gültige Kurzkennung einer Hintergrund-Sitzung.", nameof(backgroundId));
        ArgumentNullException.ThrowIfNull(steps);
        ct.ThrowIfCancellationRequested();

        steps = WithoutFrameScope(steps);   // kein Ablauf des Rahmens
        await WaitKeys(steps, frames is not null, ct).ConfigureAwait(false);
        var cockpits = await steps.ReadCockpits(ct).ConfigureAwait(false);
        if (CentralSessions.AttachedCockpit(backgroundId, cockpits) is { } attached)
        {
            if (frames is not null && steps.Frame is not null && SessionCockpit(cockpits, attached.Pid) is { } framedTarget)
                return await FrameAndFront(frames, cockpits, framedTarget, steps, ct).ConfigureAwait(false);
            return await Front(steps, attached.Hwnd, attached.Pid, ct).ConfigureAwait(false);
        }
        // mit gültigem Rahmen startet „Anhängen“ im Rahmen und das neue Cockpit wird vorn.
        if (frames is not null && steps.StartFramed is { } startFramed && frames.StartRect(FrameStartRole.Front) is { } rect)
        {
            if (await startFramed(rect, ct).ConfigureAwait(false) is not { } startedPid) return CentralActionOutcome.NotStarted;
            await SendAll(frames, frames.Expect(startedPid, FrameStartRole.Front, rect, raise: false).Sends, steps, keepMinimized: null, ct).ConfigureAwait(false);
        }
        else if (!await steps.Start(ct).ConfigureAwait(false))
        {
            return CentralActionOutcome.NotStarted;
        }
        else
        {
            StartedOutside(frames, steps);
        }
        // wie „Fortsetzen“ erst nach einem gelungenen Start close an jedes
        // beendete Cockpit derselben Hintergrund-Sitzung; scheitert der Start, bleibt seine Ende-Anzeige stehen.
        if (steps.CloseEnded is { } close)
            foreach (var ended in EndedAttachedCockpitsOf(backgroundId, cockpits))
                await close(ended.Hwnd, ended.Pid, ct).ConfigureAwait(false);
        return CentralActionOutcome.Started;
    }

    /// <summary>Beendete Cockpits der Art session mit einem Fenster, die an der Hintergrund-Sitzung
    /// <paramref name="backgroundId"/> hingen.</summary>
    public static IReadOnlyList<CockpitStatus> EndedAttachedCockpitsOf(string backgroundId, IReadOnlyList<CockpitStatus> cockpits)
    {
        ArgumentNullException.ThrowIfNull(cockpits);
        if (!HookOrigin.IsValidJobId(backgroundId)) return [];
        return cockpits.Where(c => c is { Kind: CockpitStatusKinds.Session, State: CockpitStates.Ended } && c.Hwnd != 0
                                   && HookOrigin.IsValidJobId(c.AttachedTo)
                                   && string.Equals(c.AttachedTo, backgroundId, StringComparison.OrdinalIgnoreCase))
                       .ToList();
    }

    /// <summary>Höchstes Alter der letzten gelungenen Liste, mit der „Fortsetzen“ nach einer gescheiterten frischen Abfrage
    /// abgleicht.</summary>
    public static readonly TimeSpan MaxLastListAge = TimeSpan.FromMinutes(5);

    /// <summary>Liste für den Abgleich „doppelt offen“: ok → die frische; failed → <paramref name="lastGood"/>,
    /// wenn sie höchstens <see cref="MaxLastListAge"/> alt ist (ein negatives Alter zählt nicht); sonst null (nur Cockpits).</summary>
    public static IReadOnlyList<ClaudeAgentEntry>? AgentsForCheck(CentralAgentsResult fresh, CentralAgentsList? lastGood)
    {
        ArgumentNullException.ThrowIfNull(fresh);
        if (fresh.State == CentralAgentsStates.Ok) return fresh.Agents;
        if (fresh.State == CentralAgentsStates.Failed && lastGood is { } last
            && last.Age >= TimeSpan.Zero && last.Age <= MaxLastListAge)
            return last.Agents;
        return null;
    }

    /// <summary>Sitzung (GUID) im Ordner <paramref name="cwd"/> in <paramref name="agents"/> (Kopf): zuerst eine offene, je nach dem jüngsten startedAt; nie eine verwaiste (Gone); nie eine Kennung, für die <paramref name="skip"/>
    /// true liefert; keine → null.</summary>
    public static string? LatestInAgents(IReadOnlyList<ClaudeAgentEntry> agents, string? cwd, Func<string, bool>? skip = null)
    {
        ArgumentNullException.ThrowIfNull(agents);
        if (CentralSessionBook.NormalizeFolder(cwd) is not { } folder) return null;
        return agents.Where(a => a is { Gone: false } && HandoffArguments.IsSessionId(a.SessionId) && skip?.Invoke(a.SessionId!) != true
                                 && string.Equals(CentralSessionBook.NormalizeFolder(a.Cwd), folder, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(a => CentralSessions.IsOpenEntry(a) ? 0 : 1)
                     .ThenByDescending(a => a.StartedAt ?? DateTimeOffset.MinValue)
                     .FirstOrDefault()?.SessionId;
    }

    /// <summary>Beendete Cockpits der Art session mit dieser Kennung (Groß/Klein egal) und einem Fenster.</summary>
    public static IReadOnlyList<CockpitStatus> EndedCockpitsOf(string sessionId, IReadOnlyList<CockpitStatus> cockpits)
    {
        ArgumentNullException.ThrowIfNull(cockpits);
        return cockpits.Where(c => c is { Kind: CockpitStatusKinds.Session, State: CockpitStates.Ended } && c.Hwnd != 0
                                   && string.Equals(c.SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
                       .ToList();
    }

    /// <summary>Hinweis an die Seite nach „Im Gespräch fortsetzen“ im Bereich „Aufgaben“: derselbe Ablauf
    /// wie „Fortsetzen“ (<see cref="ResumeAsync"/>), nur mit dem Satz für ein Gespräch, wenn es woanders offen ist. Elsewhere → info <see cref="HostTexts.CentralTaskElsewhere"/>; InBackground → info
    /// <see cref="HostTexts.CentralSessionInBackground"/>; Gone → info
    /// <see cref="HostTexts.CentralSessionGone"/>; jeder andere
    /// Ausgang → null (Started und NotStarted meldet der Start selbst, nach vorn geholt braucht keinen Hinweis, FrameRefused
    /// hat ihn schon aus dem Ablauf).</summary>
    public static (string Level, string Text)? ContinueRunHint(CentralActionOutcome outcome) => outcome switch
    {
        CentralActionOutcome.Elsewhere => ("info", HostTexts.CentralTaskElsewhere),
        CentralActionOutcome.InBackground => ("info", HostTexts.CentralSessionInBackground),
        CentralActionOutcome.Gone => ("info", HostTexts.CentralSessionGone),
        _ => null,
    };

    private static async Task<CentralActionOutcome> Front(CentralActionSteps steps, long? hwnd, int pid, CancellationToken ct)
    {
        if (hwnd is not { } window || window == 0) return CentralActionOutcome.NotFound;
        return await steps.BringToFront(window, pid, ct).ConfigureAwait(false)
            ? CentralActionOutcome.BroughtToFront
            : CentralActionOutcome.FrontFailed;
    }
}
