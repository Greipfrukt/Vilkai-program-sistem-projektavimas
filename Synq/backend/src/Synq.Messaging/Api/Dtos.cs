namespace Synq.Messaging.Api;

// Užklausų ir atsakymų formos – 1:1 su Synq.yaml schemomis (Message – Synq.Common.Contracts.MessageModel).

/// <summary>yaml <c>SendMessageRequest</c>.</summary>
public sealed record SendMessageRequest(Guid? ClientRequestId, string? Text, IReadOnlyList<Guid>? AttachmentIds, Guid? ParentMessageId);

/// <summary>yaml <c>MessageSlice</c> – didėjanti seq tvarka.</summary>
public sealed record MessageSliceDto(IReadOnlyList<Synq.Common.Contracts.MessageModel> Items, bool HasMore);

/// <summary>yaml <c>CreateConversationRequest</c>: kiti dalyviai (1 → DIRECT, 2–19 → GROUP).</summary>
public sealed record CreateConversationRequest(IReadOnlyList<Guid>? ParticipantUserIds);

/// <summary>
/// yaml <c>Conversation</c>. participants – DIRECT/GROUP sąraše ir visada GET /conversations/{id};
/// archived – tik CHANNEL (kitur laukas praleidžiamas).
/// </summary>
public sealed record ConversationDto(
    Guid Id,
    Guid WorkspaceId,
    Synq.Common.Contracts.ConversationType Type,
    string Name,
    Guid? ChannelId,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<Synq.Common.Contracts.UserRef>? Participants,
    long LatestSeq,
    long LastReadSeq,
    int UnreadCount,
    int MentionCount,
    DateTime? LastMessageAtUtc,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? Archived,
    DateTime CreatedAtUtc);

/// <summary>yaml <c>ConversationPage</c>.</summary>
public sealed record ConversationPageDto(IReadOnlyList<ConversationDto> Items, int Total, int Offset, int Limit);

/// <summary>/internal/v1/conversations/{id}/access atsakymas.</summary>
public sealed record ConversationAccessDto(bool CanRead, bool CanWrite);

/// <summary>/internal/v1/workspaces/{id}/users/{userId}/conversation-ids atsakymas.</summary>
public sealed record ConversationIdsDto(IReadOnlyList<Guid> ConversationIds);

/// <summary>yaml <c>editMessage</c> užklausa.</summary>
public sealed record EditMessageRequest(string? Text, int? ExpectedEditVersion);
