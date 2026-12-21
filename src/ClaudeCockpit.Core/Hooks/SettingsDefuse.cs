// SettingsDefuse.cs – entfernt die Cockpit-Hooks aus einer Sitzungsdatei, ohne sie zu löschen (Entschärfen)
// Stand: 2026-12-21
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Handover;

namespace ClaudeCockpit.Core.Hooks;

/// <summary>Ergebnis von <see cref="SettingsDefuse.Strip"/>: <see cref="Json"/> = neuer Inhalt (bei
/// <see cref="Removed"/> 0 der Text unverändert), <see cref="Removed"/> = Zahl der entfernten Cockpit-Hooks.</summary>
public sealed record DefuseResult(string Json, int Removed);

public static class SettingsDefuse
{
    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Entfernt alle Cockpit-Hooks (Regeln im Kopf der Datei). null = kein JSON-Objekt oder größer als 2 MiB; dann
    /// bleibt die Datei unberührt. Wirft nie (außer bei <paramref name="json"/> null).
    /// </summary>
    public static DefuseResult? Strip(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        // Jedes UTF-16-Zeichen ist mindestens ein Byte: längere Texte sind sicher zu groß, ohne zu zählen.
        if (json.Length > SettingsMerge.MaxSettingsFileBytes || Encoding.UTF8.GetByteCount(json) > SettingsMerge.MaxSettingsFileBytes)
            return null;

        try
        {
            if (JsonNode.Parse(json, null, ReadOptions) is not JsonObject root) return null;
            if (!root.TryGetPropertyValue("hooks", out var hooksNode) || hooksNode is not JsonObject hooks)
                return new DefuseResult(json, 0);

            var removed = 0;
            var eventRemoved = false;
            foreach (var evt in hooks.Select(p => p.Key).ToList())
            {
                if (hooks[evt] is not JsonArray groups) continue;
                var groupRemoved = false;
                for (var i = groups.Count - 1; i >= 0; i--)
                {
                    if (groups[i] is not JsonObject group || group["hooks"] is not JsonArray list) continue;
                    var before = removed;
                    for (var j = list.Count - 1; j >= 0; j--)
                    {
                        if (!IsCockpitHook(list[j])) continue;
                        list.RemoveAt(j);
                        removed++;
                    }
                    if (removed > before && list.Count == 0)
                    {
                        groups.RemoveAt(i);
                        groupRemoved = true;
                    }
                }
                if (groupRemoved && groups.Count == 0)
                {
                    hooks.Remove(evt);
                    eventRemoved = true;
                }
            }
            if (eventRemoved && hooks.Count == 0) root.Remove("hooks");

            return removed == 0
                ? new DefuseResult(json, 0)
                : new DefuseResult(root.ToJsonString(HookSettingsBuilder.WriteOptions), removed);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            // JsonException: kein JSON oder zu tief verschachtelt; ArgumentException: doppelte Schlüssel im Objekt.
            return null;
        }
    }

    /// <summary>Ob <paramref name="text"/> die Kopfzeile <c>X-Cockpit-Token</c> irgendwo nennt (ordinal, ohne
    /// Groß-/Kleinschreibung) – Vorprüfung des Aufräumens, bevor es den Text zerlegt.</summary>
    public static bool MentionsCockpit(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Contains(HookServer.TokenHeader, StringComparison.OrdinalIgnoreCase)
            || text.Contains(HandoverDefaults.ExeName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCockpitHook(JsonNode? node)
    {
        if (node is not JsonObject hook) return false;
        if (hook["headers"] is JsonObject headers &&
            headers.Any(p => string.Equals(p.Key, HookServer.TokenHeader, StringComparison.OrdinalIgnoreCase)))
            return true;
        if (hook["command"] is JsonValue command && command.GetValueKind() == JsonValueKind.String && IsHandoverProgram(command.GetValue<string>()))
            return true;
        if (hook["args"] is JsonArray args)
        {
            foreach (var arg in args)
            {
                if (arg is JsonValue value && value.GetValueKind() == JsonValueKind.String && IsTokenArgument(value.GetValue<string>()))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Der Dateiname des Befehls ist genau das Programm der Übergabe-Routine (ohne Groß-/Kleinschreibung).</summary>
    private static bool IsHandoverProgram(string command)
    {
        var trimmed = command.Trim().Trim('"');
        if (trimmed.Length == 0 || trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
        return string.Equals(Path.GetFileName(trimmed), HandoverDefaults.ExeName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>„X-Cockpit-Token: …“ bzw. „X-Cockpit-Token;“ wie bei <c>curl -H</c> (Leerraum am Anfang und vor dem
    /// Trenner erlaubt).</summary>
    private static bool IsTokenArgument(string arg)
    {
        var rest = arg.AsSpan().TrimStart();
        if (!rest.StartsWith(HookServer.TokenHeader, StringComparison.OrdinalIgnoreCase)) return false;
        rest = rest[HookServer.TokenHeader.Length..].TrimStart();
        return rest.Length > 0 && (rest[0] == ':' || rest[0] == ';');
    }
}
