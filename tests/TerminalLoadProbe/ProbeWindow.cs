// ProbeWindow.cs
// Zweck: Seite unter https://p2.example/ (SetVirtualHostNameToFolderMapping auf wwwroot neben der exe, DenyCors), Anfragen
//        an die Seite mit Kennung (RequestAsync: {type, req, …} → {type:'reply', req, …}), Ereignisse der Seite
//        (PageMessage: event, resize, error), Bilder über das DevTools-Protokoll (Page.captureScreenshot über
//        CallDevToolsProtocolMethodAsync, nie über den Bildschirm) und Mitschrift der Konsolenmeldungen des Browsers
//        (Log.entryAdded; Chromium meldet dort „Too many active WebGL contexts. Oldest context will be lost.“).
// Stand: 2026-11-16
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace TerminalLoadProbe;

internal sealed class ProbeWindow : Window
{
    public const string HostName = "p2.example";

    private readonly WebView2 _view = new();
    private readonly Dictionary<int, TaskCompletionSource<JsonElement>> _pending = [];
    private readonly TaskCompletionSource<JsonElement> _hello = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ScreenRect _bounds;
    private int _nextRequest;
    private bool _closed;

    public ProbeWindow(int number, ScreenRect bounds)
    {
        Number = number;
        _bounds = bounds;
        Title = $"P2 Prüfung – Fenster {number}";
        ShowActivated = false;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = bounds.Left;
        Top = bounds.Top;
        Width = Math.Max(200, bounds.Width);
        Height = Math.Max(200, bounds.Height);
        Background = Brushes.Black;
        Content = _view;
        SourceInitialized += (_, _) => Native.MoveOwnWindow(new WindowInteropHelper(this).Handle, _bounds);
    }

    public int Number { get; }
    public string Url { get; private set; } = "";
    public CoreWebView2 Core => _view.CoreWebView2;
    public JsonElement Hello { get; private set; }

    /// <summary>Ereignisse der Seite außer hello und reply.</summary>
    public event Action<ProbeWindow, JsonElement>? PageMessage;

    /// <summary>Konsolenmeldungen des Browsers (Log.entryAdded): Zeit in ms seit Laufbeginn wird vom Abonnenten gesetzt.</summary>
    public event Action<ProbeWindow, string, string>? LogEntry;   // level, text

    public async Task InitializeAsync(CoreWebView2Environment environment, string contentFolder, string url, TimeSpan timeout)
    {
        Show();
        await _view.EnsureCoreWebView2Async(environment);
        var core = _view.CoreWebView2;
        var settings = core.Settings;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsReputationCheckingRequired = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.AreHostObjectsAllowed = false;
        core.SetVirtualHostNameToFolderMapping(HostName, contentFolder, CoreWebView2HostResourceAccessKind.DenyCors);
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith($"https://{HostName}/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += OnWebMessage;

        var log = core.GetDevToolsProtocolEventReceiver("Log.entryAdded");
        log.DevToolsProtocolEventReceived += (_, e) =>
        {
            try
            {
                using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
                var entry = doc.RootElement.GetProperty("entry");
                LogEntry?.Invoke(this, entry.GetProperty("level").GetString() ?? "", entry.GetProperty("text").GetString() ?? "");
            }
            catch (Exception)
            {
                // unlesbare Meldung übergehen
            }
        };
        await core.CallDevToolsProtocolMethodAsync("Log.enable", "{}");

        Url = url;
        core.Navigate(url);
        Hello = await _hello.Task.WaitAsync(timeout);
    }

    /// <summary>Nachricht ohne Antwort (z. B. Ausgabe einer Kachel); nach dem Schließen wirkungslos.</summary>
    public void Post(object message)
    {
        if (_closed) return;
        try
        {
            Core.PostWebMessageAsJson(JsonSerializer.Serialize(message));
        }
        catch (Exception)
        {
            // Seite weg: Ausgabe verwerfen
        }
    }

    public async Task<JsonElement> RequestAsync(string type, object? fields, TimeSpan timeout)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        var request = ++_nextRequest;
        var message = fields is null ? new JsonObject() : JsonSerializer.SerializeToNode(fields) as JsonObject ?? new JsonObject();
        message["type"] = type;
        message["req"] = request;
        var source = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[request] = source;
        try
        {
            Core.PostWebMessageAsJson(message.ToJsonString());
            return await source.Task.WaitAsync(timeout);
        }
        finally
        {
            _pending.Remove(request);
        }
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            root = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return;
        }
        var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
        switch (type)
        {
            case "hello":
                _hello.TrySetResult(root);
                break;
            case "reply":
                if (root.TryGetProperty("req", out var r) && r.TryGetInt32(out var request) && _pending.TryGetValue(request, out var source))
                    source.TrySetResult(root);
                break;
            default:
                PageMessage?.Invoke(this, root);
                break;
        }
    }

    /// <summary>Bild der Seite über das DevTools-Protokoll als PNG; false bei einem Fehler.</summary>
    public async Task<bool> ScreenshotAsync(string path)
    {
        if (_closed) return false;
        try
        {
            var json = await Core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", "{\"format\":\"png\"}");
            using var doc = JsonDocument.Parse(json);
            var data = doc.RootElement.GetProperty("data").GetString();
            if (string.IsNullOrEmpty(data)) return false;
            await File.WriteAllBytesAsync(path, Convert.FromBase64String(data));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public async Task<string?> DevToolsAsync(string method, string parameters = "{}")
    {
        if (_closed) return null;
        return await Core.CallDevToolsProtocolMethodAsync(method, parameters);
    }

    /// <summary>Gibt das WebView2 frei und schließt das Fenster; mehrfach aufrufbar.</summary>
    public void CloseView()
    {
        if (_closed) return;
        _closed = true;
        foreach (var source in _pending.Values) source.TrySetCanceled();
        try
        {
            _view.Dispose();
        }
        catch (Exception)
        {
            // schon frei
        }
        Close();
    }
}
