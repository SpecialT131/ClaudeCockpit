// MessageSnapshots.cs – unveränderliche Daten der Nachrichten für die Oberfläche
// Stand: 2026-10-28
namespace ClaudeCockpit.Core.Messages;

/// <summary>Absender oder Empfänger eines Eintrags.</summary>
/// <param name="Key">„main“ (Hauptsitzung), „user“, die
/// Tracker-Kennung eines Agenten (wie <c>AgentSummary.Id</c>) oder „wf:‹runKey›“ (ein Workflow-Lauf).</param>
/// <param name="Name">Anzeigename: „Haupt“ bei „main“, „Du“ bei „user“, sonst der Name des Agenten bzw. der Name des
/// Laufs <b>ohne</b> den Vorsatz „Workflow “.</param>
/// <param name="Color">Claudes Farbname eines Teammates (etwa „blue“, „green“) oder null.</param>
public sealed record MessagePartyDto(string Key, string Name, string? Color);

/// <summary>Ein Eintrag der Zeitleiste bzw. einer Runde.</summary>
/// <param name="Id">stabil je Cockpit-Lauf, etwa „m17“.</param>
/// <param name="Kind">„briefing“ (▶ Auftrag), „follow-up“ (↪ nachgereicht), „result“ (◀ Ergebnis), „team“ (✉ Nachricht
/// eines Teammates), „control“ (Steuernachricht, siehe <paramref name="Control"/>) oder „workflow“ (eine Zeile je
/// Lauf).</param>
/// <param name="At">Zeitpunkt nach <c>IsoTime.Format</c>.</param>
/// <param name="From">Absender.</param>
/// <param name="To">Empfänger.</param>
/// <param name="Summary">einzeilig, höchstens 200 Zeichen.</param>
/// <param name="Text">ganzer Text, höchstens 16 384 Zeichen.</param>
/// <param name="Truncated">true, wenn <paramref name="Text"/> gekürzt ist.</param>
/// <param name="Control">„shutdown-request“, „shutdown-approved“, „shutdown-rejected“ oder null.</param>
/// <param name="Delivery">Zustellstand nur bei „follow-up“: „sent“, „delivered“, „pending“ (noch nicht
/// aufgenommen); sonst null.</param>
/// <param name="DeliveredAt">Zeitpunkt des Belegs nach <c>IsoTime.Format</c> oder null.</param>
/// <param name="Round">Runde (ab 1) des Agenten, um den es geht – des Empfängers bei „briefing“ und „follow-up“, sonst
/// des Absenders – oder null.</param>
/// <param name="RoundState">nur bei „follow-up“: „running“ oder „done“; sonst null.</param>
/// <param name="RunKey">nur bei „workflow“: runKey des Laufs; sonst null.</param>
/// <param name="SessionId">Sitzung, in der der Eintrag entstand, oder null.</param>
/// <param name="CurrentSession">false = „Frühere Sitzung“ (nach <c>/clear</c>).</param>
public sealed record MessageItemDto(
    string Id,
    string Kind,
    string At,
    MessagePartyDto From,
    MessagePartyDto To,
    string Summary,
    string Text,
    bool Truncated,
    string? Control,
    string? Delivery,
    string? DeliveredAt,
    int? Round,
    string? RoundState,
    string? RunKey,
    string? SessionId,
    bool CurrentSession);

/// <summary>Zeitleiste der Seitenleiste (<c>messages</c>).</summary>
/// <param name="Items">Einträge, neueste zuletzt (höchstens 2000 je Cockpit-Lauf).</param>
/// <param name="Dropped">Zahl der ältesten Einträge der Zeitleiste, die wegen der Grenze weggefallen sind (≥ 0);
/// Einträge nur der Runden zählen nicht.</param>
/// <param name="Version">steigt bei jeder Änderung; der Host schiebt nur neue
/// Versionen.</param>
public sealed record MessageTimelineDto(IReadOnlyList<MessageItemDto> Items, int Dropped, long Version);

/// <summary>Eine Runde eines Agenten im Reiter „Nachrichten“ der Detailansicht.</summary>
/// <param name="Number">Nummer der Runde, ab 1.</param>
/// <param name="Started">Beginn nach <c>IsoTime.Format</c>.</param>
/// <param name="Ended">Ende nach <c>IsoTime.Format</c> oder null (Runde läuft).</param>
/// <param name="Items">Einträge der Runde, neueste zuletzt.</param>
public sealed record RoundDto(int Number, string Started, string? Ended, IReadOnlyList<MessageItemDto> Items);
