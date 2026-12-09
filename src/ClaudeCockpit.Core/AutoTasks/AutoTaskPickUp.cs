// AutoTaskPickUp.cs – Wie lange das Fenster „Aufgaben“ auf das Abholen einer Anfrage an den Ausführer wartet
// Stand: 2026-11-17
namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Nächster Schritt beim Warten auf das Abholen einer Anfrage (<see cref="AutoTaskPickUp.Decide"/>).</summary>
public enum PickUpStep
{
    /// <summary>Die Anfrage ist abgeholt: fertig, kein Hinweis.</summary>
    Done,

    /// <summary>Weiter warten und nach <see cref="AutoTaskPickUp.PollInterval"/> erneut prüfen.</summary>
    Wait,

    /// <summary>Kein Ausführer nimmt sie: zurücknehmen, Hinweis „Kein Cockpit führt Aufgaben aus …“.</summary>
    WithdrawNoRunner,

    /// <summary>Ein Ausführer ist da, hat sie aber in <see cref="AutoTaskPickUp.MaxWait"/> nicht abgeholt: zurücknehmen mit
    /// eigenem Hinweis.</summary>
    WithdrawTimeout,
}

/// <summary>Regel für das Warten auf das Abholen einer Anfrage (Regeln im Kopf der Datei).</summary>
public static class AutoTaskPickUp
{
    /// <summary>So lange liegt eine Anfrage mindestens, bevor das Fenster sie zurücknimmt.</summary>
    public static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(10);

    /// <summary>Abstand der Prüfungen nach <see cref="FirstWait"/> (der Takt des Ausführers).</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    /// <summary>Obergrenze, solange ein Ausführer da ist (ab dem Schreiben gezählt).</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(2);

    public static PickUpStep Decide(TimeSpan elapsed, bool stillThere, AutoTaskRunnerState runner, string kind, bool enabledHere)
    {
        ArgumentNullException.ThrowIfNull(kind);
        if (!stillThere) return PickUpStep.Done;
        if (elapsed < FirstWait) return PickUpStep.Wait;
        var takes = runner switch
        {
            AutoTaskRunnerState.Self => AutoTaskRunPolicy.TakesRequest(kind, enabledHere),
            AutoTaskRunnerState.Other => true,
            _ => false,
        };
        if (!takes) return PickUpStep.WithdrawNoRunner;
        return elapsed < MaxWait ? PickUpStep.Wait : PickUpStep.WithdrawTimeout;
    }
}
