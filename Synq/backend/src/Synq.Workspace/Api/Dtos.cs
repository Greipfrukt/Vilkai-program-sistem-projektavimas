using System.Text.Json.Serialization;
using Synq.Common.Contracts;
using Synq.Workspace.Data.Entities;
using Synq.Workspace.Domain;

namespace Synq.Workspace.Api;

// Užklausų ir atsakymų formos – 1:1 su Synq.yaml schemomis.

public sealed record CreateWorkspaceRequest(string? Name);

/// <summary>yaml <c>Workspace</c>.</summary>
public sealed record WorkspaceDto(Guid Id, string Name, Guid OwnerUserId, WorkspaceRole MyRole, int MemberCount, DateTime CreatedAtUtc);

/// <summary>yaml <c>Member</c>. email grąžinamas tik OWNER/ADMINISTRATOR (kitiems laukas praleidžiamas).</summary>
public sealed record MemberDto(
    Guid UserId,
    string DisplayName,
    string? AvatarUrl,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Email,
    WorkspaceRole Role,
    DateTime JoinedAtUtc);

public sealed record JoinWorkspaceRequest(string? InvitationToken, Guid? InvitationId);

/// <summary>yaml <c>ChangeRoleRequest</c>. OWNER → 422 USE_OWNERSHIP_TRANSFER.</summary>
public sealed record ChangeRoleRequest(WorkspaceRole? Role);

public sealed record TransferOwnershipRequest(Guid? NewOwnerUserId);

public sealed record CreateInvitationRequest(string? Email);

/// <summary>yaml <c>Invitation</c>.</summary>
public record InvitationDto(
    Guid Id,
    Guid WorkspaceId,
    string WorkspaceName,
    string Email,
    UserRef InvitedBy,
    InvitationStatus Status,
    DateTime CreatedAtUtc,
    DateTime ExpiresAtUtc);

/// <summary>yaml <c>CreatedInvitation</c> = Invitation + link (rodomas tik vieną kartą).</summary>
public sealed record CreatedInvitationDto(
    Guid Id, Guid WorkspaceId, string WorkspaceName, string Email, UserRef InvitedBy,
    InvitationStatus Status, DateTime CreatedAtUtc, DateTime ExpiresAtUtc, string Link)
    : InvitationDto(Id, WorkspaceId, WorkspaceName, Email, InvitedBy, Status, CreatedAtUtc, ExpiresAtUtc);

/// <summary>yaml <c>InvitationPreview</c>.</summary>
public sealed record InvitationPreviewDto(
    Guid WorkspaceId, string WorkspaceName, string InviterDisplayName, string MaskedEmail,
    InvitationStatus Status, DateTime ExpiresAtUtc);

public sealed record CreateChannelRequest(string? Name, ChannelVisibility? Visibility);

/// <summary>archived: null = laukas neatsiųstas; false → 422 UNARCHIVE_NOT_SUPPORTED.</summary>
public sealed record UpdateChannelRequest(string? Name, bool? Archived);

/// <summary>yaml <c>Channel</c>.</summary>
public sealed record ChannelDto(
    Guid Id, Guid WorkspaceId, string Name, ChannelVisibility Visibility, bool Archived, DateTime? ArchivedAtUtc,
    int ParticipantCount, DateTime CreatedAtUtc, ChannelAccess MyAccess)
{
    public static ChannelDto From(Channel c, int participantCount, ChannelAccess access) =>
        new(c.Id, c.WorkspaceId, c.Name, c.Visibility, c.Archived, c.ArchivedAtUtc, participantCount, c.CreatedAtUtc, access);
}

public sealed record AddParticipantRequest(Guid? UserId);

/// <summary>yaml <c>Participant</c>.</summary>
public sealed record ParticipantDto(Guid UserId, string DisplayName, string? AvatarUrl, DateTime JoinedAtUtc);

/// <summary>/internal/v1/access atsakymas. workspaceRole / channelArchived praleidžiami, kai nežinomi.</summary>
public sealed record AccessDecisionDto(
    bool Allowed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkspaceRole? WorkspaceRole,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ChannelArchived);

public sealed record ChannelIdsDto(IReadOnlyList<Guid> ChannelIds);
