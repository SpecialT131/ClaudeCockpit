// CentralFrontWait.cs – Entscheidung der Zentrale beim Nach-vorn-Holen eines Cockpits
// Stand: 2026-12-07
namespace ClaudeCockpit.Core.Central;

/// <summary>Wer das Vordergrundfenster hat, aus Sicht der Zentrale.</summary>
public enum ForegroundHolder
{
    /// <summary>Das Hauptfenster des Ziel-Cockpits.</summary>
    Target,
    /// <summary>Das Hauptfenster der Zentrale.</summary>
    Central,
    /// <summary>Ein anderes Fenster: anderes Programm, anderes Cockpit, ein anderes Fenster des Ziels oder der Zentrale.</summary>
    Other,
    /// <summary>Kein Vordergrundfenster (GetForegroundWindow = 0, etwa während eines Wechsels).</summary>
    None,
}

/// <summary>Ausgang von Weg (a), dem SetForegroundWindow durch die Zentrale.</summary>
public enum CentralFrontForce
{
    /// <summary>SetForegroundWindow angenommen (Rückgabe ≠ 0).</summary>
    Called,
    /// <summary>SetForegroundWindow abgelehnt (Rückgabe 0).</summary>
    Refused,
    /// <summary>Das Fenster gibt es nicht mehr, oder es gehört nicht mehr dem Cockpit.</summary>
    Gone,
    /// <summary>Das Fenster ist ausgeblendet; das Cockpit schließt.</summary>
    Hidden,
}

/// <summary>Ergebnis des Nach-vorn-Holens.</summary>
public enum CentralFrontOutcome
{
    /// <summary>Das Ziel war bei einer Abfrage vorn: über Weg (b) oder schon vorher.</summary>
    ViaMessage,
    /// <summary>Nach Weg (a) war das Ziel in der Nachprüfung vorn.</summary>
    ViaForce,
    /// <summary>Das Ziel war nie vorn, am Ende lag ein anderes Fenster vorn; kein Weg (a).</summary>
    NotForcedOther,
    /// <summary>Das Ziel war nie vorn, am Ende lag kein Fenster vorn; kein Weg (a).</summary>
    NotForcedNone,
    /// <summary>Weg (a) nicht versucht: Das Fenster gehört nicht mehr dem Cockpit.</summary>
    Gone,
    /// <summary>Weg (a) nicht versucht: Das Fenster ist ausgeblendet.</summary>
    Hidden,
    /// <summary>Weg (a): SetForegroundWindow abgelehnt.</summary>
    Refused,
    /// <summary>Weg (a): SetForegroundWindow angenommen, das Ziel aber nach der Nachprüfung nicht vorn.</summary>
    NotAfterForce,
}

/// <summary>Ergebnis mit den Zahlen für die Protokollzeile: <paramref name="Sent"/> = Front ging hinaus,
/// <paramref name="WaitedMs"/> = ms bis zum Treffer bzw. bis zum Ende der Frist, <paramref name="RecheckMs"/> = ms der
/// Nachprüfung nach Weg (a).</summary>
public sealed record CentralFrontResult(CentralFrontOutcome Outcome, bool Sent, int WaitedMs, int RecheckMs = 0)
{
    /// <summary>Das Ziel ist vorn gekommen.</summary>
    public bool Front => Outcome is CentralFrontOutcome.ViaMessage or CentralFrontOutcome.ViaForce;

    /// <summary>Feste Zeile mit Zahlen für das Protokoll, nur bei Fehlschlag; sonst null.</summary>
    public string? FailureText
    {
        get
        {
            if (Front) return null;
            var head = Sent
                ? $"nach vorn nicht gelungen: Ziel in {WaitedMs} ms nicht vorn" // de: Protokoll
                : "nach vorn nicht gelungen: Befehl front nicht gesendet, Ziel nicht vorn"; // de: Protokoll
            return Outcome switch
            {
                CentralFrontOutcome.NotForcedOther => $"{head}, am Ende ein anderes Fenster vorn; Weg (a) nicht versucht (R9-5).", // de: Protokoll
                CentralFrontOutcome.NotForcedNone => $"{head}, am Ende kein Fenster vorn; Weg (a) nicht versucht (R9-5).", // de: Protokoll
                CentralFrontOutcome.Gone => $"{head}; Fenster gehört nicht mehr dem Cockpit, Weg (a) nicht versucht.", // de: Protokoll
                CentralFrontOutcome.Hidden => $"{head}; Fenster ausgeblendet (das Cockpit schließt), Weg (a) nicht versucht.", // de: Protokoll
                CentralFrontOutcome.Refused => $"{head}; Weg (a): SetForegroundWindow abgelehnt.", // de: Protokoll
                _ => $"{head}; Weg (a): SetForegroundWindow angenommen, nach {RecheckMs} ms nicht vorn.", // de: Protokoll
            };
        }
    }
}

/// <summary>Schritte des Nach-vorn-Holens (App: Win32 in CentralChannel; Tests: künstlich). SendFront = Weg (b) senden,
/// Foreground = wer ist vorn, Force = Weg (a) samt Prüfung „gehört dem Cockpit, sichtbar“, NowMs = monotone Uhr in ms,
/// Delay = warten.</summary>
public sealed record CentralFrontSteps(
    Func<bool> SendFront,
    Func<ForegroundHolder> Foreground,
    Func<CentralFrontForce> Force,
    Func<long> NowMs,
    Func<TimeSpan, CancellationToken, Task> Delay);

public static class CentralFrontWait
{
    /// <summary>Frist zwischen Weg (b) und Weg (a).</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(300);

    /// <summary>Takt der Abfrage des Vordergrunds.</summary>
    public static readonly TimeSpan Step = TimeSpan.FromMilliseconds(15);

    /// <summary>Nachprüfung nach Weg (a).</summary>
    public static readonly TimeSpan Recheck = TimeSpan.FromMilliseconds(100);

    /// <summary>Ordnet das Vordergrundfenster <paramref name="front"/> ein: 0 → None, das Hauptfenster des Ziels
    /// <paramref name="target"/> → Target, das Hauptfenster der Zentrale <paramref name="central"/> → Central (nie bei 0),
    /// alles andere → Other.</summary>
    public static ForegroundHolder Classify(long front, long target, long central)
    {
        if (front == 0) return ForegroundHolder.None;
        if (front == target) return ForegroundHolder.Target;
        return central != 0 && front == central ? ForegroundHolder.Central : ForegroundHolder.Other;
    }

    /// <summary>Holt das Ziel nach vorn (Regeln im Dateikopf). Wirft nur OperationCanceledException aus Delay.</summary>
    public static async Task<CentralFrontResult> RunAsync(CentralFrontSteps steps, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var start = steps.NowMs();
        var sent = steps.SendFront();
        var holder = steps.Foreground();
        if (holder == ForegroundHolder.Target) return new(CentralFrontOutcome.ViaMessage, sent, Since(steps, start));
        if (sent)
        {
            var hit = await PollAsync(steps, start, Wait, holder, IsTarget, ct).ConfigureAwait(false);
            holder = hit.Last;
            if (hit.Found) return new(CentralFrontOutcome.ViaMessage, sent, Since(steps, start));
        }
        if (holder == ForegroundHolder.None)
        {
            // während eines Wechsels liefert GetForegroundWindow 0 – weiterfragen, bis jemand vorn ist.
            holder = (await PollAsync(steps, steps.NowMs(), Recheck, holder, h => h != ForegroundHolder.None, ct).ConfigureAwait(false)).Last;
            if (holder == ForegroundHolder.Target) return new(CentralFrontOutcome.ViaMessage, sent, Since(steps, start));
        }
        var waited = Since(steps, start);
        if (holder != ForegroundHolder.Central)
        {
            var outcome = holder == ForegroundHolder.None ? CentralFrontOutcome.NotForcedNone : CentralFrontOutcome.NotForcedOther;
            return new(outcome, sent, waited);
        }
        switch (steps.Force())
        {
            case CentralFrontForce.Gone: return new(CentralFrontOutcome.Gone, sent, waited);
            case CentralFrontForce.Hidden: return new(CentralFrontOutcome.Hidden, sent, waited);
            case CentralFrontForce.Refused: return new(CentralFrontOutcome.Refused, sent, waited);
        }
        var forced = steps.NowMs();
        var check = steps.Foreground() == ForegroundHolder.Target
            ? (Found: true, Last: ForegroundHolder.Target)
            : await PollAsync(steps, forced, Recheck, ForegroundHolder.Central, IsTarget, ct).ConfigureAwait(false);
        return new(check.Found ? CentralFrontOutcome.ViaForce : CentralFrontOutcome.NotAfterForce, sent, waited,
            Since(steps, forced));
    }

    private static bool IsTarget(ForegroundHolder holder) => holder == ForegroundHolder.Target;

    /// <summary>Fragt bis <paramref name="span"/> nach <paramref name="from"/> im Takt <see cref="Step"/> ab (die erste
    /// Abfrage nach dem ersten Warten); Found = eine Abfrage erfüllte <paramref name="stop"/>, Last = die letzte Abfrage (ohne
    /// Abfrage in der Spanne <paramref name="before"/>, die Abfrage davor).</summary>
    private static async Task<(bool Found, ForegroundHolder Last)> PollAsync(CentralFrontSteps steps, long from, TimeSpan span,
        ForegroundHolder before, Func<ForegroundHolder, bool> stop, CancellationToken ct)
    {
        var last = before;
        while (true)
        {
            var left = span.TotalMilliseconds - (steps.NowMs() - from);
            if (left <= 0) return (false, last);
            await steps.Delay(TimeSpan.FromMilliseconds(Math.Min(Step.TotalMilliseconds, left)), ct).ConfigureAwait(false);
            last = steps.Foreground();
            if (stop(last)) return (true, last);
        }
    }

    private static int Since(CentralFrontSteps steps, long from) => (int)Math.Max(0, steps.NowMs() - from);
}
