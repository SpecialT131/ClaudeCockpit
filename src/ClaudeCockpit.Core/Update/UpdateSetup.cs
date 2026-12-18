// UpdateSetup.cs – Ob ein Prozess nach Updates sucht und gegen welchen Feed, welche Schlüssel und welchen Ordner
// Stand: 2026-12-17
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Update;

public enum UpdateDisabledReason { None, TestOptions, NotInstalled }

public sealed record UpdateSetup(UpdateDisabledReason Disabled, UpdateUrlPolicy? Policy, IReadOnlyList<UpdateKey> Keys, UpdatePaths? Paths)
{
    public bool Enabled => Disabled == UpdateDisabledReason.None;

    public static UpdateSetup Decide(LaunchOptions options, string? processPath, Func<string, string?> installLocation, string localAppData)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(installLocation);
        ArgumentNullException.ThrowIfNull(localAppData);

        var feed = options.UpdateFeed;
        if (feed is null && options.HasTestOptions) return Off(UpdateDisabledReason.TestOptions);

        var places = new List<string?> { installLocation(UpdateInstallation.AppId) };
        if (feed is not null) places.Add(installLocation(UpdateInstallation.TestAppId));
        if (!UpdateInstallation.IsInstalledCopy(processPath, places)) return Off(UpdateDisabledReason.NotInstalled);

        UpdateUrlPolicy policy = UpdateUrlPolicy.GitHub;
        if (feed is not null && !UpdateUrlPolicy.TryCreateTestFeed(feed, out policy!)) return Off(UpdateDisabledReason.TestOptions);

        IReadOnlyList<UpdateKey> keys = options.UpdateKey is { } key
            ? [new UpdateKey("test", Convert.FromBase64String(key))]
            : UpdateKeys.BuiltIn;
        // Mit Feed nie der echte Ordner: fehlt der Prüf-Ordner (Parse verlangt ihn), prüft der Prozess nicht.
        if (feed is not null && options.UpdateData is null) return Off(UpdateDisabledReason.TestOptions);
        var paths = options.UpdateData is { } data && feed is not null
            ? UpdatePaths.ForTestData(data)
            : UpdatePaths.Default(localAppData);
        return new UpdateSetup(UpdateDisabledReason.None, policy, keys, paths);
    }

    private static UpdateSetup Off(UpdateDisabledReason reason) => new(reason, null, [], null);
}
