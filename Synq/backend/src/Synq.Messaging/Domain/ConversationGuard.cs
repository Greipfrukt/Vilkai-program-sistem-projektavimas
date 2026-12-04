using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Messaging.Clients;
using Synq.Messaging.Data;
using Synq.Messaging.Data.Entities;

namespace Synq.Messaging.Domain;

public enum ConversationAccessLevel { Read, Write }

/// <summary>
/// „Ar galiu skaityti / rašyti šį pokalbį?“ (R-03).
/// <list type="bullet">
/// <item>Pokalbio nėra → 404.</item>
/// <item>CHANNEL → Workspace <c>/internal/v1/access</c> (channel.read / channel.write); nepasiekiamas → 503 (fail closed).
/// Rašymas į archyvuotą kanalą, kurį galiu skaityti → 403 CHANNEL_ARCHIVED.</item>
/// <item>DIRECT / GROUP → tik dalyviai (eilutė be <c>via_role</c>). Pašalinus iš workspace, dalyvio eilutės ištrinamos.</item>
/// </list>
/// </summary>
public sealed class ConversationGuard(MessagingDbContext db, IWorkspaceAccess access)
{
    public async Task<Conversation> RequireAsync(Guid conversationId, Guid userId, ConversationAccessLevel level, CancellationToken ct)
    {
        var conversation = await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == conversationId, ct)
            ?? throw ApiException.NotFound();
        await RequireAsync(conversation, userId, level, ct);
        return conversation;
    }

    public async Task RequireAsync(Conversation conversation, Guid userId, ConversationAccessLevel level, CancellationToken ct)
    {
        if (conversation.Type != ConversationType.Channel)
        {
            var isParticipant = await db.Participants.AnyAsync(
                p => p.ConversationId == conversation.Id && p.UserId == userId && !p.ViaRole, ct);
            if (!isParticipant)
                throw ApiException.Forbidden();
            return;
        }

        if (level == ConversationAccessLevel.Read)
        {
            var read = await access.CheckAsync(userId, conversation.WorkspaceId, conversation.Id, AccessActions.ChannelRead, ct);
            if (!read.Allowed)
                throw ApiException.Forbidden();
            return;
        }

        var write = await access.CheckAsync(userId, conversation.WorkspaceId, conversation.Id, AccessActions.ChannelWrite, ct);
        if (write.Allowed)
            return;

        if (write.ChannelArchived == true)
        {
            var read = await access.CheckAsync(userId, conversation.WorkspaceId, conversation.Id, AccessActions.ChannelRead, ct);
            if (read.Allowed)
                throw new ApiException(ErrorCodes.ChannelArchived);
        }
        throw ApiException.Forbidden();
    }
}
