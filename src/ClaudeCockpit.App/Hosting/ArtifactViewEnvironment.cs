// ArtifactViewEnvironment.cs – eigene WebView2-Umgebung der Anzeige claude.ai, abgeschottet von der gemeinsamen Umgebung
//                              der Cockpit-Fenster
// Stand: 2026-12-05
using System.Collections;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using Microsoft.Web.WebView2.Core;

namespace ClaudeCockpit.App.Hosting;

internal static class ArtifactViewEnvironment
{
    // Gemerkte Umgebungen je Datenordner (Kopf); nur auf dem UI-Thread gelesen und gesetzt.
    private static readonly Dictionary<string, Entry> s_entries = new(StringComparer.OrdinalIgnoreCase);

    // Laufende Einrichtungen von Steuerelementen (Kopf, „ShutdownAsync“) und das Signal „keine mehr“; nur UI-Thread.
    private static int s_starting;
    private static TaskCompletionSource s_startsDone = Completed();

    // Dispatcher des UI-Threads beim letzten BeginStart: Prüfung in EndStart, wenn Application.Current schon fehlt (Kopf).
    private static Dispatcher? s_startDispatcher;

    /// <summary>Datenordner der Anzeige.</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit",
                     ArtifactViewRules.DataFolderName);

    /// <summary>
    /// Die Umgebung der Anzeige für <paramref name="folder"/>; legt sie beim ersten Aufruf an (Variablen des Laders
    /// geleert, Kopf). Nur auf dem UI-Thread.
    /// </summary>
    /// <exception cref="ArgumentException">wenn <paramref name="folder"/> kein vollständiger Pfad ist.</exception>
    /// <exception cref="InvalidOperationException">außerhalb des UI-Threads der App.</exception>
    public static Task<CoreWebView2Environment> GetAsync(string folder, FileLog log)
    {
        VerifyUiThread();
        ArgumentNullException.ThrowIfNull(log);
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
            throw new ArgumentException("Der Datenordner der Anzeige muss ein vollständiger Pfad sein.", nameof(folder));

        var key = Key(folder);
        if (s_entries.TryGetValue(key, out var known) && known.Creating is { } existing)
            return existing;

        var entry = new Entry(key);
        s_entries[key] = entry;
        entry.Creating = CreateAsync(entry, folder, log);
        return entry.Creating;
    }

    /// <summary>
    /// Ein Steuerelement beginnt sein Einrichten (vor <see cref="GetAsync"/>; Kopf, „ShutdownAsync“). Zu jedem Aufruf
    /// gehört genau ein <see cref="EndStart"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">außerhalb des UI-Threads der App.</exception>
    public static void BeginStart()
    {
        VerifyUiThread();
        s_startDispatcher = UiDispatcher();
        if (s_starting++ == 0)
            s_startsDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>
    /// Das Einrichten aus <see cref="BeginStart"/> ist vorbei. <paramref name="browserStarted"/>: Das Steuerelement ist mit
    /// <paramref name="environment"/> eingerichtet, die Umgebung hat jetzt einen Browserprozess, auf dessen Ende
    /// <see cref="ShutdownAsync"/> wartet (ohne gemerkte Umgebung nur das Abmelden). Wirft nur außerhalb des UI-Threads;
    /// fehlt beim Beenden <c>Application.Current</c>, prüft es am Dispatcher von <see cref="BeginStart"/> oder gar nicht
    /// (Kopf: es steht im <c>finally</c> des Einrichtens und darf dessen Ausnahme nicht überdecken).
    /// </summary>
    public static void EndStart(CoreWebView2Environment? environment, bool browserStarted)
    {
        (Application.Current?.Dispatcher ?? s_startDispatcher)?.VerifyAccess();
        if (browserStarted && environment is not null)
        {
            foreach (var entry in s_entries.Values)
            {
                if (!ReferenceEquals(entry.Created, environment)) continue;
                entry.BrowserRunning = true;
                break;
            }
        }
        if (s_starting > 0 && --s_starting == 0)
            s_startsDone.TrySetResult();
    }

    /// <summary>
    /// Wartet höchstens <paramref name="timeout"/>, bis kein Einrichten mehr läuft und der Browserprozess jeder gemerkten
    /// Umgebung beendet ist; vorher gibt der Host alle Steuerelemente frei. true, wenn alles endete oder
    /// nichts lief; false nach Ablauf der Frist.
    /// </summary>
    /// <exception cref="InvalidOperationException">außerhalb des UI-Threads der App.</exception>
    public static async Task<bool> ShutdownAsync(TimeSpan timeout)
    {
        VerifyUiThread();
        var deadline = Task.Delay(timeout);

        // Erst laufende Einrichtungen abwarten: Erst danach steht fest, welche Umgebung einen Browserprozess hat.
        while (s_starting > 0)
        {
            var starts = s_startsDone.Task;
            if (await Task.WhenAny(starts, deadline) == deadline) return false;
        }

        var waits = new List<Task>();
        foreach (var entry in s_entries.Values.ToArray())
        {
            // Auch ohne gemeldeten Start, wenn die Umgebung selbst einen Browserprozess nennt (Kopf: das Einrichten scheiterte
            // erst nach dem Start); sonst vergäße es sie zu früh, und das Löschen träfe einen Ordner in Benutzung.
            if (entry.BrowserRunning || entry.Created is { } created && HasBrowserProcess(created))
            {
                waits.Add(entry.Exited.Task);
                continue;
            }
            // Angelegt, aber ohne Browserprozess: nichts zu warten. Eine Umgebung, die gerade noch angelegt wird, bleibt
            // gemerkt.
            if (entry.Created is not null)
                Forget(entry);
        }
        if (waits.Count == 0) return true;

        var all = Task.WhenAll(waits);
        return await Task.WhenAny(all, deadline) == all;
    }

    /// <summary>Nennt die Umgebung einen laufenden Browserprozess (GetProcessInfos: alle Prozesse mit demselben
    /// Datenordner)? Lässt sich das nicht lesen, gilt er als laufend – lieber bis zur Frist warten als zu früh vergessen
    /// (Kopf, „ShutdownAsync“).</summary>
    private static bool HasBrowserProcess(CoreWebView2Environment environment)
    {
        try
        {
            foreach (var info in environment.GetProcessInfos())
            {
                if (info.Kind == CoreWebView2ProcessKind.Browser) return true;
            }
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static async Task<CoreWebView2Environment> CreateAsync(Entry entry, string folder, FileLog log)
    {
        try
        {
            Task<CoreWebView2Environment> creating;
            var cleared = new List<(string Name, string Value)>();
            try
            {
                ClearLoaderVariables(cleared);
                creating = CoreWebView2Environment.CreateAsync(browserExecutableFolder: null, userDataFolder: folder);
            }
            finally
            {
                // Vor dem await: Der Lader hat die Variablen im Aufruf schon gelesen.
                RestoreLoaderVariables(cleared, log);
            }

            var environment = await creating;
            log.Info($"Anzeige claude.ai: Umgebung angelegt (Runtime {environment.BrowserVersionString}).");
            entry.Created = environment;
            Watch(entry, environment, log);
            return environment;
        }
        catch
        {
            Forget(entry);   // das nächste Öffnen versucht es neu
            throw;
        }
    }

    /// <summary>Leert jede Variable des Laders und merkt Name und Wert in <paramref name="cleared"/> (Kopf).</summary>
    private static void ClearLoaderVariables(List<(string Name, string Value)> cleared)
    {
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            if (variable.Key is not string name || !ArtifactViewVariables.IsLoaderVariable(name)) continue;
            if (variable.Value is not string value) continue;
            cleared.Add((name, value));
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    /// <summary>Stellt die geleerten Variablen wieder her; wirft nie (eine Variable, die sich nicht setzen lässt, kommt
    /// nur mit ihrer Anzahl ins Protokoll, ohne Namen und Wert).</summary>
    private static void RestoreLoaderVariables(List<(string Name, string Value)> cleared, FileLog log)
    {
        var failed = 0;
        foreach (var (name, value) in cleared)
        {
            try
            {
                Environment.SetEnvironmentVariable(name, value);
            }
            catch (Exception)
            {
                failed++;
            }
        }
        if (failed > 0)
            log.Error($"Anzeige claude.ai: {failed} Variable(n) des WebView2-Laders nicht wiederhergestellt.");
    }

    private static void Watch(Entry entry, CoreWebView2Environment environment, FileLog log)
    {
        var dispatcher = UiDispatcher();
        EventHandler<CoreWebView2BrowserProcessExitedEventArgs> handler = (_, e) => OnBrowserProcessExited(entry, e, dispatcher, log);
        entry.ExitHandler = handler;
        try
        {
            environment.BrowserProcessExited += handler;
        }
        catch (Exception ex)
        {
            entry.ExitHandler = null;
            log.Warn($"Anzeige claude.ai: Ende des Browserprozesses wird nicht beobachtet ({ex.GetType().Name}).");
        }
    }

    private static void OnBrowserProcessExited(Entry entry, CoreWebView2BrowserProcessExitedEventArgs e, Dispatcher dispatcher,
                                               FileLog log)
    {
        try
        {
            var kind = e.BrowserProcessExitKind;
            var line = $"Anzeige claude.ai: Browserprozess beendet: {kind}."; // de: Protokoll
            if (kind == CoreWebView2BrowserProcessExitKind.Failed) log.Error(line);
            else log.Info(line);
        }
        catch (Exception ex)
        {
            log.Warn($"Anzeige claude.ai: Ende des Browserprozesses nicht ausgewertet ({ex.GetType().Name}).");
        }
        finally
        {
            entry.BrowserRunning = false;
            Forget(entry, unsubscribeLater: dispatcher);
            entry.Exited.TrySetResult();
        }
    }

    /// <summary>Vergisst <paramref name="entry"/>, wenn es noch der gemerkte Eintrag seines Ordners ist, und meldet das Abo
    /// auf das Ende ab – im Ereignis selbst über <paramref name="unsubscribeLater"/>. Wirft nie.</summary>
    private static void Forget(Entry entry, Dispatcher? unsubscribeLater = null)
    {
        if (s_entries.TryGetValue(entry.Folder, out var known) && ReferenceEquals(known, entry))
            s_entries.Remove(entry.Folder);

        if (entry.Created is not { } environment || entry.ExitHandler is not { } handler) return;
        entry.ExitHandler = null;
        void Unsubscribe()
        {
            try
            {
                environment.BrowserProcessExited -= handler;
            }
            catch (Exception)
            {
                // Abo bleibt; das Protokoll braucht dafür keine Zeile (der Eintrag ist vergessen).
            }
        }
        if (unsubscribeLater is null) Unsubscribe();
        else unsubscribeLater.BeginInvoke(new Action(Unsubscribe));
    }

    private static string Key(string folder) =>
        Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <summary>Dispatcher des UI-Threads der App (Kopf, „Regeln“).</summary>
    private static Dispatcher UiDispatcher() =>
        Application.Current?.Dispatcher
        ?? throw new InvalidOperationException("Die Anzeige claude.ai braucht den UI-Thread der App.");

    /// <summary>Wirft <see cref="InvalidOperationException"/> außerhalb des UI-Threads der App (Kopf, „Regeln“).</summary>
    private static void VerifyUiThread() => UiDispatcher().VerifyAccess();

    private static TaskCompletionSource Completed()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        done.SetResult();
        return done;
    }

    /// <summary>Eine gemerkte Umgebung (Kopf); nur auf dem UI-Thread.</summary>
    private sealed class Entry(string folder)
    {
        public string Folder { get; } = folder;
        public Task<CoreWebView2Environment>? Creating { get; set; }
        public CoreWebView2Environment? Created { get; set; }
        public EventHandler<CoreWebView2BrowserProcessExitedEventArgs>? ExitHandler { get; set; }
        public bool BrowserRunning { get; set; }
        public TaskCompletionSource Exited { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
