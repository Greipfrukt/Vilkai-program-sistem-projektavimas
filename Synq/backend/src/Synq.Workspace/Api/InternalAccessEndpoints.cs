using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Http;
using Synq.Workspace.Data;
using Synq.Workspace.Domain;

namespace Synq.Workspace.Api;

/// <summary>
/// Vidiniai prieigos endpoint'ai (P-09, NFR-008). Kiti servisai (Messaging, Search...) teisių patys nesprendžia –
/// klausia čia. Visos taisyklės – <see cref="AccessRules"/>.
/// <para>Nežinomas vartotojas / workspace / kanalas / veiksmas → <c>allowed: false</c> (fail closed).</para>
/// </summary>
public static class InternalAccessEndpoints
{
    public static void MapInternalAccessEndpoints(this IEndpointRouteBuilder app)
    {
        var internalApi = app.MapGroup("/internal/v1").RequireInternalToken();
        internalApi.MapGet("/access", CheckAccess);
        internalApi.MapGet("/workspaces/{workspaceId:guid}/users/{userId:guid}/channel-ids", ChannelIds);
    }

    /// <example>GET /internal/v1/access?userId=…&amp;workspaceId=…&amp;channelId=…&amp;action=channel.write</example>
    private static async Task<IResult> CheckAccess(
        Guid userId, Guid workspaceId, Guid? channelId, string action, WorkspaceDbContext db, CancellationToken ct)
    {
        if (!AccessRules.AllActions.Contains(action))
            return Results.Ok(new AccessDecisionDto(false, null, null));

        var role = await db.Memberships.AsNoTracking()
            .Where(m => m.WorkspaceId == workspaceId && m.UserId == userId)
            .Select(m => (WorkspaceRole?)m.Role)
            .FirstOrDefaultAsync(ct);

        ChannelAccess? channelAccess = null;
        bool? channelArchived = null;
        if (channelId is { } cid)
        {
            var channel = await db.Channels.AsNoTracking()
                .Where(c => c.Id == cid && c.WorkspaceId == workspaceId)
                .Select(c => new { c.Visibility, c.Archived, IsParticipant = c.Participants.Any(p => p.UserId == userId) })
                .FirstOrDefaultAsync(ct);
            if (channel is not null)
            {
                channelArchived = channel.Archived;
                channelAccess = AccessRules.ForChannel(role, channel.Visibility, channel.Archived, channel.IsParticipant);
            }
        }

        var allowed = AccessRules.IsAllowed(action, role, channelAccess);
        return Results.Ok(new AccessDecisionDto(allowed, role, channelArchived));
    }

    /// <summary>Kanalai, kuriuos vartotojas gali skaityti (Search filtruoja rezultatus pagal juos).</summary>
    private static async Task<IResult> ChannelIds(Guid workspaceId, Guid userId, WorkspaceDbContext db, CancellationToken ct)
    {
        var role = await db.Memberships.AsNoTracking()
            .Where(m => m.WorkspaceId == workspaceId && m.UserId == userId)
            .Select(m => (WorkspaceRole?)m.Role)
            .FirstOrDefaultAsync(ct);
        if (role is null)
            return Results.Ok(new ChannelIdsDto([]));

        var isManager = AccessRules.CanManageChannels(role);
        var ids = await db.Channels.AsNoTracking()
            .Where(c => c.WorkspaceId == workspaceId &&
                (isManager || c.Visibility == ChannelVisibility.Public || c.Participants.Any(p => p.UserId == userId)))
            .Select(c => c.Id)
            .ToListAsync(ct);
        return Results.Ok(new ChannelIdsDto(ids));
    }
}
