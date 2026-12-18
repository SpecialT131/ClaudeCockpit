// UpdateWaitRules.cs – Schritt des Wartenden „Wenn alle fertig sind“
// Zweck: Aus Phase, Haltebesitz, Alter des Prozesses und Zahl der übrigen
//        lebenden Cockpits ergibt sich, was der Wartende in diesem Takt tut. Rein.
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Update;

/// <summary>Was der Wartende im Takt tut.</summary>
public enum UpdateWaitStep { None, Acquire, ResetToReady, Release, Evaluate }

/// <summary>Regeln des Wartenden (im Kopf der Datei).</summary>
public static class UpdateWaitRules
{
    /// <summary>Abstand der Takte.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);

    /// <summary>So jung muss der Prozess sein, damit eine Phase <see cref="UpdatePhase.WaitingIdle"/> ohne weitere Cockpits
    /// als Rest einer früheren Sitzung gilt.</summary>
    public static readonly TimeSpan StartWindow = TimeSpan.FromSeconds(30);

    /// <summary>Nächster Schritt; <paramref name="holding"/> = der Wartende hält seinen Mutex, <paramref name="starting"/> =
    /// der Prozess ist jünger als <see cref="StartWindow"/>, <paramref name="otherLiving"/> = lebende Cockpits außer diesem.</summary>
    public static UpdateWaitStep Next(UpdatePhase phase, bool holding, bool starting, int otherLiving)
    {
        if (phase != UpdatePhase.WaitingIdle) return holding ? UpdateWaitStep.Release : UpdateWaitStep.None;
        if (!holding) return UpdateWaitStep.Acquire;
        return starting && otherLiving == 0 ? UpdateWaitStep.ResetToReady : UpdateWaitStep.Evaluate;
    }

    /// <summary>Gilt die Phase WaitingIdle als Rest einer früheren Sitzung? Nur wenn der Prozess sie in seiner ersten Runde
    /// bereits vorfand und sie seither nicht verlassen wurde; ein Klick aus diesem Prozess (oder später) ist nie Rest.</summary>
    public static bool NextInherited(bool inherited, bool firstRound, UpdatePhase phase) =>
        phase == UpdatePhase.WaitingIdle && (firstRound || inherited);
}
