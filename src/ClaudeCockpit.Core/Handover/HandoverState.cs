// Zweck: Höchstens zehn Sitzungen (MaxSessions); With ersetzt oder fügt ein und verdrängt nur unter den übrigen die mit dem
//        kleinsten CycleStartMs. Kaputt oder fremde Form liest sich als leer. Nur JsonDocument/Utf8JsonWriter (Native AOT).
// Stand: 2026-12-21
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ClaudeCockpit.Core.Handover;

public sealed record HandoverSessionState(string SessionId, long CycleStartMs, IReadOnlyList<string> Asked, string? ReportPath, long? LastLineMs, bool WaitLow)
{
    public bool Equals(HandoverSessionState? other) =>
        other is not null && SessionId == other.SessionId && CycleStartMs == other.CycleStartMs && Asked.SequenceEqual(other.Asked)
        && ReportPath == other.ReportPath && LastLineMs == other.LastLineMs && WaitLow == other.WaitLow;

    public override int GetHashCode() => HashCode.Combine(SessionId, CycleStartMs, Asked.Count, ReportPath, LastLineMs, WaitLow);
}

public sealed record HandoverState(IReadOnlyList<HandoverSessionState> Sessions)
{
    public const int MaxSessions = 10;

    public static HandoverState Empty { get; } = new([]);

    public HandoverSessionState? For(string sessionId) => Sessions.FirstOrDefault(x => x.SessionId == sessionId);

    public HandoverState With(HandoverSessionState s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var list = Sessions.ToList();
        var index = list.FindIndex(x => x.SessionId == s.SessionId);
        if (index >= 0) list[index] = s;
        else { list.Add(s); index = list.Count - 1; }
        while (list.Count > MaxSessions)
        {
            var drop = -1;
            for (var i = 0; i < list.Count; i++)
                if (i != index && (drop < 0 || list[i].CycleStartMs < list[drop].CycleStartMs)) drop = i;
            list.RemoveAt(drop);
            if (drop < index) index--;
        }
        return new HandoverState(list);
    }

    public byte[] ToJson()
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteStartArray("sessions");
            foreach (var s in Sessions)
            {
                w.WriteStartObject();
                w.WriteString("sessionId", s.SessionId);
                w.WriteNumber("cycleStartMs", s.CycleStartMs);
                w.WriteStartArray("asked");
                foreach (var a in s.Asked) w.WriteStringValue(a);
                w.WriteEndArray();
                w.WriteString("reportPath", s.ReportPath);
                if (s.LastLineMs is { } l) w.WriteNumber("lastLineMs", l); else w.WriteNull("lastLineMs");
                w.WriteBoolean("waitLow", s.WaitLow);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    /// <summary>Kaputt oder fremde Form → <see cref="Empty"/>.</summary>
    public static HandoverState TryParse(ReadOnlySpan<byte> json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("sessions", out var arr) || arr.ValueKind != JsonValueKind.Array) return Empty;
            var list = new List<HandoverSessionState>();
            foreach (var e in arr.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object) return Empty;
                if (!e.TryGetProperty("sessionId", out var id) || id.ValueKind != JsonValueKind.String) return Empty;
                if (!e.TryGetProperty("cycleStartMs", out var cycle) || !cycle.TryGetInt64(out var cycleMs)) return Empty;
                if (!e.TryGetProperty("asked", out var asked) || asked.ValueKind != JsonValueKind.Array) return Empty;
                var askedList = new List<string>();
                foreach (var a in asked.EnumerateArray())
                {
                    if (a.ValueKind != JsonValueKind.String) return Empty;
                    askedList.Add(a.GetString() ?? "");
                }
                string? report = null;
                if (e.TryGetProperty("reportPath", out var rp) && rp.ValueKind != JsonValueKind.Null)
                {
                    if (rp.ValueKind != JsonValueKind.String) return Empty;
                    report = rp.GetString();
                }
                long? last = null;
                if (e.TryGetProperty("lastLineMs", out var ll) && ll.ValueKind != JsonValueKind.Null)
                {
                    if (!ll.TryGetInt64(out var l)) return Empty;
                    last = l;
                }
                var waitLow = false;
                if (e.TryGetProperty("waitLow", out var wl))
                {
                    if (wl.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return Empty;
                    waitLow = wl.GetBoolean();
                }
                list.Add(new HandoverSessionState(id.GetString() ?? "", cycleMs, askedList, report, last, waitLow));
            }
            return list.Count == 0 ? Empty : new HandoverState(list);
        }
        catch (JsonException) { return Empty; }
        catch (InvalidOperationException) { return Empty; }
    }
}
