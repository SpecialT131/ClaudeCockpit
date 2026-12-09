// UsageDtos.cs – Werte der Balken „Woche“ und „Kontext“ für die Oberfläche
// Zweck: Unveränderliche Abbilder von UsageState.Snapshot(); die Oberfläche benennt und färbt sie.
//        Name ist der Rohname aus Claudes Daten (seven_day, five_hour, …), keine feste Liste.
// Stand: 2026-11-10
namespace ClaudeCockpit.Core.Usage;

/// <summary>Ein Ratenfenster. <paramref name="FirstPercent"/> und <paramref name="FirstAt"/> sind der erste Wert, den das
/// Cockpit in diesem Zeitraum sah (Grundlage des Zuwachses seit dem Start).</summary>
public sealed record UsageWindowDto(string Name, double Percent, DateTimeOffset? ResetsAt, DateTimeOffset At, double FirstPercent, DateTimeOffset FirstAt);

/// <summary>Kontext der Hauptsitzung; <paramref name="Percent"/> nur mit bekannter Fenstergröße (nie geraten).</summary>
public sealed record UsageContextDto(long? Tokens, long? WindowSize, double? Percent, DateTimeOffset? At);

/// <summary>Alle Balken; <paramref name="Forwarding"/> = die Statuszeile wird weitergeleitet.</summary>
public sealed record UsageBarsDto(IReadOnlyList<UsageWindowDto> Windows, UsageContextDto Context, bool Forwarding, string? ForwardingNote);
