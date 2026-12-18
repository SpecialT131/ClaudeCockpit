// UpdateView.cs – Ansicht des Update-Stands für die Seite (Nachricht „update“)
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Update;

public sealed record UpdateView(bool Enabled, string? Disabled, string Installed, string Phase, string? Version,
    string Excerpt, bool HasReleasePage, string? Reason, long? LastCheckAt, string? LastCheckOutcome,
    int? LastCheckHttpStatus, bool Checking, bool AutoCheck, bool CanCheckNow,
    IReadOnlyList<UpdateWindowRow> Windows, int BackgroundSessions, int TaskRuns,
    string? LastInstallReason, string? LastInstallVersion, string? LastInstallDetail)
{
    public static UpdateView Build(UpdateSetup setup, UpdateVersion installed, UpdateState state,
        bool checking, bool autoCheck, bool canCheckNow, UpdateDialogFacts? facts = null)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(state);

        var lastAt = state.LastCheck is { } last ? (long?)last.At.ToUnixTimeMilliseconds() : null;
        var lastOutcome = state.LastCheck is { } l ? Camel(l.Outcome.ToString()) : null;
        var lastStatus = state.LastCheck?.HttpStatus;
        IReadOnlyList<UpdateWindowRow> windows = facts?.Windows ?? [];
        var background = facts?.BackgroundSessions ?? 0;
        var taskRuns = facts?.TaskRuns ?? 0;

        if (!setup.Enabled)
        {
            return new UpdateView(false, Camel(setup.Disabled.ToString()), installed.ToString(), "none", null, "", false, null,
                lastAt, lastOutcome, lastStatus, checking, autoCheck, canCheckNow, windows, background, taskRuns, null, null, null);
        }

        var phase = state.Phase;
        string? version = null;
        string? reason = null;
        switch (phase)
        {
            case UpdatePhase.Downloading or UpdatePhase.Ready or UpdatePhase.WaitingIdle or UpdatePhase.Installing:
                version = state.Offer?.Manifest.Version.ToString();
                break;
            case UpdatePhase.Untrusted:
                version = state.Untrusted?.Version.ToString();
                reason = state.Untrusted is { } u ? Camel(u.Reason.ToString()) : null;
                break;
        }

        var excerpt = phase is UpdatePhase.Ready or UpdatePhase.Downloading or UpdatePhase.WaitingIdle or UpdatePhase.Installing ? state.Offer?.Excerpt ?? "" : "";
        var hasPage = phase == UpdatePhase.Ready
            && state.Offer?.ReleasePage is { } page
            && setup.Policy is { } policy && policy.AllowsReleasePage(page);

        string? failReason = null, failVersion = null, failDetail = null;
        if (phase is UpdatePhase.Ready or UpdatePhase.WaitingIdle
            && state.LastInstall is { Outcome: UpdateInstallOutcome.Failed } failed
            && state.Offer is { } offer && failed.Version == offer.Manifest.Version)
        {
            failReason = Camel(failed.Reason.ToString());
            failVersion = failed.Version.ToString();
            failDetail = failed.Detail is { Length: > 0 } d && ClaudeCockpit.Core.Bridge.HostTexts.FolderName(d) is { Length: > 0 } folder ? folder : null;   // nur der Ordnername, nie ein Pfad
        }

        return new UpdateView(true, null, installed.ToString(), Camel(phase.ToString()), version, excerpt, hasPage, reason,
            lastAt, lastOutcome, lastStatus, checking, autoCheck,
            canCheckNow && phase is not (UpdatePhase.WaitingIdle or UpdatePhase.Installing),
            windows, background, taskRuns, failReason, failVersion, failDetail);
    }

    /// <summary>„HttpError“ → „httpError“ (Namen der Aufzählungen sind ASCII).</summary>
    private static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
