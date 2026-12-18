// UpdateRestoreWriter.cs – ein schließendes Fenster ergänzt seinen Eintrag in restore.json
// Stand: 2026-12-17
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Update;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App.Hosting;

internal static class UpdateRestoreWriter
{
    /// <summary>Eintrag mit dem Schlüssel von <paramref name="own"/> ergänzen; fehlt er, aus <see cref="UpdateReopen.Plan"/> anhängen.
    /// <paramref name="frame"/> nur im Rahmen der Zentrale, sonst <paramref name="placement"/> (Fensterlage); <paramref name="testArgs"/>
    /// = Prüf-Optionen dieses Prozesses (<c>HandoffArguments.TestArguments</c>). Wirft nie.</summary>
    public static void CompleteOwn(UpdatePaths paths, CockpitStatus own, WindowPlacement? placement, PixelRect? frame,
        IReadOnlyList<string> testArgs, FileLog log)
    {
        try
        {
            var ok = UpdateRestoreStore.TryChange(paths, current => UpdateReopen.CompleteOwn(current, own, placement, frame, testArgs));
            if (ok)
                log.Info("Update-Schließen: Lage in der Wiederöffnen-Liste ergänzt.");   // de: Protokoll
            else
                log.Warn("Update-Schließen: Wiederöffnen-Liste nicht ergänzt (gesperrt oder fremdes Schema); das Fenster schließt trotzdem.");   // de: Protokoll
        }
        catch (Exception ex)
        {
            log.Warn($"Update-Schließen: Wiederöffnen-Liste nicht ergänzt ({ex.GetType().Name}); das Fenster schließt trotzdem.");   // de: Protokoll
        }
    }
}
