// NotificationPolicy.cs – Regeln der Windows-Benachrichtigungen: aus den Ereignissen der Sitzung, der Warteliste und dem
//                         Stand des Cockpits ein Plan aus Toasts, zu entfernenden Toasts, Blinken und Hinweisen
// Stand: 2026-11-07
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.Core.Notifications;

/// <summary>Stand des Cockpits für <see cref="NotificationPolicy"/>.</summary>
/// <param name="Foreground">Haupt- oder Agentenfenster dieses Cockpits ist das Vordergrundfenster.</param>
/// <param name="ToastsAvailable">Windows zeigt Toasts des Cockpits.</param>
/// <param name="Folder">Ordnername (<see cref="HostTexts.FolderName"/>), nicht der Pfad.</param>
/// <param name="Pid">Prozessnummer des Cockpits (&gt; 0) für das launch-Argument.</param>
/// <param name="Config">Einstellungen (<c>notifications.*</c>).</param>
/// <param name="MainWorking">Die Hauptsitzung arbeitet.</param>
public sealed record NotificationContext(bool Foreground, bool ToastsAvailable, string Folder, int Pid, CockpitConfig Config,
                                         bool MainWorking);

/// <summary>Was der Host tun soll (Regeln im Kopf der Datei).</summary>
/// <param name="Show">Toasts in dieser Reihenfolge zeigen.</param>
/// <param name="RemoveTags">Toasts dieser Tags aus der Mitteilungszentrale nehmen (vor <paramref name="Show"/>).</param>
/// <param name="Flash">true = Taskleiste blinken lassen, false = Blinken beenden, null = unverändert.</param>
/// <param name="Banners">Hinweise im Cockpit (<c>banner</c>, Stufe und Text).</param>
public sealed record NotificationPlan(IReadOnlyList<ToastContent> Show, IReadOnlyList<string> RemoveTags, bool? Flash,
                                      IReadOnlyList<(string Level, string Text)> Banners)
{
    /// <summary>Nichts zu tun (gemeinsame Instanz, der Normalfall im Takt).</summary>
    public static NotificationPlan Empty { get; } = new([], [], null, []);

    /// <summary>true, wenn der Plan nichts verlangt.</summary>
    public bool IsEmpty => Show.Count == 0 && RemoveTags.Count == 0 && Flash is null && Banners.Count == 0;
}

/// <summary>Regeln der Windows-Benachrichtigungen (Regeln im Kopf der Datei); eine Instanz je Cockpit.</summary>
public sealed class NotificationPolicy
{
    /// <summary>Stufe der Hinweise im Cockpit.</summary>
    public const string InfoLevel = "info";

    private const string ErrorState = "error";

    private readonly record struct WaitContent(string Title, string? Body);

    private WaitContent? _waitShown;     // Inhalt des gezeigten Toasts wait, null = keiner
    private bool _mainDoneShown;         // ein Toast main-done steht
    private bool _flashing;
    private bool _offBannerShown;
    private bool _mainWorking;

    /// <summary>Plan zu den Ereignissen eines Schubs und der
    /// aktuellen Warteliste; in jedem Takt aufrufen, auch ohne Ereignisse.</summary>
    public NotificationPlan Plan(IReadOnlyList<SessionEvent> events, AttentionSnapshot attention, NotificationContext ctx)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(attention);
        ArgumentNullException.ThrowIfNull(ctx);
        var config = ctx.Config;
        var showAllowed = !ctx.Foreground || !config.NotificationsOnlyWhenUnfocused;

        var waitStarted = false;
        var waitEnded = false;
        var mainWaitStarted = false;
        HashSet<string>? endedRuns = null;
        foreach (var e in events)
        {
            switch (e.Kind)
            {
                case SessionEventKind.WaitStarted:
                    waitStarted = true;
                    mainWaitStarted |= e.AgentId is null;
                    break;
                case SessionEventKind.WaitEnded:
                    waitEnded = true;
                    break;
                case SessionEventKind.RunEnded:
                    (endedRuns ??= new HashSet<string>(StringComparer.Ordinal)).Add(e.RunKey ?? string.Empty);
                    break;
            }
        }

        List<ToastContent>? show = null;
        List<string>? remove = null;
        List<(string, string)>? banners = null;
        bool? flash = null;

        // Toast je Ereignis
        if (showAllowed)
        {
            foreach (var e in events)
            {
                var toast = e.Kind switch
                {
                    SessionEventKind.AgentEnded when e.State == ErrorState && config.NotificationsError =>
                        EventToast(e, ToastTags.For(ToastTags.AgentPrefix, e.AgentId), AgentTarget(e.AgentId), ctx),
                    SessionEventKind.GateDone when config.NotificationsWorkflow && endedRuns?.Contains(e.RunKey ?? string.Empty) != true =>
                        EventToast(e, ToastTags.For(ToastTags.RunPrefix, e.RunKey), RunTarget(e.RunKey), ctx),
                    SessionEventKind.RunEnded when config.NotificationsWorkflow =>
                        EventToast(e, ToastTags.For(ToastTags.RunPrefix, e.RunKey), RunTarget(e.RunKey), ctx),
                    SessionEventKind.MainDone when config.NotificationsDone =>
                        EventToast(e, ToastTags.MainDone, ToastTarget.Main, ctx),
                    SessionEventKind.MainFailed when config.NotificationsError =>
                        EventToast(e, ToastTags.MainDone, ToastTarget.Main, ctx),
                    _ => null,
                };
                if (toast is not null) AddToast(ref show, toast);
            }
        }

        // ein Toast für alle Wartenden
        var items = attention.Items;
        if (items.Count == 0)
        {
            if (_waitShown is not null)
            {
                (remove ??= []).Add(ToastTags.Wait);
                _waitShown = null;
            }
        }
        else if (showAllowed && config.NotificationsPermission && (waitStarted || (waitEnded && _waitShown is not null)))
        {
            var (title, body) = HostTexts.WaitToast(items[^1], items.Count - 1, ctx.Folder);
            if (waitStarted || _waitShown != new WaitContent(title, body))
                AddToast(ref show, new ToastContent(ToastTags.Wait, title, body, ToastLaunch.Build(ctx.Pid, WaitTarget(items[^1])),
                                                    SuppressPopup: !waitStarted));
        }

        // ohne Toasts
        if (show is not null && !ToastsOn(ctx))
        {
            if (TakeOffBanner(ctx) is { } banner) banners = [banner];
            show = null;
        }
        if (show is not null)
        {
            foreach (var t in show)
            {
                if (t.Tag == ToastTags.Wait) _waitShown = new WaitContent(t.Title, t.Body);
                else if (t.Tag == ToastTags.MainDone) _mainDoneShown = true;
            }
        }

        // main-done geht, wenn die Hauptsitzung wartet oder wieder arbeitet
        var workingAgain = ctx.MainWorking && !_mainWorking;
        _mainWorking = ctx.MainWorking;
        if ((mainWaitStarted || workingAgain) && _mainDoneShown && show?.Exists(t => t.Tag == ToastTags.MainDone) != true)
        {
            (remove ??= []).Add(ToastTags.MainDone);
            _mainDoneShown = false;
        }

        // Blinken
        if (waitStarted && items.Count > 0 && !ctx.Foreground && config.NotificationsPermission)
        {
            flash = true;
            _flashing = true;
        }
        else if (_flashing && (items.Count == 0 || ctx.Foreground))
        {
            flash = false;
            _flashing = false;
        }

        if (show is null && remove is null && flash is null && banners is null) return NotificationPlan.Empty;
        return new NotificationPlan(show ?? [], remove ?? [], flash, banners ?? []);
    }

    /// <summary>Das Agentenfenster ging im Hintergrund auf: im Vordergrund ein Hinweis im
    /// Cockpit, sonst der Toast <c>window</c> mit Ziel <c>run:‹runKey›</c> bzw. <c>window</c>.</summary>
    public NotificationPlan WindowReady(int activeAgents, string? runKey, NotificationContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (ctx.Foreground) return new NotificationPlan([], [], null, [(InfoLevel, HostTexts.AgentWindowReadyBanner(activeAgents))]);
        if (!ToastsOn(ctx))
        {
            var ready = (InfoLevel, HostTexts.AgentWindowReadyBanner(activeAgents));
            return TakeOffBanner(ctx) is { } banner ? new NotificationPlan([], [], null, [ready, banner]) : new NotificationPlan([], [], null, [ready]);
        }
        var (title, body) = HostTexts.AgentWindowReadyToast(activeAgents, ctx.Folder);
        var toast = new ToastContent(ToastTags.Window, title, body, ToastLaunch.Build(ctx.Pid, RunTarget(runKey)));
        return new NotificationPlan([toast], [], null, []);
    }

    private static bool ToastsOn(NotificationContext ctx) => ctx.Config.NotificationsWindows && ctx.ToastsAvailable;

    private (string, string)? TakeOffBanner(NotificationContext ctx)
    {
        if (!ctx.Config.NotificationsWindows || _offBannerShown) return null;
        _offBannerShown = true;
        return (InfoLevel, HostTexts.NotificationsOffBanner);
    }

    private static ToastContent EventToast(SessionEvent e, string tag, ToastTarget target, NotificationContext ctx) =>
        new(tag, HostTexts.ToastTitle(e, ctx.Folder), HostTexts.ToastBody(e), ToastLaunch.Build(ctx.Pid, target));

    /// <summary>Hängt <paramref name="toast"/> an; ein früherer mit gleichem Tag fällt weg (nur der letzte gilt).</summary>
    private static void AddToast(ref List<ToastContent>? show, ToastContent toast)
    {
        show ??= new List<ToastContent>(2);
        var i = show.FindIndex(t => t.Tag == toast.Tag);
        if (i >= 0) show.RemoveAt(i);
        show.Add(toast);
    }

    /// <summary>Ziel des gemeinsamen Wartetoasts: nennt er als jüngsten eine Hintergrund-Sitzung, deren Rahmen;
    /// sonst das Hauptfenster.</summary>
    private static ToastTarget WaitTarget(AttentionItem latest) =>
        latest.AgentId is { } id && id.StartsWith(BackgroundSessionDto.AttentionPrefix, StringComparison.Ordinal)
        && ToastTarget.Agent(id) is { IsValid: true } target ? target : ToastTarget.Main;

    private static ToastTarget RunTarget(string? runKey) =>
        runKey is not null && ToastTarget.Run(runKey) is { IsValid: true } target ? target : ToastTarget.Window;

    private static ToastTarget AgentTarget(string? agentId) =>
        agentId is not null && ToastTarget.Agent(agentId) is { IsValid: true } target ? target : ToastTarget.Window;
}
