using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Time;
using Synq.Messaging.Clients;
using Synq.Messaging.Data;
using Synq.Messaging.Data.Entities;

namespace Synq.Messaging.Domain;

/// <summary>
/// Žinutės redagavimas ir trynimas (R-06, FR-016, FR-019).
/// Abu veiksmai užrakina žinutės eilutę (<c>SELECT … FOR UPDATE</c>), todėl lygiagretūs redagavimai su ta pačia
/// <c>expectedEditVersion</c> baigiasi vienu 200 ir vienu 409, o dvigubas trynimas – 204 ir 404.
/// </summary>
public sealed class MessageEditor(
    MessagingDbContext db,
    ConversationGuard guard,
    IWorkspaceAccess access,
    MentionResolver mentionResolver,
    MessageReader reader,
    OutboxWriter outbox,
    TimeProvider time)
{
    public const string ModerationDeleteAction = "message.delete";

    /// <summary>Redaguoti gali tik autorius, kol pokalbyje dar gali rašyti (archyvuotas kanalas → 403 CHANNEL_ARCHIVED).</summary>
    public async Task<MessageModel> EditAsync(Guid messageId, Guid userId, string text, int expectedEditVersion, CancellationToken ct)
    {
        var snapshot = await FindLiveAsync(messageId, ct);
        var conversation = await guard.RequireAsync(snapshot.ConversationId, userId, ConversationAccessLevel.Write, ct);
        if (snapshot.SenderId != userId || snapshot.Kind != MessageKind.User)
            throw ApiException.Forbidden();

        var mentions = await mentionResolver.ResolveAsync(conversation.WorkspaceId, text, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var message = await LockAsync(messageId, ct);
        if (message.Deleted)
            throw ApiException.NotFound();
        if (message.EditVersion != expectedEditVersion)
            throw new ApiException(ErrorCodes.EditConflict);

        message.Text = text;
        message.EditVersion++;
        message.EditedAtUtc = time.UtcNowMs();

        await db.Mentions.Where(m => m.MessageId == messageId).ExecuteDeleteAsync(ct);
        db.Mentions.AddRange(mentions.Select(id => new MessageMention { MessageId = messageId, UserId = id }));

        outbox.Enqueue(db, EventTypes.MessageUpdated, conversation.Id, conversation.WorkspaceId,
            new MessageUpdated(messageId, conversation.Id, text, message.EditVersion, mentions));

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        db.ChangeTracker.Clear();
        var saved = await db.Messages.AsNoTracking().SingleAsync(m => m.Id == messageId, ct);
        return await reader.ToModelAsync(saved, userId, ct);
    }

    /// <summary>
    /// Autorius trina savo žinutę (AUTHOR), kol gali rašyti pokalbyje. Kitų žinutes kanale gali trinti tik turintis
    /// <c>message.moderate</c> (OWNER / ADMINISTRATOR, kai kanalą gali skaityti) – tada MODERATOR ir audito įrašas.
    /// DM ir grupėse moderavimo nėra – svetimos žinutės trynimas → 403.
    /// Lieka tombstone: tekstas, paminėjimai ir reakcijos pašalinami, seq išlieka.
    /// </summary>
    public async Task DeleteAsync(Guid messageId, Guid userId, string? reason, CancellationToken ct)
    {
        var snapshot = await FindLiveAsync(messageId, ct);
        var conversation = await db.Conversations.AsNoTracking().SingleAsync(c => c.Id == snapshot.ConversationId, ct);

        DeletedBy deletedBy;
        if (snapshot.SenderId == userId)
        {
            await guard.RequireAsync(conversation, userId, ConversationAccessLevel.Write, ct);
            deletedBy = DeletedBy.Author;
        }
        else
        {
            if (conversation.Type != ConversationType.Channel)
            {
                await guard.RequireAsync(conversation, userId, ConversationAccessLevel.Read, ct);
                throw ApiException.Forbidden();
            }
            var moderate = await access.CheckAsync(userId, conversation.WorkspaceId, conversation.Id, AccessActions.MessageModerate, ct);
            if (!moderate.Allowed)
            {
                // Neskaitančiam kanalo – tas pats 403, kaip ir bet kuriam kitam jo veiksmui.
                throw ApiException.Forbidden();
            }
            deletedBy = DeletedBy.Moderator;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var message = await LockAsync(messageId, ct);
        if (message.Deleted)
            throw ApiException.NotFound();

        var now = time.UtcNowMs();
        message.Deleted = true;
        message.DeletedBy = deletedBy;
        message.DeletedAtUtc = now;
        message.Text = null;

        await db.Mentions.Where(m => m.MessageId == messageId).ExecuteDeleteAsync(ct);
        await db.Reactions.Where(r => r.MessageId == messageId).ExecuteDeleteAsync(ct);

        if (deletedBy == DeletedBy.Moderator)
        {
            db.AuditRecords.Add(new AuditRecord
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = conversation.WorkspaceId,
                ActorUserId = userId,
                Action = ModerationDeleteAction,
                MessageId = messageId,
                Reason = reason,
                CreatedAtUtc = now,
            });
        }

        outbox.Enqueue(db, EventTypes.MessageDeleted, conversation.Id, conversation.WorkspaceId,
            new MessageDeleted(messageId, conversation.Id, message.Seq, [], deletedBy));

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Ištrinta žinutė redagavimui ir trynimui elgiasi kaip neegzistuojanti → 404.</summary>
    private async Task<Message> FindLiveAsync(Guid messageId, CancellationToken ct)
    {
        var message = await db.Messages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == messageId, ct);
        if (message is null || message.Deleted)
            throw ApiException.NotFound();
        return message;
    }

    /// <summary>ToListAsync, ne SingleAsync – kad EF nevyniotų FOR UPDATE užklausos į subquery.</summary>
    private async Task<Message> LockAsync(Guid messageId, CancellationToken ct) =>
        (await db.Messages
            .FromSql($"SELECT * FROM messaging.messages WHERE id = {messageId} FOR UPDATE")
            .ToListAsync(ct)).Single();
}
