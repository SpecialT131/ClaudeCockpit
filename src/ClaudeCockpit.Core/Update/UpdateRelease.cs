// UpdateRelease.cs – Wertet die JSON-Antwort von GitHub „releases/latest“ aus
// Zweck: Evaluate prüft der Reihe nach (die erste Prüfung, die scheitert, liefert den Grund): Form des JSON, draft,
//        prerelease, Tag, Version neuer als die installierte, genau ein Asset, sein Name, seine Größe, seine Adresse, die
//        Zeilen „SHA-256“/„Signatur“ in den Notizen, der `digest` des Assets, die Signatur über das Manifest. Verglichen werden drei Versionsteile. Keine
//        Ausnahme verlässt Evaluate, gleich welcher Text übergeben wird (null, abgeschnitten, zu tief, falsche Typen).
//        Nur JsonDocument, keine Reflection (AOT). Die Felder des Ergebnisses je Stufe stehen in UpdateOffer.
//        Rein: kein Netz, keine Datei, keine Uhr.
// Stand: 2026-12-17
using System.Text.Json;

namespace ClaudeCockpit.Core.Update;

public static class UpdateRelease
{
    public const long MinAssetSize = 1_048_576;      // 1 MiB
    public const long MaxAssetSize = 524_288_000;    // 500 MiB

    private const string DigestPrefix = "sha256:";
    private const int Sha256HexLength = 64;

    public static UpdateOffer Evaluate(string json, UpdateVersion installed, IReadOnlyList<UpdateKey> keys,
        UpdateUrlPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(policy);
        if (json is null) return Bad(UpdateOfferReason.BadJson);
        try
        {
            using var doc = JsonDocument.Parse(json);   // Standardtiefe 64: tiefer wirft JsonException
            return EvaluateRoot(doc.RootElement, installed, keys, policy);
        }
        catch (JsonException) { return Bad(UpdateOfferReason.BadJson); }
        catch (InvalidOperationException) { return Bad(UpdateOfferReason.BadJson); }   // z. B. ungepaarter Surrogat
        catch (ArgumentException) { return Bad(UpdateOfferReason.BadJson); }
    }

    private static UpdateOffer EvaluateRoot(JsonElement root, UpdateVersion installed, IReadOnlyList<UpdateKey> keys,
        UpdateUrlPolicy policy)
    {
        if (root.ValueKind != JsonValueKind.Object) return Bad(UpdateOfferReason.BadJson);

        // 1. Form. Auszug und Seite der Fassung stehen für jedes Ergebnis ab hier fest.
        var bodyOk = TryString(root, "body", allowNull: true, out var body);
        var excerpt = bodyOk && body is not null ? UpdateNotes.Excerpt(body) : "";
        var page = ReleasePage(root, policy);

        UpdateNotesLines? foundLines = null;

        UpdateOffer Result(UpdateOfferKind kind, UpdateOfferReason reason, UpdateVersion? version = null,
            UpdateManifest? manifest = null, Uri? download = null)
            => new(kind, reason, version, manifest, download, page, excerpt, foundLines);

        if (!bodyOk
            || !TryBool(root, "draft", out var draft)
            || !TryBool(root, "prerelease", out var prerelease)
            || !TryString(root, "tag_name", allowNull: false, out var tag)
            || !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array
            || !AssetsWellFormed(assets))
            return Result(UpdateOfferKind.None, UpdateOfferReason.BadJson);

        // 2. draft, prerelease
        if (draft) return Result(UpdateOfferKind.None, UpdateOfferReason.Draft);
        if (prerelease) return Result(UpdateOfferKind.None, UpdateOfferReason.Prerelease);

        // 3. Tag
        if (!UpdateVersion.TryParseTag(tag, out var version)) return Result(UpdateOfferKind.None, UpdateOfferReason.BadTag);

        // 4. Neuer als die installierte Version
        if (version <= installed) return Result(UpdateOfferKind.None, UpdateOfferReason.NotNewer, version);

        // 5. Genau ein Asset mit dem erwarteten Namen, in der erlaubten Größe, mit erlaubter Adresse
        if (assets.GetArrayLength() != 1) return Result(UpdateOfferKind.None, UpdateOfferReason.AssetCount, version);
        var asset = assets[0];
        var fileName = ExpectedFileName(version);
        TryString(asset, "name", allowNull: false, out var name);
        if (!string.Equals(name, fileName, StringComparison.Ordinal))
            return Result(UpdateOfferKind.None, UpdateOfferReason.AssetName, version);

        asset.GetProperty("size").TryGetInt64(out var size);   // Form ist in AssetsWellFormed geprüft
        if (size < MinAssetSize || size > MaxAssetSize)
            return Result(UpdateOfferKind.None, UpdateOfferReason.AssetSize, version);

        TryString(asset, "browser_download_url", allowNull: false, out var url);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var download) || !policy.AllowsDownload(download))
            return Result(UpdateOfferKind.None, UpdateOfferReason.AssetUrl, version);

        // 6. Zeilen in den Notizen
        var lines = UpdateNotes.FindLines(body, fileName);
        if (lines is null) return Result(UpdateOfferKind.None, UpdateOfferReason.NotesLines, version, null, download);

        foundLines = lines;
        var manifest = new UpdateManifest(version, fileName, size, lines.Sha256Hex.ToLowerInvariant());

        // 7. digest des Assets (nur wenn vorhanden und von der erwarteten Form)
        if (DigestHex(asset) is { } digest
            && !string.Equals(digest, lines.Sha256Hex, StringComparison.OrdinalIgnoreCase))
            return Result(UpdateOfferKind.Untrusted, UpdateOfferReason.DigestMismatch, version, manifest, download);

        // 8. Signatur
        switch (UpdateSignature.Verify(manifest, lines.KeyId, lines.SignatureBase64, keys))
        {
            case UpdateSignatureResult.Valid:
                return Result(UpdateOfferKind.Available, UpdateOfferReason.None, version, manifest, download);
            case UpdateSignatureResult.UnknownKey:
                return Result(UpdateOfferKind.Untrusted, UpdateOfferReason.UnknownKey, version, manifest, download);
            default:
                return Result(UpdateOfferKind.Untrusted, UpdateOfferReason.BadSignature, version, manifest, download);
        }
    }

    private static string ExpectedFileName(UpdateVersion version) => UpdateManifest.ExpectedFileName(version);

    private static UpdateOffer Bad(UpdateOfferReason reason)
        => new(UpdateOfferKind.None, reason, null, null, null, null, "");

    private static bool AssetsWellFormed(JsonElement assets)
    {
        foreach (var a in assets.EnumerateArray())
        {
            if (a.ValueKind != JsonValueKind.Object
                || !TryString(a, "name", allowNull: false, out _)
                || !TryString(a, "browser_download_url", allowNull: false, out _)
                || !a.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number
                || !size.TryGetInt64(out _))
                return false;
        }
        return true;
    }

    private static bool TryBool(JsonElement obj, string property, out bool value)
    {
        value = false;
        if (!obj.TryGetProperty(property, out var p)) return false;
        if (p.ValueKind == JsonValueKind.True) { value = true; return true; }
        return p.ValueKind == JsonValueKind.False;
    }

    private static bool TryString(JsonElement obj, string property, bool allowNull, out string? value)
    {
        value = null;
        if (!obj.TryGetProperty(property, out var p)) return false;
        if (p.ValueKind == JsonValueKind.Null) return allowNull;
        if (p.ValueKind != JsonValueKind.String) return false;
        value = p.GetString();
        return value is not null;
    }

    /// <summary>html_url, wenn es eine erlaubte absolute Adresse ist; fehlt oder passt es nicht, null (kein Fehler).</summary>
    private static Uri? ReleasePage(JsonElement root, UpdateUrlPolicy policy)
    {
        try
        {
            return TryString(root, "html_url", allowNull: false, out var s)
                && Uri.TryCreate(s, UriKind.Absolute, out var uri) && policy.AllowsReleasePage(uri)
                ? uri : null;
        }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>Das Hex hinter „sha256:“, wenn `digest` ein String dieser Form ist; sonst null (gilt als nicht vorhanden).</summary>
    private static string? DigestHex(JsonElement asset)
    {
        if (!TryString(asset, "digest", allowNull: false, out var d) || d is null) return null;
        if (!d.StartsWith(DigestPrefix, StringComparison.Ordinal) || d.Length != DigestPrefix.Length + Sha256HexLength)
            return null;
        var hex = d[DigestPrefix.Length..];
        foreach (var c in hex)
            if (!char.IsAsciiHexDigit(c)) return null;
        return hex;
    }
}
