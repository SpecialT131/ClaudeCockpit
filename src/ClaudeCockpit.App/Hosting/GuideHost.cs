// GuideHost.cs – je Prozess ein Vermittler zwischen guide.json, config.json und den Seiten (Erste Anleitung)
// Stand: 2026-12-04
using System.Text.Json.Nodes;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Guide;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App.Hosting;

internal sealed class GuideHost
{
    private readonly string? _filePath;
    private readonly string _configPath;
    private readonly DateTime _processStartUtc;
    private readonly Dispatcher _dispatcher;
    private readonly FileLog _log;
    private readonly GuideSeriesGate _gate = new();
    private readonly ConfigSaveQueue _enabledSaves;
    private IBridgeSink? _enabledSink;   // Senke der neuesten Wahl (UI-Thread schreibt, Rückruf liest einmal)
    private int _errorLogged;            // „guide.json nicht lesbar“ höchstens einmal je Prozess

    /// <param name="filePath">Pfad von guide.json (<see cref="StartupState.GuideFilePath"/>); null = keiner (Antwort immer error).</param>
    /// <param name="configPath">Pfad von config.json (EA12, guide.enabled).</param>
    /// <param name="processStartUtc">Startzeit dieses Prozesses (EA12).</param>
    internal GuideHost(string? filePath, string configPath, DateTime processStartUtc, Dispatcher dispatcher, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(configPath);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(log);
        _filePath = filePath;
        _configPath = configPath;
        _processStartUtc = processStartUtc;
        _dispatcher = dispatcher;
        _log = log;
        _enabledSaves = new ConfigSaveQueue(SaveEnabled, OnEnabledSaved);
    }

    /// <summary>Datei gleich nach dem Prozessstart anlegen lassen; Thread-Pool, wirft nie.</summary>
    public void Start() => RunUpdate(s => s, done: null);

    /// <summary>guide-request: Zustand frisch lesen und mit den Kennungen der Seite einmalig als Grundstand eintragen; mit
    /// <c>series</c> zusätzlich die Freigabe der Folge; Antwort guide-state.</summary>
    public void Request(string owner, GuideRequestMessage m, IBridgeSink sink)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(sink);
        RunUpdate(s => GuideRules.Baseline(s, m.Known, Today()), result =>
        {
            // UI-Thread: Freigabe und Antwort.
            var granted = false;
            if (result.State is not null && m.Series is not null)
            {
                if (m.Force)
                {
                    _gate.Take(owner);
                    granted = true;
                }
                else
                {
                    granted = _gate.TryEnter(owner);
                }
            }
            try
            {
                sink.Send(HostMessages.GuideState(result.State, granted));
            }
            catch (Exception ex)
            {
                _log.Warn($"Anleitung: Antwort nicht gesendet ({ex.GetType().Name}).");
            }
        });
    }

    /// <summary>guide-seen: Kennungen als gesehen eintragen; <c>release</c> gibt die Folge dieses Fensters frei.</summary>
    public void Seen(string owner, GuideSeenMessage m)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (m.Items.Count > 0)
            RunUpdate(s => GuideRules.MarkSeen(s, m.Items, Today()), done: null);
        if (m.Release)
            _gate.Leave(owner);
    }

    /// <summary>guide-offer: Angebot gezeigt (zählt den Start) bzw. angenommen.</summary>
    public void Offer(GuideOfferMessage m)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (m.Action == "shown")
            RunUpdate(s => GuideRules.OfferShown(s, m.V, Today()), done: null);
        else if (m.Action == "accepted")
            RunUpdate(s => GuideRules.OfferAccepted(s), done: null);
    }

    /// <summary>guide-reset: Kennungen (leer = alle) wieder ungesehen; die Hinweise sind danach eingeschaltet.</summary>
    public void Reset(GuideResetMessage m, IBridgeSink sink)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(sink);
        RunUpdate(s => GuideRules.Reset(s, m.Ids), done: null);
        SetEnabled(true, sink);
    }

    /// <summary>guide-enabled: <c>guide.enabled</c> in config.json (Thread-Pool, die neueste Wahl gewinnt).</summary>
    public void SetEnabled(bool on, IBridgeSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        _enabledSink = sink;
        _enabledSaves.Request(on ? "true" : "false");
    }

    /// <summary>Freigabe einer Folge zurückgeben (Fenster schließt, Seite lädt neu).</summary>
    public void Release(string owner) => _gate.Leave(owner);

    // ── intern ───────────────────────────────────────────────────────────────────────────────────────────

    private static DateOnly Today() => DateOnly.FromDateTime(DateTime.Now);

    /// <summary>Einziger Weg zu guide.json: Thread-Pool, <see cref="GuideStore.Update"/>, danach (falls gewünscht) auf dem UI-Thread
    /// <paramref name="done"/> mit dem Ergebnis. Wirft nie.</summary>
    private void RunUpdate(Func<GuideState, GuideState> change, Action<GuideResult>? done)
    {
        _ = Task.Run(() =>
        {
            GuideResult result;
            try
            {
                result = _filePath is null
                    ? new GuideResult(null, "kein Pfad", false, false)
                    : GuideStore.Update(_filePath, _configPath, _processStartUtc, change);
            }
            catch (Exception ex)
            {
                _log.Warn($"Anleitung: Zustand nicht verarbeitet ({ex.GetType().Name}).");
                result = new GuideResult(null, "Fehler", false, false);
            }
            if (result.Error is not null)
            {
                if (Interlocked.Exchange(ref _errorLogged, 1) == 0)
                    _log.Warn("Anleitung: Zustand nicht lesbar oder nicht schreibbar.");
            }
            else if (result.Created)
            {
                _log.Info(result.Recovered ? "Anleitung: Zustand neu angelegt (die Datei war unlesbar)." : "Anleitung: Zustand angelegt.");
            }
            if (done is null)
                return;
            _ = _dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    done(result);
                }
                catch (Exception ex)
                {
                    _log.Error($"Anleitung: Antwort fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
                }
            }));
        });
    }

    private string? SaveEnabled(string value) =>
        ConfigStore.SaveJsonValues(_configPath, [new("guide.enabled", JsonValue.Create(value == "true"))]);

    private void OnEnabledSaved(string value, string? reason, bool superseded)
    {
        if (reason is null)
        {
            _log.Info($"Anleitung: Einstellung „guide.enabled“ gespeichert ({(value == "true" ? "an" : "aus")}).");
            return;
        }
        _log.Warn($"Anleitung: Einstellung „guide.enabled“ nicht gespeichert ({reason}).");   // Gründe ohne Pfad (ConfigStore)
        if (superseded || _enabledSink is not { } sink)
            return;
        _ = _dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                sink.Send(HostMessages.Banner("warn", HostTexts.GuideNotSaved(reason)));
            }
            catch (Exception ex)
            {
                _log.Warn($"Anleitung: Hinweis nicht gesendet ({ex.GetType().Name}).");
            }
        }));
    }
}
