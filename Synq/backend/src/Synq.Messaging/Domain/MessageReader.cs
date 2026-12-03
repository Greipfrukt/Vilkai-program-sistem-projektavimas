using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Messaging.Data;
using Synq.Messaging.Data.Entities;

namespace Synq.Messaging.Domain;

/// <summary>
/// Žinučių paverstimas yaml <c>Message</c> forma: siuntėjo vardas (projekcija), paminėjimai ir reakcijų suvestinė
/// su <c>reactedByMe</c> konkrečiam žiūrovui. Visi papildomi duomenys užkraunami trimis užklausomis visam puslapiui.
/// </summary>
public sealed class MessageReader(MessagingDbContext db)
{
    public const string UnknownUserName = "Unknown user";

    public async Task<MessageModel> ToModelAsync(Message message, Guid viewerId, CancellationToken ct) =>
        (await ToModelsAsync([message], viewerId, ct))[0];

    public async Task<IReadOnlyList<MessageModel>> ToModelsAsync(IReadOnlyList<Message> messages, Guid viewerId, CancellationToken ct)
    {
        if (messages.Count == 0)
            return [];

        var ids = messages.Select(m => m.Id).ToList();
        var senderIds = messages.Select(m => m.SenderId).Distinct().ToList();

        var names = await UserNamesAsync(senderIds, ct);

        var mentions = (await db.Mentions.AsNoTracking()
                .Where(m => ids.Contains(m.MessageId))
                .ToListAsync(ct))
            .ToLookup(m => m.MessageId, m => m.UserId);

        var reactions = (await db.Reactions.AsNoTracking()
                .Where(r => ids.Contains(r.MessageId))
                .GroupBy(r => new { r.MessageId, r.Emoji })
                .Select(g => new
                {
                    g.Key.MessageId,
                    g.Key.Emoji,
                    Count = g.Count(),
                    Mine = g.Count(r => r.UserId == viewerId),
                    First = g.Min(r => r.CreatedAtUtc),
                })
                .ToListAsync(ct))
            .ToLookup(r => r.MessageId);

        return messages.Select(m => new MessageModel
        {
            Id = m.Id,
            ConversationId = m.ConversationId,
            Seq = m.Seq,
            ClientRequestId = m.ClientRequestId,
            Kind = m.Kind,
            Sender = new UserRef(m.SenderId, names.GetValueOrDefault(m.SenderId, UnknownUserName)),
            Text = m.Deleted ? null : m.Text,
            MentionedUserIds = m.Deleted ? [] : mentions[m.Id].ToList(),
            ParentMessageId = m.ParentMessageId,
            ReplyCount = m.ReplyCount,
            LastReplyAtUtc = m.LastReplyAtUtc,
            Reactions = m.Deleted
                ? []
                : reactions[m.Id].OrderBy(r => r.First).ThenBy(r => r.Emoji, StringComparer.Ordinal)
                    .Select(r => new ReactionSummary(r.Emoji, r.Count, r.Mine > 0)).ToList(),
            DocumentId = m.DocumentId,
            CreatedAtUtc = m.CreatedAtUtc,
            EditVersion = m.EditVersion,
            EditedAtUtc = m.EditedAtUtc,
            Deleted = m.Deleted,
            DeletedBy = m.DeletedBy,
        }).ToList();
    }

    public async Task<Dictionary<Guid, string>> UserNamesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct) =>
        await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.UserId))
            .ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);
}
