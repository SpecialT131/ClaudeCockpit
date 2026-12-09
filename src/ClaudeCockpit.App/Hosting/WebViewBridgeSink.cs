// WebViewBridgeSink.cs – IBridgeSink der Sitzungssteuerung auf CoreWebView2.PostWebMessageAsString
// Zweck: Nachrichten an die Oberfläche nur auf dem UI-Thread
//        („requests into the WebView2 must be done on that thread“, Microsoft Learn, „Threading model for WebView2
//        apps“).
// Stand: 2026-11-08
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Session;
using Microsoft.Web.WebView2.Core;

namespace ClaudeCockpit.App.Hosting;

internal sealed class WebViewBridgeSink : IBridgeSink
{
    private readonly Dispatcher _dispatcher;
    private readonly FileLog _log;
    private readonly string _logPrefix;
    private readonly FailureLogGate _failures = new(first: 3, everyNth: 1000);
    private CoreWebView2? _core; // angehängtes WebView2 (Attach); null = verwerfen
    private bool _closed;
    private int _page; // Nummer der aktuellen Seite (NewPage, Detach); nur auf dem UI-Thread

    /// <summary>Senke ohne WebView2; <see cref="Attach"/> hängt eines an. Nur auf dem UI-Thread anlegen.</summary>
    /// <param name="logPrefix">Vorsatz der eigenen Protokollzeilen (leer für das Hauptfenster).</param>
    public WebViewBridgeSink(Dispatcher dispatcher, FileLog log, string logPrefix = "")
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(log);
        dispatcher.VerifyAccess();
        _dispatcher = dispatcher;
        _log = log;
        _logPrefix = logPrefix ?? "";
    }

    /// <summary>Ab jetzt gehen Nachrichten an <paramref name="core"/> (ersetzt ein schon angehängtes WebView2).</summary>
    public void Attach(CoreWebView2 core)
    {
        ArgumentNullException.ThrowIfNull(core);
        _dispatcher.VerifyAccess();
        _core = core;
    }

    /// <summary>Löst das WebView2 (vor seinem Abbau): Bis zum nächsten <see cref="Attach"/> verwirft
    /// <see cref="Send"/> still; beginnt eine neue Seite (Kopf). Mehrfach aufrufbar.</summary>
    public void Detach()
    {
        _dispatcher.VerifyAccess();
        _core = null;
        _page++;
    }

    /// <summary>Ab jetzt keine Nachrichten mehr an die Oberfläche (Fenster schließt), auch nicht nach
    /// <see cref="Attach"/>.</summary>
    public void Close()
    {
        _dispatcher.VerifyAccess();
        _closed = true;
    }

    /// <summary>Eine neue Seite beginnt (Navigation, Handschlag): Senken aus <see cref="ForPage"/> verwerfen ab jetzt.</summary>
    public void NewPage()
    {
        _dispatcher.VerifyAccess();
        _page++;
    }

    /// <summary>Nummer der Seite von jetzt (ändert sich mit <see cref="NewPage"/> und <see cref="Detach"/>): Wer sie beim
    /// Eintreffen einer Nachricht merkt, erkennt später, ob die fragende Seite noch da ist.</summary>
    public int PageNumber
    {
        get
        {
            _dispatcher.VerifyAccess();
            return _page;
        }
    }

    /// <summary>Senke für Antworten an die Seite von jetzt; sendet nur, solange keine neue Seite begonnen hat (Kopf).</summary>
    public IBridgeSink ForPage()
    {
        _dispatcher.VerifyAccess();
        return new PageSink(this, _page);
    }

    public void Send(string json)
    {
        _dispatcher.VerifyAccess();
        if (_closed || _core is not { } core) return;   // nach Close oder ohne WebView2: verwerfen
        try
        {
            core.PostWebMessageAsString(json);
        }
        catch (Exception ex)
        {
            // Bewusst alles (Kopf, „Regeln“): COMException, InvalidOperationException nach dem Abbau u. a.
            if (_failures.ShouldLog())
                _log.Error($"{_logPrefix}Nachricht an die Oberfläche nicht gesendet ({_failures.Count}. Fehler, {json.Length} Zeichen).", ex);
        }
    }

    /// <summary>Antwort an eine bestimmte Seite; nach einer neuen Seite still verworfen.</summary>
    private void SendToPage(int page, string json)
    {
        _dispatcher.VerifyAccess();
        if (page != _page) return;
        Send(json);
    }

    private sealed class PageSink(WebViewBridgeSink owner, int page) : IBridgeSink
    {
        public void Send(string json) => owner.SendToPage(page, json);
    }
}
