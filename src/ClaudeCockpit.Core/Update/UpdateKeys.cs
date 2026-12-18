// UpdateKeys.cs – Die eingebauten öffentlichen Schlüssel für Updates („main“ und „reserve“)
// Stand: 2026-12-16
namespace ClaudeCockpit.Core.Update;

public static class UpdateKeys
{
    internal const string MainKeyBase64 = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEIINQlC8V+tOTzYCerIbWRB1Amz+NnIng+9aPQa9d8x0/c1evJENiWRmWSsZXb7Yf4U+bCwaqq6OgHwgsD/Lrrw==";
    internal const string ReserveKeyBase64 = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEXgUkp17TqKkCfCkRTalMzC4c/e2S1wQUNmlcE6hLf++LZXr179T9aLSWBW4dSICPLWNTEa3DrHwVDg3cjoDPGQ==";

    private static readonly Lazy<IReadOnlyList<UpdateKey>> Built = new(Build);

    public static IReadOnlyList<UpdateKey> BuiltIn => Built.Value;

    private static IReadOnlyList<UpdateKey> Build()
    {
        var list = new List<UpdateKey>(2);
        if (!string.IsNullOrEmpty(MainKeyBase64)) list.Add(new UpdateKey("main", Convert.FromBase64String(MainKeyBase64)));
        if (!string.IsNullOrEmpty(ReserveKeyBase64)) list.Add(new UpdateKey("reserve", Convert.FromBase64String(ReserveKeyBase64)));
        return list.AsReadOnly();
    }
}
