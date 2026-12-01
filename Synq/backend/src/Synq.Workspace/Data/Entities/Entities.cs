using Synq.Common.Contracts;

namespace Synq.Workspace.Data.Entities;

// Workspace serviso duomenys (schema "workspace"). Workspace – vienintelis narysčių, rolių, kvietimų ir kanalų savininkas;
// kiti servisai šiuos duomenis gauna per įvykius (projekcijos) arba /internal/v1/access.

public sealed class WorkspaceEntity
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public Guid OwnerUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public List<Membership> Members { get; set; } = [];
}

/// <summary>Narystė (P-06). PK (WorkspaceId, UserId) garantuoja: vienas vartotojas – viena narystė.</summary>
public sealed class Membership
{
    public Guid WorkspaceId { get; set; }
    public WorkspaceEntity Workspace { get; set; } = null!;
    public Guid UserId { get; set; }
    public WorkspaceRole Role { get; set; }
    public DateTime JoinedAtUtc { get; set; }
}

/// <summary>
/// Vartotojų vardų ir el. paštų projekcija iš <c>user.profile-updated</c> (P-06).
/// Taikomas tik didesnis ProfileVersion – senesnis ar pakartotas įvykis nieko nekeičia.
/// </summary>
public sealed class UserProfile
{
    public Guid UserId { get; set; }
    public required string DisplayName { get; set; }
    public required string Email { get; set; }
    public int ProfileVersion { get; set; }
}

/// <summary>
/// Monotoniškas membershipVersion kiekvienai (workspace arba kanalas, vartotojas) porai.
/// Atskira lentelė, nes narystės eilutė ištrinama pašalinus narį, o versija turi toliau didėti
/// (kitaip vėl pridėto nario įvykis turėtų mažesnę versiją ir vartotojai jį ignoruotų).
/// </summary>
public sealed class MembershipVersion
{
    /// <summary>WorkspaceId arba ChannelId (UUID unikalūs, todėl nesusikerta).</summary>
    public Guid ScopeId { get; set; }
    public Guid UserId { get; set; }
    public long Version { get; set; }
}

public enum InvitationStatus { Pending, Used, Expired, Revoked }

/// <summary>Kvietimas (P-06). Saugomas tik tokeno hash; EXPIRED DB nesaugomas – skaičiuojamas pagal ExpiresAtUtc.</summary>
public sealed class Invitation
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public WorkspaceEntity Workspace { get; set; } = null!;
    public required string Email { get; set; }
    public required byte[] TokenHash { get; set; }
    public Guid InvitedByUserId { get; set; }
    public InvitationStatus Status { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? UsedAtUtc { get; set; }
    public Guid? UsedByUserId { get; set; }

    public InvitationStatus EffectiveStatus(DateTime now) =>
        Status == InvitationStatus.Pending && ExpiresAtUtc <= now ? InvitationStatus.Expired : Status;
}

/// <summary>Kanalas (P-08). Pavadinimas unikalus workspace'e be raidžių dydžio skirtumo, įskaitant archyvuotus.</summary>
public sealed class Channel
{
    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public required string Name { get; set; }

    /// <summary>Name mažosiomis raidėmis – unikalus indeksas (WorkspaceId, NameKey).</summary>
    public required string NameKey { get; set; }

    public ChannelVisibility Visibility { get; set; }
    public bool Archived { get; set; }
    public DateTime? ArchivedAtUtc { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Didėja kiekvienu pakeitimu; channel.updated įvykio laukas channelVersion.</summary>
    public long ChannelVersion { get; set; }

    public List<ChannelParticipant> Participants { get; set; } = [];

    public static string KeyOf(string name) => name.ToLowerInvariant();
}

public sealed class ChannelParticipant
{
    public Guid ChannelId { get; set; }
    public Channel Channel { get; set; } = null!;
    public Guid UserId { get; set; }
    public DateTime JoinedAtUtc { get; set; }
}
