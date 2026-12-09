// TaskbarState.cs – setzt Abzeichen (Überlagerung) und Fortschrittsbalken auf dem Symbol eines Fensters in der
//                   Taskleiste (WPF TaskbarItemInfo)
// Zweck: Der Host ruft Apply in jedem Takt für Haupt- und
//        Agentenfenster mit dem Modell aus TaskbarBadge.From und dem Fortschritt aus MainStatus.Progress.
// Stand: 2026-12-01
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shell;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Diagnostics;
using ClaudeCockpit.Core.Notifications;

namespace ClaudeCockpit.App.Platform;

internal sealed class TaskbarState
{
    private readonly FileLog _log;
    private readonly ConditionalWeakTable<Window, Shown> _shown = new();

    public TaskbarState(FileLog log)
    {
        _log = log;
    }

    /// <summary>Setzt Abzeichen und Fortschritt auf dem Symbol von <paramref name="window"/>, wenn sie sich seit dem letzten
    /// Aufruf für dieses Fenster geändert haben. <paramref name="logChanges"/> = Änderungen des Modells protokollieren (nur
    /// für das Hauptfenster setzen).</summary>
    public void Apply(Window window, BadgeModel? badge, int? progress, bool logChanges = false)
    {
        ArgumentNullException.ThrowIfNull(window);
        using var section = UiActivity.Enter(UiSections.TaskbarIcon);
        var info = window.TaskbarItemInfo ??= new TaskbarItemInfo();
        var shown = _shown.GetOrCreateValue(window);
        var fresh = !ReferenceEquals(shown.Info, info);
        shown.Info = info;
        var scale = VisualTreeHelper.GetDpi(window).DpiScaleX;

        var badgeChanged = fresh || badge != shown.Badge;
        if (badgeChanged || (badge is not null && scale != shown.Scale))
        {
            info.Overlay = badge is null ? null : BadgeRenderer.Render(badge, scale);
            if (badgeChanged && logChanges)
                _log.Info(badge is null ? "Abzeichen: aus" : $"Abzeichen: {badge.Color} {badge.Text}".TrimEnd());
            shown.Badge = badge;
            shown.Scale = scale;
        }

        if (fresh || progress != shown.Progress)
        {
            if (progress is int value)
            {
                // Wert vor dem Zustand: Bei None übergeht WPF den Wert, Normal setzt dann Zustand und Wert zusammen.
                info.ProgressValue = Math.Clamp(value, 0, 100) / 100.0;
                info.ProgressState = TaskbarItemProgressState.Normal;
            }
            else
            {
                info.ProgressState = TaskbarItemProgressState.None;
            }
            shown.Progress = progress;
        }
    }

    // Was zuletzt auf einem Fenster gesetzt wurde.
    private sealed class Shown
    {
        public TaskbarItemInfo? Info;
        public BadgeModel? Badge;
        public double Scale;
        public int? Progress;
    }
}
