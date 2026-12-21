// Zweck: Liest nur die oberste Ebene mit Utf8JsonReader und Skip() (große tool_response ohne Kopie); nur Strings zählen,
//        verschachtelte Felder nie. Zu tief (Standardtiefe 64) oder kaputt → null, stumm.
// Stand: 2026-12-21
using System.Text.Json;

namespace ClaudeCockpit.Core.Handover;

public sealed record HandoverInput(string EventName, string? SessionId, string? AgentId, string? Source)
{
    public static HandoverInput? TryRead(ReadOnlySpan<byte> json)
    {
        try
        {
            var reader = new Utf8JsonReader(json);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            string? eventName = null, session = null, agent = null, source = null;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) break;
                if (reader.TokenType != JsonTokenType.PropertyName) return null;
                var isEvent = reader.ValueTextEquals("hook_event_name"u8);
                var isSession = reader.ValueTextEquals("session_id"u8);
                var isAgent = reader.ValueTextEquals("agent_id"u8);
                var isSource = reader.ValueTextEquals("source"u8);
                if (!reader.Read()) return null;
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) { reader.Skip(); continue; }
                if (reader.TokenType != JsonTokenType.String) continue;
                if (isEvent) eventName = reader.GetString();
                else if (isSession) session = reader.GetString();
                else if (isAgent) agent = reader.GetString();
                else if (isSource) source = reader.GetString();
            }
            return eventName is null ? null : new HandoverInput(eventName, session, agent, source);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }
}
