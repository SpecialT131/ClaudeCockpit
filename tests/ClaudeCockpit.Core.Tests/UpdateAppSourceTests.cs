// UpdateAppSourceTests.cs – Quelltext-Prüfung der App-Seite von „Schließen auf Befehl“ und Startsperre
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateAppSourceTests
{
    private static string Read(string relative) => File.ReadAllText(Path.Combine(Repository.Root(), relative.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>Quelltext ohne Zeilen, die mit „//“ beginnen (Kopf und Kommentare).</summary>
    private static string Code(string relative) =>
        string.Join('\n', Read(relative).Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    [Fact]
    public void Startsperre_vor_dem_Mutex()
    {
        var text = Read("src/ClaudeCockpit.App/App.xaml.cs");
        var unregister = text.IndexOf("WantsUnregisterNotifications(e.Args)", StringComparison.Ordinal);
        var gate = text.IndexOf("UpdateStartGate.TryDivert", StringComparison.Ordinal);
        var mutex = text.IndexOf("CockpitMutex.Acquire", StringComparison.Ordinal);
        Assert.True(unregister >= 0 && gate > unregister, "UpdateStartGate.TryDivert nach WantsUnregisterNotifications");
        Assert.True(mutex > gate, "UpdateStartGate.TryDivert vor CockpitMutex.Acquire");
    }

    [Fact]
    public void Zentrale_zweigt_UpdateClose_vor_BringToFront_ab()
    {
        var text = Read("src/ClaudeCockpit.App/CentralWindow.xaml.cs");
        var close = text.IndexOf("CentralCommand.CentralUpdateClose", StringComparison.Ordinal);
        var front = text.IndexOf("BringToFront();", text.IndexOf("private void OnCentralCommand", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.True(close > 0 && front > close, "CentralUpdateClose vor BringToFront");
    }

    [Fact]
    public void Hintergrund_Frage_kennt_Update_Schliessen()
    {
        var text = Read("src/ClaudeCockpit.App/MainWindow.Background.cs");
        var start = text.IndexOf("private bool HoldCloseForBackground", StringComparison.Ordinal);
        var end = text.IndexOf("private bool CloseWouldAskForBackground", StringComparison.Ordinal);
        var body = text[start..end];
        Assert.Contains("App.ShutdownRequested || _updateClosing", body);
        Assert.DoesNotContain("BackgroundCloseContext(seen.Count, IsVisible, _sessionEnding, App.ShutdownRequested,", body);
    }

    [Fact]
    public void Cockpit_nimmt_UpdateClose_an_und_schreibt_die_Lage()
    {
        var text = Read("src/ClaudeCockpit.App/MainWindow.Central.cs");
        var at = text.IndexOf("case CentralCommand.UpdateClose:", StringComparison.Ordinal);
        Assert.True(at > 0);
        // der Befehl ruft CloseForUpdate; derselbe Weg dient dem Fenster, das die Installation selbst auslöst.
        Assert.Contains("CloseForUpdate();", text[at..Math.Min(text.Length, at + 200)]);
        var method = text.IndexOf("private void CloseForUpdate()", StringComparison.Ordinal);
        Assert.True(method > 0);
        var block = text[method..Math.Min(text.Length, method + 600)];
        Assert.Contains("_updateClosing = true", block);
        Assert.Contains("CompleteRestoreEntry()", block);
        Assert.Contains("CloseWindow()", block);
        Assert.Contains("UpdateRestoreWriter.CompleteOwn", text);
    }

    [Fact]
    public void Startsperre_scheitert_nie_hart()
    {
        var text = Read("src/ClaudeCockpit.App/Hosting/UpdateStartGate.cs");
        Assert.Contains("Mutex.TryOpenExisting", text);
        Assert.Contains("UpdatingMutexName", text);
        Assert.Contains("catch (Exception", text);   // jede Ausnahme nur ins Protokoll, der Start geht normal weiter
        Assert.Contains("DispatcherPriority.Background", text);
        Assert.DoesNotContain("File.WriteAllText", text);   // config.json nur lesend
    }

    [Fact]
    public void Installer_startet_nur_losgeloest_ohne_Shell_und_Argumente_nur_ueber_WindowsCommandLine()
    {
        var text = Code("src/ClaudeCockpit.App/Hosting/UpdateInstaller.cs");
        Assert.Contains("DetachedProcess.Start(", text);
        Assert.Contains("WindowsCommandLine.Build(", text);
        Assert.DoesNotContain("System.Diagnostics", text);   // kein Process.Start
        Assert.DoesNotContain("ShellExecute", text);
        Assert.DoesNotContain("ProcessStartInfo", text);
    }

    [Fact]
    public void Wartender_haelt_den_Mutex_nie_ueber_ein_await()
    {
        var code = Code("src/ClaudeCockpit.App/Hosting/UpdateWaiter.cs");
        Assert.Contains("WaitOne(0)", code);
        Assert.Contains("LowPriorityThread.Start(", code);
        Assert.DoesNotContain("await ", code);
        Assert.DoesNotContain("Task.Run", code);   // der Mutex gehört dem eigenen Thread
    }
}
