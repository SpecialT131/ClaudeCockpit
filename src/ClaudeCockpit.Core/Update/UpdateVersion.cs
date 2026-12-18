// UpdateVersion.cs – Version aus drei Zahlen für die Update-Funktion (Tag „v1.5.1“, Text „1.5.1“, installierte Version)
// Zweck: Streng lesen und numerisch vergleichen. Jeder Teil ist „0“ oder eine Zahl ohne führende Null mit höchstens
//        neun ASCII-Ziffern; kein Leerraum, kein Zusatz („-rc1“, „+abc“), kein vierter Teil, keine Kultur. Ein Tag
//        trägt ein kleines „v“. Aus der Assembly zählen nur drei Teile (Build −1 gilt als 0, die vierte Zahl entfällt).
//        Rein: kein Netz, keine Datei, keine Uhr.
// Stand: 2026-12-15
namespace ClaudeCockpit.Core.Update;

public readonly record struct UpdateVersion(int Major, int Minor, int Patch) : IComparable<UpdateVersion>
{
    /// <summary>Liest einen Tag der Form „v1.5.1“.</summary>
    public static bool TryParseTag(string? tag, out UpdateVersion version)
    {
        version = default;
        if (tag is null || tag.Length == 0 || tag[0] != 'v') return false;
        return TryParse(tag.AsSpan(1), out version);
    }

    /// <summary>Liest einen Text der Form „1.5.1“ (ohne „v“).</summary>
    public static bool TryParse(string? text, out UpdateVersion version)
        => TryParse(text.AsSpan(), out version);

    private static bool TryParse(ReadOnlySpan<char> text, out UpdateVersion version)
    {
        version = default;
        var first = text.IndexOf('.');
        if (first < 0) return false;
        var rest = text[(first + 1)..];
        var second = rest.IndexOf('.');
        if (second < 0) return false;
        var tail = rest[(second + 1)..];
        if (!TryPart(text[..first], out var major)
            || !TryPart(rest[..second], out var minor)
            || !TryPart(tail, out var patch)) return false;
        version = new UpdateVersion(major, minor, patch);
        return true;
    }

    private static bool TryPart(ReadOnlySpan<char> part, out int value)
    {
        value = 0;
        if (part.Length == 0 || part.Length > 9) return false;
        if (part[0] == '0' && part.Length > 1) return false;
        var result = 0;
        foreach (var c in part)
        {
            if (c < '0' || c > '9') return false;
            result = result * 10 + (c - '0');
        }
        value = result;
        return true;
    }

    /// <summary>Die installierte Version aus der Assembly; null bei null, Build −1 gilt als 0.</summary>
    public static UpdateVersion? FromAssembly(Version? version)
        => version is null ? null : new UpdateVersion(version.Major, version.Minor, Math.Max(version.Build, 0));

    public int CompareTo(UpdateVersion other)
    {
        var c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        return c != 0 ? c : Patch.CompareTo(other.Patch);
    }

    public static bool operator >(UpdateVersion a, UpdateVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(UpdateVersion a, UpdateVersion b) => a.CompareTo(b) < 0;
    public static bool operator >=(UpdateVersion a, UpdateVersion b) => a.CompareTo(b) >= 0;
    public static bool operator <=(UpdateVersion a, UpdateVersion b) => a.CompareTo(b) <= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
