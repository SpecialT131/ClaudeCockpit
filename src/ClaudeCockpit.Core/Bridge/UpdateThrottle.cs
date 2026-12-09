// UpdateThrottle.cs – Drossel für Nachrichten an die Oberfläche: höchstens eine je Mindestabstand
// Stand: 2026-10-24
namespace ClaudeCockpit.Core.Bridge;

public sealed class UpdateThrottle(TimeSpan minInterval)
{
    /// <summary>250 ms = höchstens 4 Nachrichten je Sekunde.</summary>
    public static readonly TimeSpan Default = TimeSpan.FromMilliseconds(250);

    private TimeSpan? _lastSent;

    /// <summary>true, wenn noch nie gesendet wurde oder seit dem letzten Senden mindestens der Mindestabstand vergangen ist.</summary>
    public bool IsDue(TimeSpan now) => _lastSent is not { } last || now - last >= minInterval;

    /// <summary>Merkt <paramref name="now"/> als Zeit des letzten Sendens.</summary>
    public void MarkSent(TimeSpan now) => _lastSent = now;

    /// <summary>Vergisst das letzte Senden: Der nächste Aufruf von <see cref="IsDue"/> ist fällig.</summary>
    public void Reset() => _lastSent = null;
}
