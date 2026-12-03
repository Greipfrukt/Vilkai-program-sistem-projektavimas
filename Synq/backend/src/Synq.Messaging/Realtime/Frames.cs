using System.Text.Json;
using System.Text.Json.Serialization;

namespace Synq.Messaging.Realtime;

/// <summary>yaml <c>WsFrame</c> – kiekvieno teksto kadro vokas abiem kryptimis.</summary>
public sealed record WsFrame(
    string Type,
    JsonElement Payload,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Id = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? SentAtUtc = null);

/// <summary>Kadrų tipai (yaml /ws lentelė).</summary>
public static class FrameTypes
{
    // Klientas → serveris
    public const string WorkspaceSelect = "workspace.select";
    public const string Heartbeat = "heartbeat";

    // Serveris → klientas
    public const string SessionReady = "session.ready";
    public const string WorkspaceSelected = "workspace.selected";
    public const string HeartbeatAck = "heartbeat.ack";
    public const string MessageCreated = "message.created";
    public const string MessageUpdated = "message.updated";
    public const string MessageDeleted = "message.deleted";
    public const string ReactionChanged = "reaction.changed";
    public const string ReadCursorUpdated = "read-cursor.updated";
    public const string ConversationCreated = "conversation.created";
    public const string ChannelUpdated = "channel.updated";
    public const string PresenceChanged = "presence.changed";
    public const string NotificationCreated = "notification.created";
    public const string AccessRevoked = "access.revoked";
    public const string ResyncRequired = "resync.required";
    public const string Error = "error";
}

/// <summary>yaml <c>WsSessionReady</c>.</summary>
public sealed record WsSessionReady(Guid SessionId, Guid UserId, int HeartbeatIntervalSec);

/// <summary>yaml <c>WsWorkspaceSelect</c> (ir <c>workspace.selected</c>).</summary>
public sealed record WsWorkspaceSelect(Guid? WorkspaceId);

/// <summary>yaml <c>WsHeartbeatAck</c>.</summary>
public sealed record WsHeartbeatAck(DateTime ServerTimeUtc);

/// <summary>yaml <c>WsError</c>.</summary>
public sealed record WsError(string Code, string Message, string? FrameId);

/// <summary>yaml <c>WsMessageDeleted</c>.</summary>
public sealed record WsMessageDeleted(Guid ConversationId, Guid MessageId, long Seq, Synq.Common.Contracts.DeletedBy DeletedBy);

/// <summary>yaml <c>WsReactionChanged</c> – suvestinė taip, kaip ją mato gavėjas (reactedByMe).</summary>
public sealed record WsReactionChanged(Guid ConversationId, Guid MessageId, IReadOnlyList<Synq.Common.Contracts.ReactionSummary> Reactions);

/// <summary>yaml <c>WsChannelUpdated</c>.</summary>
public sealed record WsChannelUpdated(Guid ChannelId, string Name, bool Archived);

/// <summary>yaml <c>WsAccessRevoked</c>. Scope: WORKSPACE, CHANNEL, CONVERSATION.</summary>
public sealed record WsAccessRevoked(string Scope, Guid Id);

/// <summary>yaml <c>ReadState</c>.</summary>
public sealed record ReadStateDto(Guid ConversationId, long LastReadSeq, long LatestSeq, int UnreadCount);

/// <summary>yaml <c>Presence</c>.</summary>
public sealed record PresenceDto(Guid UserId, Synq.Common.Contracts.PresenceStatus Status, DateTime? LastSeenAtUtc);

public static class RevokeScopes
{
    public const string Workspace = "WORKSPACE";
    public const string Channel = "CHANNEL";
    public const string Conversation = "CONVERSATION";
}
