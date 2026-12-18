// UpdateStateStore.cs – state.json lesen, schreiben, bereinigen, unter Mutex ändern
// Zweck: Der Stand liegt in UpdatePaths.StateFile, schema = 1. Ohne
//        Reflection (AOT): lesen mit JsonDocument, schreiben mit Utf8JsonWriter.
// Stand: 2026-12-17
using System.Globalization;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Update;

public static class UpdateStateStore
{
    public const int Schema = 1;

    private static readonly TimeSpan MutexWait = TimeSpan.FromSeconds(2);

    public static string Serialize(UpdateState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("schema", Schema);
            w.WriteString("phase", Camel(state.Phase));
            if (state.LastCheck is { } lc)
            {
                w.WriteStartObject("lastCheck");
                w.WriteString("at", lc.At.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                w.WriteString("outcome", Camel(lc.Outcome));
                if (lc.HttpStatus is { } hs) w.WriteNumber("httpStatus", hs);
                w.WriteEndObject();
            }
            if (state.Offer is { } o)
            {
                w.WriteStartObject("offer");
                w.WriteString("version", o.Manifest.Version.ToString());
                w.WriteString("file", o.Manifest.FileName);
                w.WriteNumber("size", o.Manifest.Size);
                w.WriteString("sha256", o.Manifest.Sha256Hex);
                w.WriteString("keyId", o.KeyId);
                w.WriteString("signature", o.SignatureBase64);
                w.WriteString("excerpt", o.Excerpt);
                if (o.ReleasePage is { } rp) w.WriteString("releasePage", rp.AbsoluteUri);
                w.WriteEndObject();
            }
            if (state.Untrusted is { } u)
            {
                w.WriteStartObject("untrusted");
                w.WriteString("version", u.Version.ToString());
                w.WriteString("reason", Camel(u.Reason));
                w.WriteEndObject();
            }
            if (state.Downloader is { } d)
            {
                w.WriteStartObject("downloader");
                w.WriteNumber("pid", d.Pid);
                w.WriteNumber("startedMs", d.StartedMs);
                w.WriteEndObject();
            }
            if (state.Failures is { } f)
            {
                w.WriteStartObject("failures");
                w.WriteString("version", f.Version.ToString());
                w.WriteNumber("count", f.Count);
                w.WriteEndObject();
            }
            if (state.NotifiedVersion is { } nv) w.WriteString("notifiedVersion", nv.ToString());
            if (state.Installer is { } ins) WriteRef(w, "installer", ins);
            if (state.LastInstall is { } li)
            {
                w.WriteStartObject("lastInstall");
                w.WriteString("version", li.Version.ToString());
                w.WriteString("outcome", Camel(li.Outcome));
                w.WriteString("reason", Camel(li.Reason));
                if (li.ExitCode is { } ec) w.WriteNumber("exitCode", ec); else w.WriteNull("exitCode");
                w.WriteString("at", li.At.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                if (li.Detail is { } det) w.WriteString("detail", det); else w.WriteNull("detail");
                if (li.ReleasePage is { } lrp) w.WriteString("releasePage", lrp.AbsoluteUri); else w.WriteNull("releasePage");
                w.WriteBoolean("reopening", li.Reopening);
                if (li.Helper is { } hp) WriteRef(w, "helper", hp);
                if (li.ShowBy is { } sb) WriteRef(w, "showBy", sb);
                w.WriteBoolean("shown", li.Shown);
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static UpdateStateRead Parse(string? json)
    {
        var empty = new UpdateStateRead(UpdateState.Empty, false);
        if (string.IsNullOrEmpty(json)) return empty;
        if (json[0] == '\uFEFF') json = json[1..];
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return empty;
            if (!root.TryGetProperty("schema", out var sch) || sch.ValueKind != JsonValueKind.Number
                || !sch.TryGetInt64(out var schema) || schema < 1) return empty;

            var phase = EnumOf<UpdatePhase>(root, "phase") ?? UpdatePhase.None;
            var lastCheck = ParseLastCheck(root);
            var offer = ParseOffer(root);
            var untrusted = ParseUntrusted(root);
            var downloader = ParseDownloader(root);
            var failures = ParseFailures(root);
            var notified = VersionOf(root, "notifiedVersion");
            var installer = ParseRef(root, "installer");
            var lastInstall = ParseLastInstall(root);

            var consistent = phase switch
            {
                UpdatePhase.Ready => offer is not null,
                UpdatePhase.Downloading => offer is not null && downloader is not null,
                UpdatePhase.Untrusted => untrusted is not null,
                UpdatePhase.WaitingIdle => offer is not null,
                UpdatePhase.Installing => offer is not null,
                _ => true,
            };
            if (!consistent) phase = UpdatePhase.None;
            else if (phase == UpdatePhase.Installing && installer is null) phase = UpdatePhase.Ready;   // ohne Installer nie „installing“
            return new UpdateStateRead(new UpdateState(phase, lastCheck, offer, untrusted, downloader, failures, notified,
                    installer, lastInstall),
                schema > Schema);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            return empty;
        }
    }

    public static UpdateStateRead Read(UpdatePaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        byte[] raw;
        try
        {
            using var stream = new FileStream(paths.StateFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > CockpitStatusStore.MaxBytes) return new UpdateStateRead(UpdateState.Empty, true);
            raw = new byte[stream.Length];
            stream.ReadExactly(raw);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new UpdateStateRead(UpdateState.Empty, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException
                                      or System.Security.SecurityException)
        {
            return new UpdateStateRead(UpdateState.Empty, true);   // nicht lesbar: nie überschreiben
        }
        try
        {
            return Parse(new UTF8Encoding(false, true).GetString(CockpitStatusStore.WithoutBom(raw)));
        }
        catch (ArgumentException)
        {
            return new UpdateStateRead(UpdateState.Empty, false);   // ungültiges UTF-8
        }
    }

    /// <summary>Räumt einen gelesenen Stand auf. <c>LastCheck</c> und <c>NotifiedVersion</c> bleiben immer.</summary>
    public static UpdateState Normalize(UpdateState state, UpdateVersion installed, Func<int, long, bool> isAlive,
        Func<string, bool> fileExists, UpdatePaths paths, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(isAlive);
        ArgumentNullException.ThrowIfNull(fileExists);
        ArgumentNullException.ThrowIfNull(paths);
        var s = state;
        if (s.Offer is { } offer && offer.Manifest.Version <= installed)
            s = s with
            {
                Offer = null, Downloader = null, Installer = null,
                Phase = s.Phase is UpdatePhase.Ready or UpdatePhase.Downloading or UpdatePhase.WaitingIdle or UpdatePhase.Installing
                    ? UpdatePhase.None : s.Phase,
            };
        if (s.Untrusted is { } u && u.Version <= installed)
            s = s with { Untrusted = null, Phase = s.Phase == UpdatePhase.Untrusted ? UpdatePhase.None : s.Phase };
        if (s.Phase == UpdatePhase.Installing && s.Offer is { } installing
            && (s.Installer is null || !isAlive(s.Installer.Pid, s.Installer.StartedMs)))
            s = s with
            {
                Phase = UpdatePhase.Ready, Installer = null,
                LastInstall = new UpdateInstallResult(installing.Manifest.Version, UpdateInstallOutcome.Failed,
                    UpdateInstallReason.HelperGone, null, now, ReleasePage: installing.ReleasePage),
            };
        if (s.Phase == UpdatePhase.WaitingIdle && (s.Offer is null || !fileExists(paths.SetupFile(s.Offer.Manifest.Version))))
            s = s with { Phase = UpdatePhase.None, Offer = null };
        if (s.Phase == UpdatePhase.Ready && (s.Offer is null || !fileExists(paths.SetupFile(s.Offer.Manifest.Version))))
            s = s with { Phase = UpdatePhase.None, Offer = null };
        if (s.Phase == UpdatePhase.Downloading && (s.Downloader is null || !isAlive(s.Downloader.Pid, s.Downloader.StartedMs)))
            s = s with { Phase = UpdatePhase.None, Offer = null, Downloader = null };
        if (s.Failures is { } f && f.Version <= installed) s = s with { Failures = null };
        return s;
    }

    public static bool TryChange(UpdatePaths paths, Func<UpdateState, UpdateState> change, out UpdateState result)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(change);
        result = UpdateState.Empty;
        Mutex? mutex = null;
        var acquired = false;
        try
        {
            mutex = new Mutex(false, paths.StateMutexName);
            try
            {
                acquired = mutex.WaitOne(MutexWait);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }
            if (!acquired) return false;

            var current = Read(paths);
            result = current.State;
            if (current.ReadOnly) return false;
            var next = change(current.State);
            if (next == current.State) return true;
            var bytes = new UTF8Encoding(false).GetBytes(Serialize(next));
            if (bytes.Length > CockpitStatusStore.MaxBytes) return false;
            if (!CockpitStatusStore.TryWriteAtomic(paths.StateFile, bytes)) return false;
            result = next;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException
                                      or ApplicationException)
        {
            return false;
        }
        finally
        {
            if (acquired) mutex!.ReleaseMutex();
            mutex?.Dispose();
        }
    }

    private static UpdateCheckInfo? ParseLastCheck(JsonElement root)
    {
        if (!Obj(root, "lastCheck", out var o)) return null;
        if (!Str(o, "at", out var at) || !DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal, out var when)) return null;
        if (EnumOf<UpdateCheckOutcome>(o, "outcome") is not { } outcome) return null;
        int? status = null;
        if (o.TryGetProperty("httpStatus", out var hs))
        {
            if (hs.ValueKind != JsonValueKind.Number || !hs.TryGetInt32(out var code)) return null;
            status = code;
        }
        return new UpdateCheckInfo(when.ToUniversalTime(), outcome, status);
    }

    private static UpdateOfferInfo? ParseOffer(JsonElement root)
    {
        if (!Obj(root, "offer", out var o)) return null;
        if (VersionOf(o, "version") is not { } version) return null;
        if (!Str(o, "file", out var file) || file != UpdateManifest.ExpectedFileName(version)) return null;
        if (!o.TryGetProperty("size", out var sz) || sz.ValueKind != JsonValueKind.Number || !sz.TryGetInt64(out var size)
            || size < UpdateRelease.MinAssetSize || size > UpdateRelease.MaxAssetSize) return null;
        if (!Str(o, "sha256", out var sha) || !IsLowerHex(sha, 64)) return null;
        if (!Str(o, "keyId", out var keyId) || !IsLowerHex(keyId, 16)) return null;
        if (!Str(o, "signature", out var sig) || sig.Length == 0) return null;
        var excerpt = Str(o, "excerpt", out var ex) ? ex : "";
        Uri? page = null;
        if (Str(o, "releasePage", out var rp) && Uri.TryCreate(rp, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            page = uri;
        return new UpdateOfferInfo(new UpdateManifest(version, file, size, sha), keyId, sig, excerpt, page);
    }

    private static UpdateUntrusted? ParseUntrusted(JsonElement root)
    {
        if (!Obj(root, "untrusted", out var o)) return null;
        if (VersionOf(o, "version") is not { } v || EnumOf<UpdateOfferReason>(o, "reason") is not { } r) return null;
        return new UpdateUntrusted(v, r);
    }

    private static UpdateDownloader? ParseDownloader(JsonElement root)
    {
        if (!Obj(root, "downloader", out var o)) return null;
        if (!o.TryGetProperty("pid", out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out var pid) || pid <= 0
            || !o.TryGetProperty("startedMs", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt64(out var ms) || ms < 0)
            return null;
        return new UpdateDownloader(pid, ms);
    }

    private static void WriteRef(Utf8JsonWriter w, string name, UpdateProcessRef r)
    {
        w.WriteStartObject(name);
        w.WriteNumber("pid", r.Pid);
        w.WriteNumber("startedMs", r.StartedMs);
        w.WriteEndObject();
    }

    private static UpdateProcessRef? ParseRef(JsonElement parent, string name)
    {
        if (!Obj(parent, name, out var o)) return null;
        if (!o.TryGetProperty("pid", out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out var pid) || pid <= 0
            || !o.TryGetProperty("startedMs", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt64(out var ms) || ms < 0)
            return null;
        return new UpdateProcessRef(pid, ms);
    }

    private static UpdateInstallResult? ParseLastInstall(JsonElement root)
    {
        if (!Obj(root, "lastInstall", out var o)) return null;
        if (VersionOf(o, "version") is not { } version || EnumOf<UpdateInstallOutcome>(o, "outcome") is not { } outcome) return null;
        if (!Str(o, "at", out var at) || !DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal, out var when)) return null;
        var reason = EnumOf<UpdateInstallReason>(o, "reason") ?? UpdateInstallReason.Unknown;
        int? exit = null;
        if (o.TryGetProperty("exitCode", out var ec) && ec.ValueKind == JsonValueKind.Number && ec.TryGetInt32(out var code)) exit = code;
        string? detail = Str(o, "detail", out var det) ? det : null;
        Uri? page = null;
        if (Str(o, "releasePage", out var rp) && Uri.TryCreate(rp, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            page = uri;
        var reopening = o.TryGetProperty("reopening", out var ro) && ro.ValueKind == JsonValueKind.True;
        var shown = o.TryGetProperty("shown", out var sh) && sh.ValueKind == JsonValueKind.True;
        return new UpdateInstallResult(version, outcome, reason, exit, when.ToUniversalTime(), detail, page, reopening,
            ParseRef(o, "helper"), ParseRef(o, "showBy"), shown);
    }

    private static UpdateFailures? ParseFailures(JsonElement root)
    {
        if (!Obj(root, "failures", out var o)) return null;
        if (VersionOf(o, "version") is not { } v
            || !o.TryGetProperty("count", out var c) || c.ValueKind != JsonValueKind.Number || !c.TryGetInt32(out var count) || count < 0)
            return null;
        return new UpdateFailures(v, count);
    }

    private static bool Obj(JsonElement parent, string name, out JsonElement value) =>
        parent.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;

    private static bool Str(JsonElement parent, string name, out string value)
    {
        value = "";
        if (!parent.TryGetProperty(name, out var e) || e.ValueKind != JsonValueKind.String) return false;
        value = e.GetString() ?? "";
        return true;
    }

    private static UpdateVersion? VersionOf(JsonElement parent, string name) =>
        Str(parent, name, out var text) && UpdateVersion.TryParse(text, out var v) ? v : null;

    private static T? EnumOf<T>(JsonElement parent, string name) where T : struct, Enum
    {
        if (!Str(parent, name, out var text)) return null;
        foreach (var value in Enum.GetValues<T>())
            if (string.Equals(Camel(value), text, StringComparison.Ordinal)) return value;
        return null;
    }

    private static string Camel<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    private static bool IsLowerHex(string text, int length) =>
        text.Length == length && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
