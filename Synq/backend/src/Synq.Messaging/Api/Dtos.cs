namespace Synq.Messaging.Api;

// Užklausų ir atsakymų formos – 1:1 su Synq.yaml schemomis (Message – Synq.Common.Contracts.MessageModel).

/// <summary>yaml <c>SendMessageRequest</c>.</summary>
public sealed record SendMessageRequest(Guid? ClientRequestId, string? Text, IReadOnlyList<Guid>? AttachmentIds, Guid? ParentMessageId);

/// <summary>yaml <c>MessageSlice</c> – didėjanti seq tvarka.</summary>
public sealed record MessageSliceDto(IReadOnlyList<Synq.Common.Contracts.MessageModel> Items, bool HasMore);
