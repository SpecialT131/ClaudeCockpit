// ToastService.cs – Windows-Benachrichtigungen (Toasts) des Cockpits: prüfen, zeigen, ersetzen, entfernen, Klick melden
// Stand: 2026-12-17
using System.Globalization;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Diagnostics;
using ClaudeCockpit.Core.Notifications;
using Windows.Foundation;
using Windows.UI.Notifications;

namespace ClaudeCockpit.App.Platform;

internal sealed class ToastService : IDisposable
{
    /// <summary>Höchstens so oft liest Available die Einstellung von Windows neu.</summary>
    private const long RecheckMilliseconds = 10_000;

    /// <summary>ERROR_NOT_FOUND als HRESULT: Setting einer AUMID ohne Paket-Identität, die noch nie einen Toast gezeigt hat.</summary>
    private const int ErrorNotFound = unchecked((int)0x80070490);

    /// <summary>Tag des stillen Toasts der ersten Anmeldung (Kopf, „Erste Anmeldung“).</summary>
    private const string FirstToastTag = "cockpit-first";

    /// <summary>Der stille Toast der ersten Anmeldung wurde in diesem Prozess schon versucht (nur UI-Thread).</summary>
    private static bool s_firstToastTried;

    private readonly FileLog _log;
    private readonly Dispatcher _dispatcher;
    private readonly int _pid;
    private readonly string _group;
    private readonly Dictionary<string, ToastNotification> _shown = new(StringComparer.Ordinal);
    private bool _anyShown; // seit dem letzten RemoveAll mindestens ein Toast gezeigt
    private readonly TypedEventHandler<ToastNotification, object> _onActivated;
    private readonly TypedEventHandler<ToastNotification, ToastFailedEventArgs> _onFailed;

    private bool _enabled;
    private bool _registered;           // EnsureRegistered war erfolgreich
    private bool _registrationFailed;   // gescheitert: erst nach erneutem Einschalten wieder versuchen
    private bool _checked;              // _available gilt (bis RecheckMilliseconds nach _checkedAt)
    private long _checkedAt;            // Environment.TickCount64 der letzten Prüfung
    private bool _available;
    private bool _settingUnknown;       // letzte Prüfung: Setting warf 0x80070490 → Available true, bald neu prüfen
    private string? _reported;         // zuletzt protokollierter Zustand („Windows-Benachrichtigungen: …“)
    private ToastNotifier? _notifier;   // aus der letzten erfolgreichen Prüfung
    private volatile bool _disposed;    // auch vom Thread-Pool gelesen (Activated)

    public ToastService(FileLog log, Dispatcher dispatcher, int pid, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pid);
        _log = log;
        _dispatcher = dispatcher;
        _pid = pid;
        _group = pid.ToString(CultureInfo.InvariantCulture);
        _enabled = enabled;
        _onActivated = OnActivated;
        _onFailed = OnFailed;
    }

    /// <summary>Klick auf einen eigenen Toast, auf dem UI-Thread (nur Ziele mit der eigenen Prozessnummer).</summary>
    public event Action<ToastTarget>? Activated;

    /// <summary><c>notifications.windows</c>. Ausschalten entfernt alle eigenen Toasts; jeder Wechsel lässt
    /// <see cref="Available"/> beim nächsten Abruf neu prüfen.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (value == _enabled) return;
            _enabled = value;
            _checked = false;
            if (value)
                _registrationFailed = false;
            else
                RemoveAll();
        }
    }

    /// <summary>True, wenn <see cref="Enabled"/> und Windows Toasts des Cockpits zulässt (höchstens alle 10 s neu gelesen).
    /// Legt bei der ersten Prüfung mit <see cref="Enabled"/> den Eintrag in der Registrierung an; kennt Windows die
    /// AUMID noch nicht (0x80070490), meldet es sie einmal still an und gilt bis zum echten Wert als verfügbar. Wirft nie.</summary>
    public bool Available
    {
        get
        {
            if (_disposed || !_enabled) return false;
            var now = Environment.TickCount64;
            if (_checked && now - _checkedAt < RecheckMilliseconds) return _available;
            _available = Check();
            _checked = true;
            _checkedAt = now;
            return _available;
        }
    }

    /// <summary>Zeigt <paramref name="content"/> (ersetzt einen gezeigten Toast mit gleichem Tag), nur wenn
    /// <see cref="Available"/>. Liefert true, wenn der Toast gezeigt wurde. Wirft nie.</summary>
    public bool Show(ToastContent content)
    {
        if (content is null) return false;
        var tag = content.Tag;
        if (string.IsNullOrEmpty(tag))
        {
            _log.Warn("Toast ohne Tag verworfen.");
            return false;
        }
        if (!Available || _notifier is not { } notifier) return false;

        using var section = UiActivity.Enter(UiSections.ToastShow);
        ToastNotification? toast = null;
        try
        {
            toast = new ToastNotification(BuildXml(content))
            {
                Tag = tag,
                Group = _group,
                SuppressPopup = content.SuppressPopup,
            };
            toast.Activated += _onActivated;
            toast.Failed += _onFailed;
            notifier.Show(toast);
        }
        catch (Exception ex)
        {
            // WinRT meldet Fehler als COMException u. a. (auch ein ungültiges Tag); der alte Toast bleibt gemerkt.
            if (toast is not null) Detach(toast);
            _log.Warn($"Toast nicht gezeigt: {tag} ({Describe(ex)}).");
            return false;
        }

        if (_shown.Remove(tag, out var replaced)) Detach(replaced);
        _shown[tag] = toast;
        _anyShown = true;
        _log.Info(content.SuppressPopup ? $"Toast gezeigt: {tag} (still)" : $"Toast gezeigt: {tag}");
        // War der Wert unbekannt, steht er jetzt bei Windows: die nächste Abfrage liest ihn sofort (Kopf, „Erste Anmeldung“).
        if (_settingUnknown) _checked = false;
        return true;
    }

    /// <summary>Nimmt den gezeigten Toast mit <paramref name="tag"/> aus der Mitteilungszentrale. Ein Tag, den dieser Dienst
    /// nicht (mehr) zeigt, und ein schon fehlender Toast bleiben still. Wirft nie.</summary>
    public void Remove(string tag)
    {
        if (string.IsNullOrEmpty(tag) || !_shown.Remove(tag, out var toast)) return;
        using var section = UiActivity.Enter(UiSections.ToastRemove);
        Detach(toast);
        try
        {
            ToastNotificationManager.History.Remove(tag, _group, ToastRegistration.AppId);
        }
        catch (Exception)
        {
            // Fehlt der Toast oder lehnt Windows ab: ohne Protokollrauschen.
            return;
        }
        _log.Info($"Toast entfernt: {tag}");
    }

    /// <summary>Nimmt alle Toasts der eigenen Gruppe (Prozessnummer) aus der Mitteilungszentrale; ohne gezeigten Toast seit
    /// dem letzten Aufruf ruft es kein WinRT. Wirft nie.</summary>
    public void RemoveAll()
    {
        using var section = UiActivity.Enter(UiSections.ToastRemove);
        DetachAll();
        if (!_anyShown) return;
        try
        {
            ToastNotificationManager.History.RemoveGroup(_group, ToastRegistration.AppId);
            _anyShown = false;
            _log.Info($"Toasts entfernt: alle (Gruppe {_group}).");
        }
        catch (Exception ex)
        {
            _log.Warn($"Toasts nicht entfernt (Gruppe {_group}; {Describe(ex)}).");
        }
    }

    /// <summary>Nimmt alle eigenen Toasts außer dem mit <paramref name="keepTag"/> aus der Mitteilungszentrale (einzeln, nicht per
    /// Gruppe); zeigt dieser Dienst keinen Toast mit diesem Tag, wirkt es wie <see cref="RemoveAll()"/>. Für das Schließen fürs
    /// Update: der Hinweis „wird aktualisiert“ soll bleiben. Wirft nie.</summary>
    public void RemoveAll(string keepTag)
    {
        if (string.IsNullOrEmpty(keepTag) || !_shown.ContainsKey(keepTag))
        {
            RemoveAll();
            return;
        }
        foreach (var tag in _shown.Keys.Where(t => !string.Equals(t, keepTag, StringComparison.Ordinal)).ToList())
            Remove(tag);
    }

    /// <summary>Meldet alle Ereignisse ab. Entfernt keine Toasts – das macht der Host vorher mit <see cref="RemoveAll"/>.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DetachAll();
        _notifier = null;
        Activated = null;
    }

    // ------------------------------------------------------------------ Prüfen (UI-Thread)

    /// <summary>Registrierung, dann die Einstellung von Windows lesen. Wirft nie.</summary>
    private bool Check()
    {
        using var section = UiActivity.Enter(UiSections.ToastCheck);
        if (!_registered)
        {
            if (_registrationFailed) return false;
            _registered = ToastRegistration.EnsureRegistered(_log);   // protokolliert Anlegen und Fehler selbst
            if (!_registered)
            {
                _registrationFailed = true;
                _notifier = null;
                return false;
            }
        }

        try
        {
            var notifier = ToastNotificationManager.CreateToastNotifier(ToastRegistration.AppId);
            if (!TryReadSetting(notifier, out var setting))
            {
                // 0x80070490: noch nie ein Toast dieser AUMID – einmal je Prozess still anmelden, dann neu lesen.
                if (!s_firstToastTried)
                {
                    s_firstToastTried = true;
                    ShowFirstToast(notifier);
                }
                if (!TryReadSetting(notifier, out setting))
                {
                    _notifier = notifier;
                    _settingUnknown = true;
                    Report("unbekannt (HRESULT 0x80070490; Toasts werden versucht)", warn: false);
                    return true;
                }
            }
            _notifier = notifier;
            _settingUnknown = false;
            Report(setting.ToString(), warn: false);
            return setting == NotificationSetting.Enabled;
        }
        catch (Exception ex)
        {
            _notifier = null;
            _settingUnknown = false;
            Report($"nicht prüfbar ({Describe(ex)})", warn: true);
            return false;
        }
    }

    /// <summary>Liest <c>Setting</c>; false nur bei 0x80070490 (noch kein Eintrag bei Windows), andere Ausnahmen gehen
    /// an <see cref="Check"/>.</summary>
    private static bool TryReadSetting(ToastNotifier notifier, out NotificationSetting setting)
    {
        try
        {
            setting = notifier.Setting;
            return true;
        }
        catch (Exception ex) when (ex.HResult == ErrorNotFound)
        {
            setting = default;
            return false;
        }
    }

    /// <summary>Stiller Toast der ersten Anmeldung wie im Windows Community Toolkit (Kopf, „Erste Anmeldung“): zeigen und
    /// sofort wieder entfernen; ohne Ereignisse, nicht in <see cref="_shown"/>, zählt nicht für <see cref="RemoveAll"/>.
    /// Wirft nie.</summary>
    private void ShowFirstToast(ToastNotifier notifier)
    {
        try
        {
            var toast = new ToastNotification(BuildXml(new ToastContent(FirstToastTag, ToastRegistration.DisplayName, null, "", true)))
            {
                Tag = FirstToastTag,
                Group = _group,
                SuppressPopup = true,
                ExpirationTime = DateTimeOffset.Now.AddSeconds(15),
            };
            notifier.Show(toast);
            _log.Info("Windows-Benachrichtigungen: erste Anmeldung mit stillem Toast.");
        }
        catch (Exception ex)
        {
            _log.Warn($"Windows-Benachrichtigungen: stiller Toast der ersten Anmeldung nicht gezeigt ({Describe(ex)}).");
            return;
        }

        try
        {
            ToastNotificationManager.History.Remove(FirstToastTag, _group, ToastRegistration.AppId);
        }
        catch (Exception)
        {
            // Bleibt höchstens bis ExpirationTime (15 s) still in der Mitteilungszentrale; kein Protokollrauschen.
        }
    }

    /// <summary>Protokolliert den Zustand nur bei der ersten Prüfung und bei einem Wechsel.</summary>
    private void Report(string state, bool warn)
    {
        if (string.Equals(state, _reported, StringComparison.Ordinal)) return;
        _reported = state;
        var line = $"Windows-Benachrichtigungen: {state}";
        if (warn) _log.Warn(line);
        else _log.Info(line);
    }

    // ------------------------------------------------------------------ Toast bauen

    /// <summary>XML des Toasts nur über die DOM-API: Texte als Textknoten, launch als Attribut, wenn gesetzt (Kopf, „Regeln“).</summary>
    private static Windows.Data.Xml.Dom.XmlDocument BuildXml(ToastContent content)
    {
        var doc = new Windows.Data.Xml.Dom.XmlDocument();
        var toast = doc.CreateElement("toast");
        // Echte Toasts tragen immer ToastLaunch.Build; nur der stille Toast der ersten Anmeldung kommt ohne launch aus.
        if (!string.IsNullOrEmpty(content.Launch)) toast.SetAttribute("launch", content.Launch);
        doc.AppendChild(toast);

        var visual = doc.CreateElement("visual");
        toast.AppendChild(visual);

        var binding = doc.CreateElement("binding");
        binding.SetAttribute("template", "ToastGeneric");
        visual.AppendChild(binding);

        binding.AppendChild(TextElement(doc, content.Title ?? ""));
        if (!string.IsNullOrEmpty(content.Body))
            binding.AppendChild(TextElement(doc, content.Body));
        return doc;
    }

    private static Windows.Data.Xml.Dom.XmlElement TextElement(Windows.Data.Xml.Dom.XmlDocument doc, string text)
    {
        var element = doc.CreateElement("text");
        element.AppendChild(doc.CreateTextNode(text));
        return element;
    }

    // ------------------------------------------------------------------ Ereignisse von WinRT (Thread-Pool)

    /// <summary>Klick: nur <c>Arguments</c> lesen, prüfen, über den Dispatcher melden. Wirft nie.</summary>
    private void OnActivated(ToastNotification sender, object args)
    {
        try
        {
            if (_disposed) return;
            var launch = (args as ToastActivatedEventArgs)?.Arguments;
            if (!ToastLaunch.TryParse(launch, out var pid, out var target) || pid != _pid)
            {
                _log.Info("Toast angeklickt: verworfen (fremdes oder ungültiges Ziel).");
                return;
            }
            _log.Info($"Toast angeklickt: {target.Kind}");
            _dispatcher.BeginInvoke(new Action(() => Raise(target)));
        }
        catch (Exception ex)
        {
            // Eine Ausnahme ginge sonst an WinRT zurück; Dispatcher beendet o. Ä.
            _log.Warn($"Toast angeklickt: nicht ausgewertet ({Describe(ex)}).");
        }
    }

    /// <summary>Ereignis auf dem UI-Thread; Fehler des Empfängers ins Protokoll (Muster Guarded). Wirft nie.</summary>
    private void Raise(ToastTarget target)
    {
        if (_disposed) return;
        try
        {
            Activated?.Invoke(target);
        }
        catch (Exception ex)
        {
            _log.Error($"Toast angeklickt: Fehler auf dem UI-Thread: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Windows konnte den Toast nicht zeigen (z. B. 0x803E0114 bei abgeschalteten Benachrichtigungen). Wirft nie.</summary>
    private void OnFailed(ToastNotification sender, ToastFailedEventArgs args)
    {
        try
        {
            var code = args?.ErrorCode?.HResult ?? 0;
            string tag;
            try { tag = sender?.Tag ?? ""; }
            catch (Exception) { tag = ""; }
            _log.Warn(string.Create(CultureInfo.InvariantCulture, $"Toast gescheitert: 0x{code:X8} ({tag})"));
        }
        catch (Exception)
        {
            // Bewusst alles: nichts darf an WinRT zurückgehen.
        }
    }

    // ------------------------------------------------------------------ Hilfen

    private void Detach(ToastNotification toast)
    {
        try
        {
            toast.Activated -= _onActivated;
            toast.Failed -= _onFailed;
        }
        catch (Exception)
        {
            // WinRT-Objekt nicht mehr erreichbar: nichts mehr abzumelden.
        }
    }

    private void DetachAll()
    {
        foreach (var toast in _shown.Values) Detach(toast);
        _shown.Clear();
    }

    private static string Describe(Exception ex) => $"{ex.GetType().Name}, HRESULT 0x{ex.HResult:X8}";
}
