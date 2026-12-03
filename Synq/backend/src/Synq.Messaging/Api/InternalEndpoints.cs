using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Http;
using Synq.Messaging.Clients;
using Synq.Messaging.Data;

namespace Synq.Messaging.Api;

/// <summary>
/// Vidiniai endpoint'ai (X-Internal-Token, tik privatus tinklas):
/// <list type="bullet">
/// <item><c>GET /internal/v1/conversations/{id}/access?userId=</c> – File / Collaboration: ar vartotojas gali skaityti / rašyti.
/// Kanalams klausia Workspace; nežinomas pokalbis → abu false; Workspace nepasiekiamas → 503 (fail closed).</item>
/// <item><c>GET /internal/v1/workspaces/{id}/users/{userId}/conversation-ids</c> – Search: vartotojo DIRECT/GROUP pokalbiai.</item>
/// </list>
/// </summary>
public static class InternalEndpoints
{
    public static void MapMessagingInternalEndpoints(this IEndpointRouteBuilder app)
    {
        var internalApi = app.MapGroup("/internal/v1").RequireInternalToken();
        internalApi.MapGet("/conversations/{conversationId:guid}/access", ConversationAccess);
        internalApi.MapGet("/workspaces/{workspaceId:guid}/users/{userId:guid}/conversation-ids", ConversationIds);
    }

    private static async Task<IResult> ConversationAccess(
        Guid conversationId, Guid userId, MessagingDbContext db, IWorkspaceAccess access, CancellationToken ct)
    {
        var conversation = await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == conversationId, ct);
        if (conversation is null)
            return Results.Ok(new ConversationAccessDto(false, false));

        if (conversation.Type != ConversationType.Channel)
        {
            var isParticipant = await db.Participants.AnyAsync(p => p.ConversationId == conversationId && p.UserId == userId && !p.ViaRole, ct);
            return Results.Ok(new ConversationAccessDto(isParticipant, isParticipant));
        }

        var read = await access.CheckAsync(userId, conversation.WorkspaceId, conversationId, AccessActions.ChannelRead, ct);
        var write = await access.CheckAsync(userId, conversation.WorkspaceId, conversationId, AccessActions.ChannelWrite, ct);
        return Results.Ok(new ConversationAccessDto(read.Allowed, write.Allowed));
    }

    private static async Task<IResult> ConversationIds(Guid workspaceId, Guid userId, MessagingDbContext db, CancellationToken ct)
    {
        var ids = await db.Participants.AsNoTracking()
            .Where(p => p.UserId == userId && !p.ViaRole && p.Conversation.WorkspaceId == workspaceId
                && p.Conversation.Type != ConversationType.Channel)
            .Select(p => p.ConversationId)
            .ToListAsync(ct);
        return Results.Ok(new ConversationIdsDto(ids));
    }
}
