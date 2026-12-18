// UpdateHelperArgs.cs – Befehlszeile des Hilfsprogramms cockpit-update.exe
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Update;

public sealed record UpdateHelperArgs(string Setup, UpdateVersion Version, string App, string? Data, byte[]? Key, string? CockpitsDir)
{
    private const string AppFileName = "ClaudeCockpit.exe";

    /// <summary>Die Befehlszeile als Liste; <c>--key</c> nur zusammen mit <c>--data</c>.</summary>
    public IReadOnlyList<string> ToArguments()
    {
        var list = new List<string> { "--setup", Setup, "--version", Version.ToString(), "--app", App };
        if (Data is not null)
        {
            list.Add("--data");
            list.Add(Data);
            if (Key is not null)
            {
                list.Add("--key");
                list.Add(Convert.ToBase64String(Key));
            }
        }
        if (CockpitsDir is not null)
        {
            list.Add("--cockpits");
            list.Add(CockpitsDir);
        }
        return list.AsReadOnly();
    }

    /// <summary>Liest die Befehlszeile; bei einem Fehler null und eine knappe Beschreibung in <paramref name="error"/>.</summary>
    public static UpdateHelperArgs? Parse(IReadOnlyList<string> args, out string? error)
    {
        ArgumentNullException.ThrowIfNull(args);
        error = null;
        string? setup = null, app = null, data = null, cockpits = null, versionText = null, keyText = null;
        for (var i = 0; i < args.Count; i += 2)
        {
            var name = args[i];
            if (i + 1 >= args.Count) return Fail(out error, "Wert fehlt für " + name); // de: Protokoll
            var value = args[i + 1];
            ref var slot = ref Slot(name, ref setup, ref app, ref data, ref cockpits, ref versionText, ref keyText, out var known);
            if (!known) return Fail(out error, "Unbekannte Option " + name);
            if (slot is not null) return Fail(out error, "Option doppelt: " + name);
            slot = value;
        }
        if (setup is null || app is null || versionText is null) return Fail(out error, "--setup, --version und --app sind nötig"); // de: Protokoll
        if (!UpdateVersion.TryParse(versionText, out var version) || version.ToString() != versionText)
            return Fail(out error, "--version muss x.y.z sein");
        foreach (var (opt, path) in new[] { ("--setup", setup), ("--app", app), ("--data", data), ("--cockpits", cockpits) })
            if (path is not null && !Path.IsPathFullyQualified(path)) return Fail(out error, opt + " muss ein voller Pfad sein"); // de: Protokoll
        if (!app.EndsWith(@"\" + AppFileName, StringComparison.OrdinalIgnoreCase)) return Fail(out error, "--app muss auf " + AppFileName + " enden"); // de: Protokoll
        byte[]? key = null;
        if (keyText is not null)
        {
            if (data is null) return Fail(out error, "--key gilt nur mit --data"); // de: Protokoll
            try
            {
                key = Convert.FromBase64String(keyText);
            }
            catch (FormatException)
            {
                return Fail(out error, "--key ist kein Base64"); // de: Protokoll
            }
        }
        return new UpdateHelperArgs(setup, version, app, data, key, cockpits);
    }

    private static ref string? Slot(string name, ref string? setup, ref string? app, ref string? data, ref string? cockpits,
        ref string? version, ref string? key, out bool known)
    {
        known = true;
        switch (name)
        {
            case "--setup": return ref setup;
            case "--app": return ref app;
            case "--data": return ref data;
            case "--cockpits": return ref cockpits;
            case "--version": return ref version;
            case "--key": return ref key;
            default:
                known = false;
                return ref setup;
        }
    }

    private static UpdateHelperArgs? Fail(out string? error, string message)
    {
        error = message;
        return null;
    }
}
