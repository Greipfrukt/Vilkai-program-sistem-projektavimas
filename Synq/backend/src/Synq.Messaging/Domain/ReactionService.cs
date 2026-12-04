using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Time;
using Synq.Messaging.Data;
using Synq.Messaging.Data.Entities;

namespace Synq.Messaging.Domain;

/// <summary>
/// Reakcijos (R-07, FR-018). PK (message_id, user_id, emoji), todėl PUT/DELETE idempotentiški:
/// pakartojus nieko nekeičia ir <c>reaction.changed</c> neišsiunčia. Reaguoti gali tas, kas gali rašyti pokalbyje
/// (archyvuotas kanalas → 403 CHANNEL_ARCHIVED); ištrinta žinutė → 404.
/// </summary>
public sealed class ReactionService(
    MessagingDbContext db,
    ConversationGuard guard,
    MessageReader reader,
    OutboxWriter outbox,
    TimeProvider time)
{
    public async Task<IReadOnlyList<ReactionSummary>> AddAsync(Guid messageId, Guid userId, string emoji, CancellationToken ct)
    {
        var (message, conversation) = await RequireAsync(messageId, userId, emoji, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockLiveMessageAsync(messageId, ct);

        var inserted = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO messaging.reactions (message_id, user_id, emoji, created_at_utc)
            VALUES ({messageId}, {userId}, {emoji}, {time.UtcNowMs()})
            ON CONFLICT DO NOTHING
            """, ct);
        if (inserted > 0)
            await EnqueueChangedAsync(conversation, messageId, userId, emoji, added: true, ct);
        await tx.CommitAsync(ct);

        return (await reader.ToModelAsync(message, userId, ct)).Reactions;
    }

    public async Task RemoveAsync(Guid messageId, Guid userId, string emoji, CancellationToken ct)
    {
        var (_, conversation) = await RequireAsync(messageId, userId, emoji, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockLiveMessageAsync(messageId, ct);

        var removed = await db.Reactions
            .Where(r => r.MessageId == messageId && r.UserId == userId && r.Emoji == emoji)
            .ExecuteDeleteAsync(ct);
        if (removed > 0)
            await EnqueueChangedAsync(conversation, messageId, userId, emoji, added: false, ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Reakcijų pakeitimai vienai žinutei vykdomi po vieną (FOR UPDATE žinutės eilutei). Kitaip lygiagretūs
    /// pakeitimai neberėtų vienas kito, o reaction.changed nešiotų pasenusius skaičius (pvz. du įvykiai su
    /// count = 1, nors reakcijų dvi). Užraktas taip pat sutvarko lenktynes su trynimu: ištrinta žinutė → 404.
    /// ToListAsync, ne SingleAsync – kad EF nevyniotų FOR UPDATE užklausos į subquery.
    /// </summary>
    private async Task LockLiveMessageAsync(Guid messageId, CancellationToken ct)
    {
        var locked = (await db.Messages
            .FromSql($"SELECT * FROM messaging.messages WHERE id = {messageId} FOR UPDATE")
            .AsNoTracking()
            .ToListAsync(ct)).Single();
        if (locked.Deleted)
            throw ApiException.NotFound();
    }

    private async Task<(Message Message, Conversation Conversation)> RequireAsync(Guid messageId, Guid userId, string emoji, CancellationToken ct)
    {
        var message = await db.Messages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == messageId, ct);
        if (message is null || message.Deleted)
            throw ApiException.NotFound();
        var conversation = await guard.RequireAsync(message.ConversationId, userId, ConversationAccessLevel.Write, ct);
        if (!EmojiCatalog.IsSupported(emoji))
            throw new ApiException(ErrorCodes.UnknownEmoji);
        return (message, conversation);
    }

    /// <summary>counts – visų žinutės reakcijų skaičiai po pakeitimo (tos pačios transakcijos būsena).</summary>
    private async Task EnqueueChangedAsync(Conversation conversation, Guid messageId, Guid userId, string emoji, bool added, CancellationToken ct)
    {
        var counts = await db.Reactions.Where(r => r.MessageId == messageId)
            .GroupBy(r => r.Emoji)
            .Select(g => new { Emoji = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Emoji, x => x.Count, ct);

        outbox.Enqueue(db, EventTypes.ReactionChanged, conversation.Id, conversation.WorkspaceId,
            new ReactionChanged(messageId, conversation.Id, emoji, userId, added, counts));
        await db.SaveChangesAsync(ct);
    }
}
