// UpdateOffer.cs – Ergebnis der Auswertung einer Release-Antwort (UpdateRelease.Evaluate)
// Zweck: Kind sagt, was die Oberfläche tun darf (None = nichts anbieten, Available = echtes, neueres Update,
//        Untrusted = Release sieht nach einem Update aus, ist aber nicht belegt echt); Reason nennt den ersten
//        gescheiterten Schritt. Felder je Stufe: Version ab NotNewer (bei BadJson, Draft, Prerelease, BadTag
//        null); DownloadUri ab NotesLines; Manifest ab DigestMismatch; ReleasePage, wenn html_url erlaubt ist; Excerpt aus
//        body, wenn lesbar, sonst "". Rein: kein Netz, keine Datei, keine Uhr.
//        Lines (ab der Prüfung NotesLines) trägt die Zeilen SHA-256/Signatur der Notizen.
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Update;

public enum UpdateOfferKind { None, Available, Untrusted }

public enum UpdateOfferReason
{
    None, BadJson, Draft, Prerelease, BadTag, NotNewer, AssetCount, AssetName, AssetSize, AssetUrl, NotesLines,
    DigestMismatch, UnknownKey, BadSignature, DownloadCorrupt, DownloadRejected,
}

public sealed record UpdateOffer(UpdateOfferKind Kind, UpdateOfferReason Reason, UpdateVersion? Version,
    UpdateManifest? Manifest, Uri? DownloadUri, Uri? ReleasePage, string Excerpt, UpdateNotesLines? Lines = null);
