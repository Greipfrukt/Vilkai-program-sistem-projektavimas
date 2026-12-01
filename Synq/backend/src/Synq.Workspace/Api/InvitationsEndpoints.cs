using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Http;
using Synq.Common.Security;
using Synq.Common.Time;
using Synq.Workspace.Data;
using Synq.Workspace.Data.Entities;
using Synq.Workspace.Domain;

namespace Synq.Workspace.Api;

/// <summary>
/// Kvietimai (P-06, FR-005): kūrimas, workspace'o laukiantys, atšaukimas, mano kvietimai, peržiūra be prisijungimo.
/// Priėmimas – <see cref="MembersEndpoints"/> (POST /workspaces/{id}/members).
/// </summary>
public static class InvitationsEndpoints
{
    public static void MapInvitationsEndpoints(this IEndpointRouteBuilder app)
    {
        var workspaceInvitations = app.MapGroup("/api/v1/workspaces/{workspaceId:guid}/invitations");
        workspaceInvitations.MapPost("", Create);
        workspaceInvitations.MapGet("", ListForWorkspace);
        workspaceInvitations.MapDelete("/{invitationId:guid}", Revoke);

        var invitations = app.MapGroup("/api/v1/invitations");
        invitations.MapGet("", ListMine);
        invitations.MapGet("/{token:regex(^[A-Za-z0-9_-]{{43}}$)}", Preview);
    }

    /// <summary>
    /// Sukuria kvietimą ir grąžina nuorodą <b>vieną kartą</b> (DB saugomas tik tokeno hash, todėl vėliau jos atkurti neįmanoma).
    /// Ankstesnis PENDING kvietimas tam pačiam el. paštui atšaukiamas.
    /// </summary>
    private static async Task<IResult> Create(
        Guid workspaceId, CreateInvitationRequest request, WorkspaceDbContext db, TimeProvider time,
        IConfiguration configuration, HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var v = new Validator();
        var email = v.Email("email", request.Email);
        v.ThrowIfInvalid();
        await db.RequireManagerAsync(workspaceId, me, ct);

        var alreadyMember = await (
            from m in db.Memberships
            join p in db.UserProfiles on m.UserId equals p.UserId
            where m.WorkspaceId == workspaceId && p.Email == email
            select m).AnyAsync(ct);
        if (alreadyMember)
            throw new ApiException(ErrorCodes.AlreadyMember);

        var now = time.UtcNowMs();
        var token = SecureTokens.Generate();
        var invitation = new Invitation
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Email = email,
            TokenHash = SecureTokens.Hash(token),
            InvitedByUserId = me,
            Status = InvitationStatus.Pending,
            CreatedAtUtc = now,
            ExpiresAtUtc = now + InvitationRules.Lifetime,
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Invitations
            .Where(i => i.WorkspaceId == workspaceId && i.Email == email && i.Status == InvitationStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, InvitationStatus.Revoked), ct);
        db.Invitations.Add(invitation);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var dto = (await LoadDtosAsync(db, db.Invitations.Where(i => i.Id == invitation.Id), now, ct))[0];
        var webUrl = (configuration["Web:PublicUrl"] ?? "http://localhost:5173").TrimEnd('/');
        var created = new CreatedInvitationDto(dto.Id, dto.WorkspaceId, dto.WorkspaceName, dto.Email, dto.InvitedBy,
            dto.Status, dto.CreatedAtUtc, dto.ExpiresAtUtc, $"{webUrl}/invite/{token}");
        return Results.Created((string?)null, created);
    }

    private static async Task<IResult> ListForWorkspace(
        Guid workspaceId, WorkspaceDbContext db, TimeProvider time, HttpContext http, int? offset, int? limit, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var page = PageRequest.From(offset, limit);
        await db.RequireManagerAsync(workspaceId, me, ct);

        var now = time.UtcNowMs();
        var query = db.Invitations.AsNoTracking()
            .Where(i => i.WorkspaceId == workspaceId && i.Status == InvitationStatus.Pending && i.ExpiresAtUtc > now);
        return Results.Ok(await PageAsync(db, query, page, now, ct));
    }

    private static async Task<IResult> Revoke(
        Guid workspaceId, Guid invitationId, WorkspaceDbContext db, HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        await db.RequireManagerAsync(workspaceId, me, ct);

        var invitation = await db.Invitations.FirstOrDefaultAsync(i => i.Id == invitationId && i.WorkspaceId == workspaceId, ct)
            ?? throw ApiException.NotFound();
        if (invitation.Status == InvitationStatus.Used)
            throw ApiException.NotFound();

        invitation.Status = InvitationStatus.Revoked;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Laukiantys kvietimai mano el. paštui (iš profilio projekcijos).</summary>
    private static async Task<IResult> ListMine(
        WorkspaceDbContext db, TimeProvider time, HttpContext http, int? offset, int? limit, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var page = PageRequest.From(offset, limit);
        var myEmail = await db.UserProfiles.Where(p => p.UserId == me).Select(p => p.Email).FirstOrDefaultAsync(ct);
        var now = time.UtcNowMs();
        if (myEmail is null)
            return Results.Ok(new Page<InvitationDto>([], 0, page.Offset, page.Limit));

        var query = db.Invitations.AsNoTracking()
            .Where(i => i.Email == myEmail && i.Status == InvitationStatus.Pending && i.ExpiresAtUtc > now);
        return Results.Ok(await PageAsync(db, query, page, now, ct));
    }

    /// <summary>Peržiūra be prisijungimo (gateway praleidžia be sesijos). El. paštas maskuojamas.</summary>
    private static async Task<IResult> Preview(string token, WorkspaceDbContext db, TimeProvider time, CancellationToken ct)
    {
        var hash = SecureTokens.Hash(token);
        var row = await (
            from i in db.Invitations.AsNoTracking()
            where i.TokenHash == hash
            join p in db.UserProfiles on i.InvitedByUserId equals p.UserId into inviters
            from p in inviters.DefaultIfEmpty()
            select new { Invitation = i, WorkspaceName = i.Workspace.Name, Inviter = p != null ? p.DisplayName : null })
            .FirstOrDefaultAsync(ct) ?? throw ApiException.NotFound();

        var invitation = row.Invitation;
        return Results.Ok(new InvitationPreviewDto(
            invitation.WorkspaceId, row.WorkspaceName, row.Inviter ?? WorkspaceGuard.UnknownUserName,
            InvitationRules.MaskEmail(invitation.Email), invitation.EffectiveStatus(time.UtcNowMs()), invitation.ExpiresAtUtc));
    }

    private static async Task<Page<InvitationDto>> PageAsync(
        WorkspaceDbContext db, IQueryable<Invitation> query, PageRequest page, DateTime now, CancellationToken ct)
    {
        var total = await query.CountAsync(ct);
        var items = await LoadDtosAsync(db,
            query.OrderByDescending(i => i.CreatedAtUtc).ThenBy(i => i.Id).Skip(page.Offset).Take(page.Limit), now, ct);
        return new Page<InvitationDto>(items, total, page.Offset, page.Limit);
    }

    private static async Task<List<InvitationDto>> LoadDtosAsync(
        WorkspaceDbContext db, IQueryable<Invitation> query, DateTime now, CancellationToken ct)
    {
        var rows = await (
            from i in query
            join p in db.UserProfiles on i.InvitedByUserId equals p.UserId into inviters
            from p in inviters.DefaultIfEmpty()
            select new { Invitation = i, WorkspaceName = i.Workspace.Name, Inviter = p != null ? p.DisplayName : null })
            .ToListAsync(ct);

        // Po join SQL tvarka negarantuota – surūšiuojame (naujausi pirmi) jau atmintyje.
        return rows.OrderByDescending(r => r.Invitation.CreatedAtUtc).ThenBy(r => r.Invitation.Id).Select(r => new InvitationDto(
            r.Invitation.Id, r.Invitation.WorkspaceId, r.WorkspaceName, r.Invitation.Email,
            new UserRef(r.Invitation.InvitedByUserId, r.Inviter ?? WorkspaceGuard.UnknownUserName),
            r.Invitation.EffectiveStatus(now), r.Invitation.CreatedAtUtc, r.Invitation.ExpiresAtUtc)).ToList();
    }
}
