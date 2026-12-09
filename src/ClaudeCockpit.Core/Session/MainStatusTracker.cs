// MainStatusTracker.cs – Zustand der Hauptsitzung (ruht / arbeitet / wartet) und ihr Fortschritt aus den Hooks und
//                        Claudes Statusmeldungen über OSC 7501 (ProgramStatus)
// Zweck: Grundlage für Abzeichen und Fortschritt der Taskleiste
//        und das Arbeitszeichen im Fenstertitel. OSC 7501 schließt die Lücken der
//        Hooks: Nach „Ja“ im Freigabedialog meldet Claude sofort working (die Hooks erst am Ende des Werkzeugs), Esc im
//        Dialog meldet idle.
// Stand: 2026-11-02
using ClaudeCockpit.Core.Agents;

namespace ClaudeCockpit.Core.Session;

/// <summary>Zustand der Hauptsitzung für Abzeichen und Titel: ruht, arbeitet, wartet (Vorrang wartet vor arbeitet).</summary>
public enum MainState { Idle, Working, Waiting }

public sealed record MainStatus(MainState State, int? Progress, bool ProgramStatusActive, bool MainWorking)
{
    /// <summary>Argument <c>working</c> für <c>HostTexts.WindowTitle</c>: Claude
    /// selbst arbeitet nach OSC 7501 (<see cref="MainWorking"/> und <see cref="ProgramStatusActive"/>) – nicht schon, wenn nur
    /// ein Agent läuft, und nicht ohne OSC (dann trägt Claudes eigener Terminaltitel das Zeichen). Ob jemand wartet,
    /// entscheidet <c>WindowTitle</c> über den Zähler. Berechnet, zählt nicht für die Gleichheit des Records.</summary>
    public bool TitleWorking => MainWorking && ProgramStatusActive;
}

/// <summary>Führt die Hooks (über die Argumente von <see cref="Compute"/>) und Claudes Meldungen über OSC 7501 zum Zustand
/// der Hauptsitzung zusammen (Regeln im Kopf der Datei).</summary>
public sealed class MainStatusTracker
{
    private ProgramState? _state;      // letzte Meldung der Wurzel; null = OSC unbekannt
    private int? _progress;
    private DateTimeOffset _at;

    /// <summary>Nimmt eine Meldung auf: null (ungültig) und Meldungen mit <c>id</c> ändern nichts, <c>clear</c> wirkt wie
    /// <see cref="Reset"/>, jede andere wird die letzte Meldung mit der Zeit <paramref name="at"/>.</summary>
    public void OnProgramStatus(ProgramStatus? status, DateTimeOffset at)
    {
        if (status is null || status.HasId) return;
        if (status.State == ProgramState.Clear)
        {
            Reset();
            return;
        }
        _state = status.State;
        _progress = status.Progress;
        _at = at;
    }

    /// <summary>OSC 7501 auf „unbekannt“ (Prozessende, Neustart): Danach gelten die Hooks allein.</summary>
    public void Reset()
    {
        _state = null;
        _progress = null;
        _at = default;
    }

    /// <summary>Zustand aus den Hooks und der letzten Meldung.</summary>
    /// <param name="mainWorking">Die Hooks melden „Hauptsitzung arbeitet“ (<c>AgentTracker.MainWorking</c>).</param>
    /// <param name="attention">Wartende aus <c>AgentTracker.Attention()</c>.</param>
    /// <param name="runningAgents">Zahl der laufenden Agenten (Zustand <c>running</c>).</param>
    public MainStatus Compute(bool mainWorking, AttentionSnapshot attention, int runningAgents)
    {
        ArgumentNullException.ThrowIfNull(attention);
        var agentWaiting = false;
        DateTimeOffset? mainSince = null;
        foreach (var item in attention.Items)
        {
            if (item.AgentId is not null) agentWaiting = true;
            else if (mainSince is null || item.Since > mainSince) mainSince = item.Since;
        }

        bool mainWaiting, mainBusy;
        int? progress = null;
        if (_state is { } state)
        {
            var newerPermission = mainSince > _at;
            mainWaiting = state == ProgramState.Blocked || newerPermission;
            mainBusy = state == ProgramState.Working;
            if (mainBusy && !newerPermission) progress = _progress;
        }
        else
        {
            mainWaiting = mainSince is not null;
            mainBusy = mainWorking;
        }

        var result = agentWaiting || mainWaiting ? MainState.Waiting
                   : mainBusy || runningAgents > 0 ? MainState.Working
                   : MainState.Idle;
        return new MainStatus(result, progress, _state is not null, mainBusy);
    }
}
