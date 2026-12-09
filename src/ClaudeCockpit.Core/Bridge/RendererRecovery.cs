// RendererRecovery.cs – entscheidet, ob und wann die Oberfläche nach einem Absturz des WebView2-Renderers neu geladen wird
// Stand: 2026-11-03
namespace ClaudeCockpit.Core.Bridge;

public sealed class RendererRecovery(TimeSpan minInterval)
{
    /// <summary>Standard-Sperrzeit zwischen zwei automatischen Neuladungen.</summary>
    public static readonly TimeSpan DefaultMinInterval = TimeSpan.FromSeconds(30);

    private TimeSpan? _lastReload;

    public RendererRecovery() : this(DefaultMinInterval)
    {
    }

    /// <summary>true, wenn jetzt neu geladen werden soll; merkt sich dann <paramref name="now"/>.</summary>
    public bool TryBeginReload(TimeSpan now)
    {
        if (_lastReload is { } last && now - last < minInterval)
            return false;
        _lastReload = now;
        return true;
    }

    /// <summary>Wie lange ein Neuladen ab <paramref name="now"/> noch gesperrt ist; <see cref="TimeSpan.Zero"/> = jetzt erlaubt.</summary>
    public TimeSpan RemainingBlock(TimeSpan now) =>
        _lastReload is { } last && now - last < minInterval ? minInterval - (now - last) : TimeSpan.Zero;
}
