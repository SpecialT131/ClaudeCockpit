// CockpitJumpList.cs – setzt die Sprungliste des Symbols in der Taskleiste (WPF JumpList)
// Stand: 2026-11-09
using System.Windows;
using System.Windows.Shell;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.App.Platform;

internal static class CockpitJumpList
{
    public static void Apply(IReadOnlyList<JumpEntry> entries, FileLog log)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null || Application.Current is not { } app)
            {
                log.Info("Sprungliste nicht gesetzt: kein Programmpfad oder keine Anwendung.");
                return;
            }
            var list = new JumpList { ShowRecentCategory = false, ShowFrequentCategory = false };
            foreach (var entry in entries)
            {
                list.JumpItems.Add(new JumpTask
                {
                    ApplicationPath = exe,
                    Arguments = JumpListPlan.ArgumentLine(entry.Arguments),
                    Title = entry.Title,
                    Description = entry.Description,
                    IconResourcePath = exe,
                    IconResourceIndex = 0,
                    CustomCategory = entry.Category,
                });
            }
            JumpList.SetJumpList(app, list);
            list.Apply();
        }
        catch (Exception ex)
        {
            log.Error($"Sprungliste nicht gesetzt: {ex.GetType().Name}");
        }
    }
}
