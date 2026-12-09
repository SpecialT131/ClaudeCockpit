// AgentTracker.Worktrees.cs – Worktree-Branch eines Agenten aus seinem cwd, wenn die .meta.json keinen nennt
// Stand: 2026-10-25
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Git;

namespace ClaudeCockpit.Core.Agents;

public sealed partial class AgentTracker
{
    /// <summary>Laufende (und kürzlich beendete) Lesevorgänge des Rückfalls; nur unter <see cref="_gate"/>.</summary>
    private readonly List<Task> _worktreeReads = [];
    private int _worktreeReadCount;

    /// <summary>WorkTree des Arbeitsordners der Sitzung (Kopf der Datei); angelegt unter <see cref="_gate"/> beim ersten
    /// Lesevorgang, ausgewertet nur im Hintergrund; null-Wert = jetzt nicht bestimmbar (neuer Versuch nach
    /// <see cref="RetryingLookup.RetryInterval"/>).</summary>
    private RetryingLookup? _sessionWorkTree;

    /// <summary>Zahl der gestarteten Lesevorgänge des Worktree-Rückfalls.</summary>
    internal int WorktreeReads { get { lock (_gate) return _worktreeReadCount; } }

    /// <summary>Fertig, wenn alle bis jetzt gestarteten Lesevorgänge des Rückfalls ihr Ergebnis übernommen (oder
    /// verworfen) haben (nur Tests).</summary>
    internal Task PendingWorktreeReads()
    {
        lock (_gate) return Task.WhenAll(_worktreeReads.ToArray());
    }

    /// <summary>Aus <see cref="Poll"/> nach der Agentenschleife (Kopf der Datei); true, wenn ein Agent sich sofort änderte
    /// (Branch aus dem cwd entfällt ohne Lesen).</summary>
    private bool StartWorktreeReads()
    {
        var changed = false;
        string? root = null;
        var rootChecked = false;
        foreach (var model in _agents)
        {
            if (model.WorktreeBranch is not null) continue;   // die .meta.json hat Vorrang
            var raw = model.Cwd;
            if (string.Equals(raw, model.CwdProbe, StringComparison.Ordinal)) continue;   // für dieses cwd schon entschieden
            model.CwdProbe = raw;

            if (!rootChecked)
            {
                root = UrlPolicy.CheckLocalPath(_options.WorkingDirectory);
                rootChecked = true;
                if (root is { } checkedRoot)
                    _sessionWorkTree ??= new RetryingLookup(() => SessionWorkTree(checkedRoot), () => TimeSpan.FromTicks(_clock().UtcTicks));
            }
            var cwd = CheckedPath(raw, "Worktree");
            if (cwd is null || (root is not null && SameDirectory(cwd, root)))
            {
                var before = model.Version;
                model.CwdBranch = null;
                changed |= model.Version != before;
                continue;
            }

            _worktreeReadCount++;
            _worktreeReads.RemoveAll(t => t.IsCompleted);
            var probe = raw!;
            var sessionWorkTree = _sessionWorkTree;
            _worktreeReads.Add(Task.Run(() => ReadCwdBranch(model, probe, cwd, sessionWorkTree)));
        }
        return changed;
    }

    /// <summary>Hintergrund: Branch des verknüpften Worktrees lesen und unter <see cref="_gate"/> übernehmen, wenn das cwd
    /// noch gilt und der Tracker nicht freigegeben ist.</summary>
    private void ReadCwdBranch(AgentModel model, string probe, string checkedCwd, RetryingLookup? sessionWorkTree)
    {
        string? branch = null;
        Exception? failure = null;
        try
        {
            branch = LinkedWorktreeBranch(checkedCwd, sessionWorkTree);
        }
        catch (Exception e)   // die Aufgabe fängt alles; ReadSmallText wirft nie, Locate nur bei Fehlern im Code
        {
            failure = e;
        }
        lock (_gate)
        {
            if (_disposed || !string.Equals(model.CwdProbe, probe, StringComparison.Ordinal)) return;
            if (failure is not null) _log($"Worktree-Branch nicht lesbar ({failure.GetType().Name})");
            var before = model.Version;
            model.CwdBranch = branch;
            if (model.Version != before) _version++;
        }
    }

    /// <summary>Branch eines verknüpften Worktrees (GitDir ≠ CommonDir), in dem <paramref name="checkedCwd"/> liegt und der
    /// nicht der Worktree der Sitzung ist (<paramref name="sessionWorkTree"/>, null oder jetzt null = kein Vergleich); sonst
    /// null (kein Repository, das Hauptrepository, ein Submodul, derselbe Worktree wie die Sitzung, ein abgetrennter
    /// HEAD). Nur Dateien, kein git-Prozess.</summary>
    private static string? LinkedWorktreeBranch(string checkedCwd, RetryingLookup? sessionWorkTree)
    {
        if (GitRepository.Locate(checkedCwd, Directory.Exists, GitRepository.ReadSmallText) is not { } layout) return null;
        if (SessionPaths.PathComparer.Equals(layout.GitDir, layout.CommonDir)) return null;
        if (sessionWorkTree?.Value is { } own && SessionPaths.PathComparer.Equals(layout.WorkTree, own)) return null;
        if (UrlPolicy.CheckLocalPath(Path.Join(layout.GitDir, "HEAD")) is not { } head) return null;
        return GitRepository.ReadSmallText(head) is { } text ? GitRepository.BranchFromHead(text) : null;
    }

    /// <summary>Hintergrund (Abruf des <see cref="RetryingLookup"/>, höchstens einer zur Zeit): WorkTree des geprüften
    /// Arbeitsordners der Sitzung; null, wenn er in keinem Repository liegt oder nicht lesbar ist. Fängt alles (eine
    /// Ausnahme käme nur aus einem Fehler im Code; dann gilt die Regel ohne Vergleich, eine Protokollzeile).</summary>
    private string? SessionWorkTree(string checkedRoot)
    {
        try
        {
            return GitRepository.Locate(checkedRoot, Directory.Exists, GitRepository.ReadSmallText)?.WorkTree;
        }
        catch (Exception e)
        {
            lock (_gate) _log($"Worktree des Arbeitsordners nicht bestimmbar ({e.GetType().Name})");
            return null;
        }
    }

    /// <summary>Gleicher Ordner für zwei geprüfte Pfade: „\“ am Ende zählt nicht, A–Z ohne Groß-/Kleinschreibung
    /// (<see cref="SessionPaths.PathComparer"/>).</summary>
    private static bool SameDirectory(string a, string b) =>
        SessionPaths.PathComparer.Equals(WithoutSeparator(a), WithoutSeparator(b));

    private static string WithoutSeparator(string p) => p.Length > 3 && p.EndsWith('\\') ? p.TrimEnd('\\') : p;
}
