// UpdateReleaseTests.cs – Tests zu UpdateRelease.Evaluate: jede Prüfung der Tabelle mit
//                         Grund und Art, die Felder je Stufe, der Vergleich mit `digest`,
//                         unerwartete JSON-Formen ohne Ausnahme und gleiche Version.
//                         Antworten werden mit System.Text.Json.Nodes erfunden, nie echte Daten; signiert wird mit einem im
//                         Test erzeugten Schlüssel (UpdateKeys.BuiltIn bleibt außen vor).
// Stand: 2026-12-17
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateReleaseTests : IDisposable
{
    private const string Tag = "v1.5.1";
    private const string File = "ClaudeCockpit-Setup-1.5.1.exe";
    private const string Page = "https://github.com/SpecialT131/ClaudeCockpit/releases/tag/v1.5.1";
    private const string Download = "https://github.com/SpecialT131/ClaudeCockpit/releases/download/v1.5.1/" + File;
    private const long Size = 55_603_427;

    private static readonly UpdateVersion Installed = new(1, 5, 0);
    private static readonly UpdateVersion V151 = new(1, 5, 1);
    private static readonly string HashLower = Convert.ToHexStringLower(SHA256.HashData([1, 2, 3]));

    private readonly ECDsa _ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly UpdateKey _key;

    public UpdateReleaseTests() => _key = new UpdateKey("test", _ecdsa.ExportSubjectPublicKeyInfo());

    public void Dispose() => _ecdsa.Dispose();

    private IReadOnlyList<UpdateKey> Keys => [_key];

    private string Notes(string? hex = null, string? keyId = null, string? signature = null, UpdateManifest? manifest = null)
    {
        manifest ??= new UpdateManifest(V151, File, Size, HashLower);
        var sig = signature ?? Convert.ToBase64String(_ecdsa.SignData(manifest.ToBytes(), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        // Wie in der echten Antwort: Hex der SHA-Zeile groß, der Text endet mit "\n".
        return "Neue Funktionen im Update.\nZweite Zeile.\n\nSHA-256 " + File + ": " + (hex ?? HashLower.ToUpperInvariant())
             + "\nSignatur " + File + ": " + (keyId ?? _key.Id) + " " + sig + "\n";
    }

    private JsonObject Release(Action<JsonObject>? change = null, Action<JsonObject>? asset = null)
    {
        var a = new JsonObject
        {
            ["name"] = File,
            ["size"] = Size,
            ["browser_download_url"] = Download,
            ["digest"] = "sha256:" + HashLower,
        };
        asset?.Invoke(a);
        var root = new JsonObject
        {
            ["tag_name"] = Tag,
            ["draft"] = false,
            ["prerelease"] = false,
            ["html_url"] = Page,
            ["body"] = Notes(),
            ["assets"] = new JsonArray(a),
        };
        change?.Invoke(root);
        return root;
    }

    private UpdateOffer Eval(JsonObject json, UpdateVersion? installed = null, UpdateUrlPolicy? policy = null)
        => UpdateRelease.Evaluate(json.ToJsonString(), installed ?? Installed, Keys, policy ?? UpdateUrlPolicy.GitHub);

    private static void AssertNone(UpdateOffer o, UpdateOfferReason reason)
    {
        Assert.Equal(UpdateOfferKind.None, o.Kind);
        Assert.Equal(reason, o.Reason);
    }

    [Fact]
    public void Gueltig_ergibt_Available()
    {
        var o = Eval(Release());
        Assert.Equal(UpdateOfferKind.Available, o.Kind);
        Assert.Equal(UpdateOfferReason.None, o.Reason);
        Assert.Equal(V151, o.Version);
        Assert.Equal(new UpdateManifest(V151, File, Size, HashLower), o.Manifest);
        Assert.Equal(new Uri(Download), o.DownloadUri);
        Assert.Equal(new Uri(Page), o.ReleasePage);
        Assert.Equal("Neue Funktionen im Update. Zweite Zeile.", o.Excerpt);
        Assert.Equal(_key.Id, o.Lines!.KeyId);
    }

    [Fact]
    public void Draft_und_Prerelease()
    {
        AssertNone(Eval(Release(r => r["draft"] = true)), UpdateOfferReason.Draft);
        AssertNone(Eval(Release(r => r["prerelease"] = true)), UpdateOfferReason.Prerelease);
    }

    [Theory]
    [InlineData("v1.5.1-rc1")]
    [InlineData("1.5.1")]
    [InlineData("v1.5")]
    [InlineData("")]
    [InlineData("v١.٥.١")]   // arabisch-indische Ziffern: kein ASCII
    public void BadTag_mit_leeren_Feldern(string tag)
    {
        var o = Eval(Release(r => r["tag_name"] = tag));
        AssertNone(o, UpdateOfferReason.BadTag);
        Assert.Null(o.Version);
        Assert.Null(o.Manifest);
        Assert.Null(o.DownloadUri);
        Assert.Equal(new Uri(Page), o.ReleasePage);
        Assert.Equal("Neue Funktionen im Update. Zweite Zeile.", o.Excerpt);
    }

    [Fact]
    public void NotNewer_aelter_setzt_nur_Version()
    {
        var o = Eval(Release(), new UpdateVersion(1, 6, 0));
        AssertNone(o, UpdateOfferReason.NotNewer);
        Assert.Equal(V151, o.Version);
        Assert.Null(o.Manifest);
        Assert.Null(o.DownloadUri);
    }

    [Fact]
    public void Gleiche_Version_NotNewer()
    {
        // Assembly-Version mit vier Teilen.
        var installed = UpdateVersion.FromAssembly(new Version(1, 5, 1, 0))!.Value;
        AssertNone(Eval(Release(), installed), UpdateOfferReason.NotNewer);
        var noBuild = UpdateVersion.FromAssembly(new Version(1, 5))!.Value;   // Build = -1
        Assert.Equal(UpdateOfferReason.None, Eval(Release(), noBuild).Reason);
    }

    [Fact]
    public void AssetCount()
    {
        AssertNone(Eval(Release(r => r["assets"] = new JsonArray())), UpdateOfferReason.AssetCount);
        var two = Release();
        two["assets"]!.AsArray().Add(new JsonObject { ["name"] = "x", ["size"] = 1, ["browser_download_url"] = Download });
        AssertNone(Eval(two), UpdateOfferReason.AssetCount);
    }

    [Fact]
    public void AssetName()
        => AssertNone(Eval(Release(asset: a => a["name"] = "ClaudeCockpit-Setup-1.5.2.exe")), UpdateOfferReason.AssetName);

    [Theory]
    [InlineData(1_048_575L, false)]
    [InlineData(1_048_576L, true)]
    [InlineData(524_288_000L, true)]
    [InlineData(524_288_001L, false)]
    [InlineData(0L, false)]
    [InlineData(-5L, false)]
    [InlineData(long.MaxValue, false)]
    public void AssetSize_Grenzen(long size, bool ok)
    {
        var signed = Notes(manifest: new UpdateManifest(V151, File, size, HashLower));   // Signatur passt zur Größe
        var o = Eval(Release(r => r["body"] = signed, a => a["size"] = size));
        if (ok) Assert.Equal(UpdateOfferKind.Available, o.Kind);
        else AssertNone(o, UpdateOfferReason.AssetSize);
    }

    [Theory]
    [InlineData("http://github.com/SpecialT131/ClaudeCockpit/releases/download/v1.5.1/x.exe")]
    [InlineData("https://evil.example/x.exe")]
    [InlineData("https://github.com:8443/x.exe")]
    [InlineData("/relative/x.exe")]
    [InlineData("x.exe")]
    [InlineData("")]
    [InlineData("::::")]
    public void AssetUrl(string url)
    {
        var o = Eval(Release(asset: a => a["browser_download_url"] = url));
        AssertNone(o, UpdateOfferReason.AssetUrl);
        Assert.Equal(V151, o.Version);
        Assert.Null(o.DownloadUri);
        Assert.Null(o.Manifest);
    }

    [Fact]
    public void NotesLines_fehlen_setzt_Download_aber_kein_Manifest()
    {
        var o = Eval(Release(r => r["body"] = "Nur Text.\n"));
        AssertNone(o, UpdateOfferReason.NotesLines);
        Assert.Equal(V151, o.Version);
        Assert.Equal(new Uri(Download), o.DownloadUri);
        Assert.Null(o.Manifest);
        Assert.Equal("Nur Text.", o.Excerpt);
    }

    [Fact]
    public void DigestMismatch_ist_Untrusted_mit_Manifest()
    {
        var other = "sha256:" + Convert.ToHexStringLower(SHA256.HashData([9]));
        var o = Eval(Release(asset: a => a["digest"] = other));
        Assert.Equal(UpdateOfferKind.Untrusted, o.Kind);
        Assert.Equal(UpdateOfferReason.DigestMismatch, o.Reason);
        Assert.Equal(new UpdateManifest(V151, File, Size, HashLower), o.Manifest);
        Assert.Equal(new Uri(Download), o.DownloadUri);
        Assert.Equal(V151, o.Version);
    }

    [Fact]
    public void Digest_in_Grossschreibung_passt()
        => Assert.Equal(UpdateOfferKind.Available,
            Eval(Release(asset: a => a["digest"] = "sha256:" + HashLower.ToUpperInvariant())).Kind);

    [Theory]
    [InlineData(null)]
    [InlineData("md5:abcd")]
    [InlineData("sha256:zz")]
    [InlineData("sha256:")]
    [InlineData("")]
    [InlineData("SHA256:0000000000000000000000000000000000000000000000000000000000000000")]
    public void Digest_andere_Form_gilt_als_nicht_vorhanden(string? digest)
        => Assert.Equal(UpdateOfferKind.Available, Eval(Release(asset: a => a["digest"] = digest)).Kind);

    [Fact]
    public void Digest_fehlt_oder_keine_Zeichenkette_ist_kein_Fehler()
    {
        Assert.Equal(UpdateOfferKind.Available, Eval(Release(asset: a => a.Remove("digest"))).Kind);
        Assert.Equal(UpdateOfferKind.Available, Eval(Release(asset: a => a["digest"] = 5)).Kind);
    }

    [Fact]
    public void UnknownKey()
    {
        var o = Eval(Release(r => r["body"] = Notes(keyId: "0123456789abcdef")));
        Assert.Equal(UpdateOfferKind.Untrusted, o.Kind);
        Assert.Equal(UpdateOfferReason.UnknownKey, o.Reason);
        Assert.NotNull(o.Manifest);
    }

    [Fact]
    public void BadSignature_Invalid_und_Malformed()
    {
        var wrongManifest = new UpdateManifest(V151, File, Size + 1, HashLower);
        foreach (var body in new[]
                 {
                     Notes(manifest: wrongManifest),                                       // Invalid
                     Notes(signature: Convert.ToBase64String(new byte[63])),               // Malformed
                 })
        {
            var o = Eval(Release(r => r["body"] = body));
            Assert.Equal(UpdateOfferKind.Untrusted, o.Kind);
            Assert.Equal(UpdateOfferReason.BadSignature, o.Reason);
            Assert.NotNull(o.Manifest);
        }
    }

    [Fact]
    public void Ungueltiges_Hex_der_Notizen_scheitert_an_NotesLines()
        => AssertNone(Eval(Release(r => r["body"] = Notes(hex: new string('a', 63)))), UpdateOfferReason.NotesLines);

    [Fact]
    public void Pruef_Feed()
    {
        Assert.True(UpdateUrlPolicy.TryCreateTestFeed("http://127.0.0.1:5123/", out var feed));
        var o = Eval(Release(asset: a => a["browser_download_url"] = "http://127.0.0.1:5123/" + File), policy: feed);
        Assert.Equal(UpdateOfferKind.Available, o.Kind);
        Assert.Null(o.ReleasePage);
    }

    [Fact]
    public void ReleasePage_nur_wenn_erlaubt()
    {
        Assert.Null(Eval(Release(r => r["html_url"] = "https://evil.example/x")).ReleasePage);
        Assert.Null(Eval(Release(r => r["html_url"] = "/releases/tag/v1.5.1")).ReleasePage);
        Assert.Null(Eval(Release(r => r.Remove("html_url"))).ReleasePage);
        var o = Eval(Release(r => r["html_url"] = 5));
        Assert.Null(o.ReleasePage);
        Assert.Equal(UpdateOfferKind.Available, o.Kind);   // kein BadJson
    }

    [Fact]
    public void Body_null_ist_NotesLines_nicht_BadJson()
    {
        var o = Eval(Release(r => r["body"] = null));
        AssertNone(o, UpdateOfferReason.NotesLines);
        Assert.Equal("", o.Excerpt);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("")]
    [InlineData("42")]
    [InlineData("\"text\"")]
    [InlineData("{\"tag_name\":\"v1.5.1\",\"draft\":false,\"prerelease\":false,\"body\":\"x\",\"assets\":[{\"name\":\"a\",")]
    public void Ungewoehnliches_JSON_Rohtext(string json)
    {
        var o = UpdateRelease.Evaluate(json, Installed, Keys, UpdateUrlPolicy.GitHub);
        AssertNone(o, UpdateOfferReason.BadJson);
        Assert.Null(o.Version);
        Assert.Equal("", o.Excerpt);
    }

    [Fact]
    public void Null_als_Text_ist_BadJson()
        => AssertNone(UpdateRelease.Evaluate(null!, Installed, Keys, UpdateUrlPolicy.GitHub), UpdateOfferReason.BadJson);

    [Fact]
    public void Zu_tiefe_Verschachtelung_ist_BadJson()
    {
        var deep = new string('[', 200) + new string(']', 200);
        AssertNone(UpdateRelease.Evaluate(deep, Installed, Keys, UpdateUrlPolicy.GitHub), UpdateOfferReason.BadJson);
        var inObject = "{\"x\":" + deep + "}";
        AssertNone(UpdateRelease.Evaluate(inObject, Installed, Keys, UpdateUrlPolicy.GitHub), UpdateOfferReason.BadJson);
    }

    [Fact]
    public void Einzelner_ungepaarter_Surrogat_im_Tag_wirft_nicht()
    {
        var json = Release().ToJsonString().Replace("\"v1.5.1\"", "\"v1.5.\\ud800\"");
        var o = UpdateRelease.Evaluate(json, Installed, Keys, UpdateUrlPolicy.GitHub);
        Assert.Equal(UpdateOfferKind.None, o.Kind);
    }

    public static TheoryData<string> BadShapes => new()
    {
        "assets-fehlt", "assets-null", "assets-objekt", "size-text", "size-fehlt", "size-null", "size-bruch", "size-riesig",
        "name-zahl", "url-zahl", "url-fehlt", "tag-zahl", "tag-fehlt", "draft-text", "draft-fehlt", "prerelease-null",
        "body-zahl", "body-fehlt", "asset-kein-objekt",
    };

    [Theory]
    [MemberData(nameof(BadShapes))]
    public void Falsche_Form_ergibt_BadJson(string shape)
    {
        var r = Release();
        var a = r["assets"]![0]!.AsObject();
        switch (shape)
        {
            case "assets-fehlt": r.Remove("assets"); break;
            case "assets-null": r["assets"] = null; break;
            case "assets-objekt": r["assets"] = new JsonObject(); break;
            case "size-text": a["size"] = "55603427"; break;
            case "size-fehlt": a.Remove("size"); break;
            case "size-null": a["size"] = null; break;
            case "size-bruch": a["size"] = 1.5; break;
            case "size-riesig": r = (JsonObject)JsonNode.Parse(r.ToJsonString().Replace(Size.ToString(), "99999999999999999999999"))!; break;
            case "name-zahl": a["name"] = 1; break;
            case "url-zahl": a["browser_download_url"] = 1; break;
            case "url-fehlt": a.Remove("browser_download_url"); break;
            case "tag-zahl": r["tag_name"] = 151; break;
            case "tag-fehlt": r.Remove("tag_name"); break;
            case "draft-text": r["draft"] = "false"; break;
            case "draft-fehlt": r.Remove("draft"); break;
            case "prerelease-null": r["prerelease"] = null; break;
            case "body-zahl": r["body"] = 5; break;
            case "body-fehlt": r.Remove("body"); break;
            case "asset-kein-objekt": r["assets"] = new JsonArray("x"); break;
        }
        var o = Eval(r);
        AssertNone(o, UpdateOfferReason.BadJson);
        Assert.Null(o.Version);
    }

    [Fact]
    public void BadJson_behaelt_Auszug_wenn_body_lesbar()
    {
        var o = Eval(Release(r => r.Remove("assets")));
        AssertNone(o, UpdateOfferReason.BadJson);
        Assert.Equal("Neue Funktionen im Update. Zweite Zeile.", o.Excerpt);
    }

    [Fact]
    public void Form_vor_Draft_BadJson_hat_Vorrang()
        => AssertNone(Eval(Release(r => { r["draft"] = true; r.Remove("assets"); })), UpdateOfferReason.BadJson);
}
