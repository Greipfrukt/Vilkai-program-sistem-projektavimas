using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Common.Time;
using Synq.Workspace.Data;
using Synq.Workspace.Data.Entities;

namespace Synq.Workspace.Api;

/// <summary>
/// Kanalo dalyviai (P-08, FR-010):
/// <list type="bullet">
/// <item>PUBLIC: bet kuris narys prideda tik save (prisijungia);</item>
/// <item>PRIVATE: dalyvius prideda / šalina tik OWNER/ADMINISTRATOR;</item>
/// <item>bet kuris dalyvis gali išeiti pats.</item>
/// </list>
/// </summary>
public static class ParticipantsEndpoints
{
    public static void MapParticipantsEndpoints(this IEndpointRouteBuilder app)
    {
        var participants = app.MapGroup("/api/v1/channels/{channelId:guid}/participants");
        participants.MapGet("", List);
        participants.MapPost("", Add);
        participants.MapDelete("/{userId:guid}", Remove);
    }

    private static async Task<IResult> List(
        Guid channelId, WorkspaceDbContext db, HttpContext http, int? offset, int? limit, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var page = PageRequest.From(offset, limit);
        await db.RequireReadableChannelAsync(channelId, me, ct);

        var query =
            from cp in db.ChannelParticipants.AsNoTracking()
            where cp.ChannelId == channelId
            join p in db.UserProfiles on cp.UserId equals p.UserId into profiles
            from p in profiles.DefaultIfEmpty()
            orderby cp.JoinedAtUtc, cp.UserId
            select new ParticipantDto(cp.UserId, p != null ? p.DisplayName : WorkspaceGuard.UnknownUserName, null, cp.JoinedAtUtc);

        return Results.Ok(await query.ToPageAsync(page, ct));
    }

    private static async Task<IResult> Add(
        Guid channelId, AddParticipantRequest request, WorkspaceDbContext db, OutboxWriter outbox,
        TimeProvider time, HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var v = new Validator();
        var userId = v.Required("userId", request.UserId);
        v.ThrowIfInvalid();

        var (channel, membership, access) = await db.RequireReadableChannelAsync(channelId, me, ct);

        if (channel.Visibility == ChannelVisibility.Public)
        {
            if (userId != me)
                throw ApiException.Forbidden();
        }
        else
        {
            if (!access.CanManage)
                throw ApiException.Forbidden();
            if (!await db.Memberships.AnyAsync(m => m.WorkspaceId == channel.WorkspaceId && m.UserId == userId, ct))
                throw new ApiException(ErrorCodes.NotAMember);
        }

        var existing = await db.ChannelParticipants.AsNoTracking()
            .FirstOrDefaultAsync(p => p.ChannelId == channelId && p.UserId == userId, ct);
        if (existing is not null)
            return Results.Ok(await ToDtoAsync(db, existing, ct));

        if (channel.Archived)
            throw new ApiException(ErrorCodes.ChannelArchived);

        var participant = new ChannelParticipant { ChannelId = channelId, UserId = userId, JoinedAtUtc = time.UtcNowMs() };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.ChannelParticipants.Add(participant);
        var version = await db.NextMembershipVersionAsync(channelId, userId, ct);
        outbox.Enqueue(db, EventTypes.ChannelParticipantAdded, channelId, channel.WorkspaceId,
            new ChannelParticipantChanged(channelId, userId, version));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return Results.Created((string?)null, await ToDtoAsync(db, participant, ct));
    }

    private static async Task<IResult> Remove(
        Guid channelId, Guid userId, WorkspaceDbContext db, OutboxWriter outbox, HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var (channel, _, access) = await db.RequireReadableChannelAsync(channelId, me, ct);

        var removingSelf = userId == me;
        if (!removingSelf && !(channel.Visibility == ChannelVisibility.Private && access.CanManage))
            throw ApiException.Forbidden();

        var participant = await db.ChannelParticipants.FirstOrDefaultAsync(p => p.ChannelId == channelId && p.UserId == userId, ct)
            ?? throw ApiException.NotFound();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.ChannelParticipants.Remove(participant);
        var version = await db.NextMembershipVersionAsync(channelId, userId, ct);
        outbox.Enqueue(db, EventTypes.ChannelParticipantRemoved, channelId, channel.WorkspaceId,
            new ChannelParticipantChanged(channelId, userId, version));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return Results.NoContent();
    }

    private static async Task<ParticipantDto> ToDtoAsync(WorkspaceDbContext db, ChannelParticipant participant, CancellationToken ct)
    {
        var name = await db.UserProfiles.Where(p => p.UserId == participant.UserId).Select(p => p.DisplayName).FirstOrDefaultAsync(ct);
        return new ParticipantDto(participant.UserId, name ?? WorkspaceGuard.UnknownUserName, null, participant.JoinedAtUtc);
    }
}
