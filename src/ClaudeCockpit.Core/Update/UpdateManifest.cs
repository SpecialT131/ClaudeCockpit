// UpdateManifest.cs – Manifest eines Updates (die Bytes, die signiert werden)
// Zweck: Genau fünf Zeilen, UTF-8 ohne BOM, jede mit „\n“ abgeschlossen: „ClaudeCockpit-Update 1“, „version=…“,
//        „file=ClaudeCockpit-Setup-‹Version›.exe“, „size=…“ (Bytes, invariant, ohne Trennzeichen), „sha256=…“ (64 Hex klein).
//        Dieselben Bytes erzeugt das Release-Skript; die Signatur liegt über diesen Bytes.
//        Rein: kein Netz, keine Datei, keine Uhr, keine Kultur.
// Stand: 2026-12-15
using System.Globalization;
using System.Text;

namespace ClaudeCockpit.Core.Update;

public sealed record UpdateManifest(UpdateVersion Version, string FileName, long Size, string Sha256Hex)
{
    public const string Header = "ClaudeCockpit-Update 1";

    /// <summary>Der einzige Dateiname des Setups einer Version, z. B. „ClaudeCockpit-Setup-1.5.1.exe“.</summary>
    public static string ExpectedFileName(UpdateVersion version) => $"ClaudeCockpit-Setup-{version}.exe";

    /// <summary>Fünf Zeilen, je mit „\n“; Hex klein, Größe invariant.</summary>
    public string ToText()
        => Header + "\n"
         + "version=" + Version + "\n"
         + "file=" + FileName + "\n"
         + "size=" + Size.ToString(CultureInfo.InvariantCulture) + "\n"
         + "sha256=" + Sha256Hex.ToLowerInvariant() + "\n";

    /// <summary>UTF-8 ohne BOM von <see cref="ToText"/>.</summary>
    public byte[] ToBytes() => new UTF8Encoding(false).GetBytes(ToText());
}
