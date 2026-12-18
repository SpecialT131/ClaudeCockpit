// UpdateDialogFactsReader.cs – liest die Tatsachen der erweiterten Ansicht des Update-Dialogs von der Platte
// Stand: 2026-12-17
using System.IO;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Update;
using ClaudeCockpit.Pty;

namespace ClaudeCockpit.App.Hosting;

internal static class UpdateDialogFactsReader
{
    private const int RunsPerTask = 3;

    public static UpdateDialogFacts Read(string cockpitsDir, AutoTaskPaths? taskPaths)
    {
        IReadOnlyList<CockpitStatus> living;
        try
        {
            living = CockpitStatusStore.ReadAll(cockpitsDir, CockpitStatusStore.IsAlive, deleteDead: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            living = [];
        }
        return UpdateWindowList.Build(living, CountRuns(taskPaths));
    }

    private static int CountRuns(AutoTaskPaths? paths)
    {
        if (paths is null) return 0;
        var open = new List<AutoTaskRunRecord>();
        try
        {
            if (!Directory.Exists(paths.RunsRoot)) return 0;
            foreach (var taskId in Directory.EnumerateDirectories(paths.RunsRoot).Select(Path.GetFileName).Where(AutoTask.IsValidId))
            {
                foreach (var folder in AutoTaskRunFolders.ListRuns(paths.RunsRoot, taskId!).Take(RunsPerTask))
                {
                    if (AutoTaskRunRecord.Read(folder) is { Ended: null } record
                        && string.Equals(record.TaskId, taskId, StringComparison.Ordinal)
                        && string.Equals(record.RunId, Path.GetFileName(folder), StringComparison.Ordinal))
                        open.Add(record);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
        return AutoTaskRuns.CountRunning(open, DetachedProcess.IsAlive);
    }
}
