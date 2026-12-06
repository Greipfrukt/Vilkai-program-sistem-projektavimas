using Microsoft.EntityFrameworkCore;
using Npgsql;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Common.Security;
using Synq.Common.Time;
using Synq.Workspace.Data;
using Synq.Workspace.Data.Entities;
using Synq.Workspace.Domain;

namespace Synq.Workspace.Api;

/// <summary>
/// GET /workspaces/{id}/members (FR-008), POST /workspaces/{id}/members – prisijungimas su kvietimu (FR-005).
/// PATCH/DELETE members/{userId}, POST ownership-transfers – rolės, šalinimas, išėjimas, perdavimas (P-07, FR-006, FR-007).
/// Rolių ir narysčių keitimai vyksta užrakinus workspace eilutę (<see cref="WorkspaceGuard.LockWorkspaceAsync"/>).
/// </summary>
public static class MembersEndpoints
{
    private sealed class MemberRow
    {
        public Guid UserId { get; init; }
        public string DisplayName { get; init; } = "";
        public string? Email { get; init; }
        public WorkspaceRole Role { get; init; }
        public DateTime JoinedAtUtc { get; init; }
    }

    private static readonly SortMap<MemberRow> Sorts = new SortMap<MemberRow>(m => m.UserId)
        .Add("displayName", m => m.DisplayName)
        .Add("joinedAtUtc", m => m.JoinedAtUtc);

    public static void MapMembersEndpoints(this IEndpointRouteBuilder app)
    {
        var members = app.MapGroup("/api/v1/workspaces/{workspaceId:guid}/members");
        members.MapGet("", List);
        members.MapPost("", Join);
        members.MapPatch("/{userId:guid}", ChangeRole);
        members.MapDelete("/{userId:guid}", Remove);
        app.MapPost("/api/v1/workspaces/{workspaceId:guid}/ownership-transfers", TransferOwnership);
    }

    private static async Task<IResult> List(
        Guid workspaceId, WorkspaceDbContext db, HttpContext http,
        string? role, string? q, int? offset, int? limit, string? sort, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var page = PageRequest.From(offset, limit);
        var roleFilter = WorkspaceGuard.ParseQueryEnum<WorkspaceRole>(role, "role");
        WorkspaceGuard.ValidateQ(q);
        var myMembership = await db.RequireMemberAsync(workspaceId, me, ct);
        var showEmail = myMembership.Role.IsManager();

        var query =
            from m in db.Memberships.AsNoTracking()
            where m.WorkspaceId == workspaceId
            join p in db.UserProfiles on m.UserId equals p.UserId into profiles
            from p in profiles.DefaultIfEmpty()
            select new MemberRow
            {
                UserId = m.UserId,
                DisplayName = p != null ? p.DisplayName : WorkspaceGuard.UnknownUserName,
                Email = p != null ? p.Email : null,
                Role = m.Role,
                JoinedAtUtc = m.JoinedAtUtc,
            };

        if (roleFilter is { } r)
            query = query.Where(m => m.Role == r);
        if (q is not null)
            query = query.Where(m => EF.Functions.ILike(m.DisplayName, WorkspaceGuard.ContainsPattern(q), "\\"));

        var result = await Sorts.Apply(query, sort, defaultSort: "displayName").ToPageAsync(page, ct);
        return Results.Ok(result.Map(m => new MemberDto(m.UserId, m.DisplayName, null, showEmail ? m.Email : null, m.Role, m.JoinedAtUtc)));
    }

    /// <summary>
    /// Kvietimo priėmimas. Kvietimas pažymimas USED sąlyginiu UPDATE (<c>WHERE status = 'Pending'</c>) –
    /// jei du prisijungimai lenktyniauja, tik vienas pakeičia eilutę, kitas gauna 409 INVITATION_USED.
    /// </summary>
    private static async Task<IResult> Join(
        Guid workspaceId, JoinWorkspaceRequest request, WorkspaceDbContext db, OutboxWriter outbox,
        TimeProvider time, HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var hasToken = !string.IsNullOrEmpty(request.InvitationToken);
        var hasId = request.InvitationId is not null;
        if (hasToken == hasId)
            throw ApiException.Validation("invitationToken", hasToken ? FieldErrorCodes.NotAllowed : FieldErrorCodes.Required,
                "Provide exactly one of invitationToken or invitationId.");

        Invitation? invitation;
        if (hasToken)
        {
            var hash = SecureTokens.Hash(request.InvitationToken!);
            invitation = await db.Invitations.FirstOrDefaultAsync(i => i.TokenHash == hash, ct);
        }
        else
        {
            invitation = await db.Invitations.FirstOrDefaultAsync(i => i.Id == request.InvitationId, ct);
        }

        if (invitation is null || invitation.WorkspaceId != workspaceId)
            throw ApiException.NotFound();

        var myEmail = await db.UserProfiles.Where(p => p.UserId == me).Select(p => p.Email).FirstOrDefaultAsync(ct)
            // Profilio projekcija dar neatėjo (ką tik užsiregistravus) – laikina būsena, klientas gali kartoti.
            ?? throw ApiException.DependencyUnavailable(retryAfterSeconds: 1);

        if (!string.Equals(invitation.Email, myEmail, StringComparison.Ordinal))
            throw new ApiException(ErrorCodes.InvitationEmailMismatch);

        if (await db.Memberships.AnyAsync(m => m.WorkspaceId == workspaceId && m.UserId == me, ct))
            throw new ApiException(ErrorCodes.AlreadyMember);

        var now = time.UtcNowMs();
        switch (invitation.EffectiveStatus(now))
        {
            case InvitationStatus.Used: throw new ApiException(ErrorCodes.InvitationUsed);
            case InvitationStatus.Revoked: throw new ApiException(ErrorCodes.InvitationRevoked);
            case InvitationStatus.Expired: throw new ApiException(ErrorCodes.InvitationExpired);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var claimed = await db.Invitations
            .Where(i => i.Id == invitation.Id && i.Status == InvitationStatus.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Status, InvitationStatus.Used)
                .SetProperty(i => i.UsedAtUtc, now)
                .SetProperty(i => i.UsedByUserId, me), ct);
        if (claimed == 0)
            throw new ApiException(ErrorCodes.InvitationUsed);

        db.Memberships.Add(new Membership { WorkspaceId = workspaceId, UserId = me, Role = WorkspaceRole.Member, JoinedAtUtc = now });
        var version = await db.NextMembershipVersionAsync(workspaceId, me, ct);
        outbox.Enqueue(db, EventTypes.WorkspaceMemberAdded, workspaceId, workspaceId,
            new MembershipChanged(me, WorkspaceRole.Member, version));

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ApiException(ErrorCodes.AlreadyMember);
        }
        await tx.CommitAsync(ct);

        var displayName = await db.UserProfiles.Where(p => p.UserId == me).Select(p => p.DisplayName).FirstAsync(ct);
        return Results.Created((string?)null,
            new MemberDto(me, displayName, null, null, WorkspaceRole.Member, now));
    }

    /// <summary>Tik OWNER keičia MEMBER ↔ ADMINISTRATOR. OWNER reikšmė ar OWNER rolės keitimas → 422 USE_OWNERSHIP_TRANSFER.</summary>
    private static async Task<IResult> ChangeRole(
        Guid workspaceId, Guid userId, ChangeRoleRequest request, WorkspaceDbContext db, OutboxWriter outbox,
        HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockWorkspaceAsync(workspaceId, ct);
        var mine = await db.RequireMemberAsync(workspaceId, me, ct);
        if (!AccessRules.IsOwner(mine.Role))
            throw ApiException.Forbidden();

        if (request.Role is not { } role)
            throw ApiException.Validation("role", FieldErrorCodes.Required, "Role is required.");
        var target = await db.Memberships.FirstOrDefaultAsync(m => m.WorkspaceId == workspaceId && m.UserId == userId, ct)
            ?? throw ApiException.NotFound();
        if (role == WorkspaceRole.Owner || target.Role == WorkspaceRole.Owner)
            throw new ApiException(ErrorCodes.UseOwnershipTransfer);

        if (target.Role != role)
        {
            target.Role = role;
            var version = await db.NextMembershipVersionAsync(workspaceId, userId, ct);
            outbox.Enqueue(db, EventTypes.WorkspaceRoleChanged, workspaceId, workspaceId, new MembershipChanged(userId, role, version));
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);

        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
        return Results.Ok(new MemberDto(userId, profile?.DisplayName ?? WorkspaceGuard.UnknownUserName, null,
            profile?.Email, target.Role, target.JoinedAtUtc));
    }

    /// <summary>
    /// Išėjimas (savo userId) arba kito nario šalinimas. OWNER išeiti negali → 409 OWNER_MUST_TRANSFER.
    /// Kartu ištrinami jo kanalų dalyvavimai, bet siunčiamas tik vienas workspace.member-removed –
    /// Messaging pats atšaukia prieigą prie visų to workspace pokalbių (sutarta su Roku).
    /// </summary>
    private static async Task<IResult> Remove(
        Guid workspaceId, Guid userId, WorkspaceDbContext db, OutboxWriter outbox, HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockWorkspaceAsync(workspaceId, ct);
        var mine = await db.RequireMemberAsync(workspaceId, me, ct);
        var target = await db.Memberships.FirstOrDefaultAsync(m => m.WorkspaceId == workspaceId && m.UserId == userId, ct)
            ?? throw ApiException.NotFound();

        if (userId == me)
        {
            if (AccessRules.IsOwner(mine.Role))
                throw new ApiException(ErrorCodes.OwnerMustTransfer);
        }
        else if (!AccessRules.CanRemoveMember(mine.Role, target.Role))
        {
            throw ApiException.Forbidden();
        }

        db.Memberships.Remove(target);
        await db.ChannelParticipants
            .Where(p => p.UserId == userId && db.Channels.Any(c => c.Id == p.ChannelId && c.WorkspaceId == workspaceId))
            .ExecuteDeleteAsync(ct);
        var version = await db.NextMembershipVersionAsync(workspaceId, userId, ct);
        outbox.Enqueue(db, EventTypes.WorkspaceMemberRemoved, workspaceId, workspaceId, new MembershipChanged(userId, null, version));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return Results.NoContent();
    }

    /// <summary>
    /// Atomiškai: naujas narys tampa OWNER, buvęs OWNER – ADMINISTRATOR, workspace.ownerUserId atnaujinamas.
    /// Du workspace.role-changed įvykiai (po vieną kiekvienam vartotojui) toje pačioje transakcijoje.
    /// </summary>
    private static async Task<IResult> TransferOwnership(
        Guid workspaceId, TransferOwnershipRequest request, WorkspaceDbContext db, OutboxWriter outbox,
        HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockWorkspaceAsync(workspaceId, ct);
        var mine = await db.RequireMemberAsync(workspaceId, me, ct);
        if (!AccessRules.IsOwner(mine.Role))
            throw ApiException.Forbidden();

        if (request.NewOwnerUserId is not { } newOwnerId)
            throw ApiException.Validation("newOwnerUserId", FieldErrorCodes.Required, "New owner is required.");
        if (newOwnerId == me)
            throw ApiException.Validation("newOwnerUserId", FieldErrorCodes.NotAllowed, "You already own this workspace.");

        var members = await db.Memberships
            .Where(m => m.WorkspaceId == workspaceId && (m.UserId == me || m.UserId == newOwnerId))
            .ToListAsync(ct);
        var newOwner = members.FirstOrDefault(m => m.UserId == newOwnerId) ?? throw new ApiException(ErrorCodes.NotAMember);
        var previousOwner = members.Single(m => m.UserId == me);

        newOwner.Role = WorkspaceRole.Owner;
        previousOwner.Role = WorkspaceRole.Administrator;
        var workspace = await db.Workspaces.FirstAsync(w => w.Id == workspaceId, ct);
        workspace.OwnerUserId = newOwnerId;

        foreach (var member in new[] { newOwner, previousOwner })
        {
            var version = await db.NextMembershipVersionAsync(workspaceId, member.UserId, ct);
            outbox.Enqueue(db, EventTypes.WorkspaceRoleChanged, workspaceId, workspaceId,
                new MembershipChanged(member.UserId, member.Role, version));
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var memberCount = await db.Memberships.CountAsync(m => m.WorkspaceId == workspaceId, ct);
        return Results.Created($"/api/v1/workspaces/{workspaceId}",
            new WorkspaceDto(workspace.Id, workspace.Name, newOwnerId, WorkspaceRole.Administrator, memberCount, workspace.CreatedAtUtc));
    }
}
