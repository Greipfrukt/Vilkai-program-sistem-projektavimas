using Synq.Common.Contracts;

namespace Synq.Messaging.Data.Entities;

// Messaging serviso duomenys (schema "messaging", R-01).
// Pokalbiai ir žinutės – mūsų pačių; vartotojai, narystės ir kanalai – projekcijos iš Auth/Workspace įvykių.

/// <summary>
/// Pokalbis: CHANNEL (Id = channelId), DIRECT arba GROUP.
/// <see cref="LastSeq"/> - paskutinės žinutės seq; didinamas vienu UPDATE siunčiant žinutę (eilutė lieka užrakinta iki commit).
/// </summary>
public sealed class Conversation
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public ConversationType Type { get; set; }

    /// <summary>Kanalo pavadinimas (CHANNEL). DIRECT/GROUP – null, vardas sudaromas iš dalyvių.</summary>
    public string? Name { get; set; }

    /// <summary>DIRECT: surūšiuota dalyvių pora „mažesnis:didesnis“ – unikalus (WorkspaceId, DirectKey).</summary>
    public string? DirectKey { get; set; }

    public ChannelVisibility? ChannelVisibility { get; set; }
    public bool Archived { get; set; }

    /// <summary>channel.updated taikomas tik su didesne versija.</summary>
    public long ChannelVersion { get; set; }

    public long LastSeq { get; set; }
    public DateTime? LastMessageAtUtc { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public List<ConversationParticipant> Participants { get; set; } = [];
}

/// <summary>
/// Pokalbio dalyvis ir jo skaitymo žymeklis.
/// <see cref="ViaRole"/> = true – eilutė sukurta tik skaitymo žymekliui (vartotojas kanalą skaito per rolę ar viešumą,
/// bet nėra jo dalyvis); tokios eilutės neįtraukiamos į pokalbių sąrašą ir WS prenumeratas.
/// </summary>
public sealed class ConversationParticipant
{
    public Guid ConversationId { get; set; }
    public Conversation Conversation { get; set; } = null!;
    public Guid UserId { get; set; }
    public long LastReadSeq { get; set; }
    public bool ViaRole { get; set; }
    public DateTime JoinedAtUtc { get; set; }
}

/// <summary>Žinutė. Unikalūs (ConversationId, Seq) ir (ConversationId, ClientRequestId).</summary>
public sealed class Message
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public long Seq { get; set; }
    public Guid? ClientRequestId { get; set; }
    public MessageKind Kind { get; set; }
    public Guid SenderId { get; set; }

    /// <summary>null, kai ištrinta (tombstone).</summary>
    public string? Text { get; set; }

    public Guid? ParentMessageId { get; set; }
    public int ReplyCount { get; set; }
    public DateTime? LastReplyAtUtc { get; set; }
    public Guid? DocumentId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public int EditVersion { get; set; }
    public DateTime? EditedAtUtc { get; set; }
    public bool Deleted { get; set; }
    public DeletedBy? DeletedBy { get; set; }
    public DateTime? DeletedAtUtc { get; set; }

    public List<MessageMention> Mentions { get; set; } = [];
}

public sealed class MessageMention
{
    public Guid MessageId { get; set; }
    public Guid UserId { get; set; }
}

/// <summary>Reakcija – PK (MessageId, UserId, Emoji), todėl PUT/DELETE idempotentiški.</summary>
public sealed class Reaction
{
    public Guid MessageId { get; set; }
    public Guid UserId { get; set; }
    public required string Emoji { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>Moderavimo veiksmų auditas (FR-019): kas, ką, kodėl, kada.</summary>
public sealed class AuditRecord
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid ActorUserId { get; set; }
    public required string Action { get; set; }
    public Guid MessageId { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>Vartotojų vardų projekcija iš <c>user.profile-updated</c> (taikomas tik didesnis ProfileVersion).</summary>
public sealed class UserProjection
{
    public Guid UserId { get; set; }
    public required string DisplayName { get; set; }
    public int ProfileVersion { get; set; }
}

/// <summary>
/// Workspace narystės projekcija iš <c>workspace.member-*</c> / <c>workspace.role-changed</c>.
/// Pašalinus narį eilutė lieka su <see cref="Active"/> = false, kad senesnis „added“ įvykis nebebūtų pritaikytas.
/// </summary>
public sealed class WorkspaceMemberProjection
{
    public Guid WorkspaceId { get; set; }
    public Guid UserId { get; set; }
    public WorkspaceRole? Role { get; set; }
    public bool Active { get; set; }
    public long MembershipVersion { get; set; }
}

/// <summary>
/// Paskutinė pritaikyta kanalo dalyvavimo versija (channel.participant-*). Atskira lentelė, nes dalyvio eilutė
/// pašalinus ištrinama, o versija turi likti.
/// </summary>
public sealed class ChannelMembershipVersion
{
    public Guid ChannelId { get; set; }
    public Guid UserId { get; set; }
    public long Version { get; set; }
}
