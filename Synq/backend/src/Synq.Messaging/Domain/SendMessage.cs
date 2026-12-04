using Microsoft.EntityFrameworkCore;
using Npgsql;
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

public sealed record SendCommand(Guid ClientRequestId, string Text, Guid? ParentMessageId);

/// <summary>Created = false – pakartotas clientRequestId (200 + originali žinutė, be naujo įvykio).</summary>
public sealed record SendResult(MessageModel Message, bool Created);

/// <summary>
/// Žinutės siuntimas (R-02, FR-011, NFR-005):
/// <list type="number">
/// <item>pakartotas (conversationId, clientRequestId) → originali žinutė, be naujo įvykio ir be limito skaičiavimo;</item>
/// <item>limitas 20 / 10 s vartotojui → 429 + Retry-After;</item>
/// <item>viena transakcija: pokalbio last_seq + 1 (UPDATE per EF ExecuteUpdate) -> žinutė + paminėjimai +
/// outbox <c>message.created</c>; atsakymas grąžinamas tik po commit.</item>
/// </list>
/// UPDATE laiko pokalbio eilutės užraktą iki commit, todėl siuntimai tame pačiame pokalbyje vyksta po vieną (net per
/// dvi instancijas), o seq nuoseklūs ir be tarpų; unikalūs indeksai - paskutinė apsauga.
/// </summary>
public sealed class MessageSender(
    MessagingDbContext db,
    OutboxWriter outbox,
    MessageReader reader,
    ISendRateLimiter rateLimiter,
    IWorkspaceAccess access,
    TimeProvider time,
    ILogger<MessageSender> logger)
{
    public async Task<SendResult> SendAsync(Conversation conversation, Guid senderId, SendCommand command, CancellationToken ct)
    {
        if (await FindReplayAsync(conversation.Id, command.ClientRequestId, senderId, ct) is { } replay)
            return replay;

        if (await rateLimiter.TryAcquireAsync(senderId, ct) is { } retryAfter)
        {
            // Lygiagretūs to paties clientRequestId pakartojimai kiekvienas paima leidimą, nors žinutė sukuriama viena.
            // Jei originalas jau įrašytas, pakartojimui grąžiname jį, o ne 429.
            if (await FindReplayAsync(conversation.Id, command.ClientRequestId, senderId, ct) is { } committed)
                return committed;
            throw new ApiException(ErrorCodes.RateLimited, retryAfterSeconds: retryAfter);
        }

        var mentions = await FilterMembersAsync(conversation.WorkspaceId, Mentions.Parse(command.Text), ct);

        try
        {
            var message = await InsertAsync(conversation.Id, senderId, command, mentions, ct);
            return new SendResult(await reader.ToModelAsync(message, senderId, ct), Created: true);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Du tokie patys pakartojimai lenktyniavo – laimėjo kitas; grąžiname jo įrašytą žinutę.
            db.ChangeTracker.Clear();
            if (await FindReplayAsync(conversation.Id, command.ClientRequestId, senderId, ct) is { } winner)
                return winner;
            throw;
        }
    }

    private async Task<Message> InsertAsync(
        Guid conversationId, Guid senderId, SendCommand command, IReadOnlyList<Guid> mentions, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Pirmiausia padidinam last_seq: UPDATE užrakina pokalbio eilutę iki commit, o po jo skaitom jau savo reikšmę.
        var now = time.UtcNowMs();
        await db.Conversations
            .Where(c => c.Id == conversationId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.LastSeq, c => c.LastSeq + 1)
                .SetProperty(c => c.LastMessageAtUtc, now), ct);
        var conversation = await db.Conversations.AsNoTracking().SingleAsync(c => c.Id == conversationId, ct);

        var message = new Message
        {
            Id = Guid.CreateVersion7(),
            ConversationId = conversationId,
            Seq = conversation.LastSeq,
            ClientRequestId = command.ClientRequestId,
            Kind = MessageKind.User,
            SenderId = senderId,
            Text = command.Text,
            ParentMessageId = command.ParentMessageId,
            CreatedAtUtc = now,
            Mentions = mentions.Select(id => new MessageMention { UserId = id }).ToList(),
        };
        db.Messages.Add(message);


        var participantIds = await db.Participants
            .Where(p => p.ConversationId == conversationId && !p.ViaRole)
            .Select(p => p.UserId)
            .ToListAsync(ct);

        var senderName = await db.Users.Where(u => u.UserId == senderId).Select(u => u.DisplayName).FirstOrDefaultAsync(ct)
            ?? MessageReader.UnknownUserName;

        outbox.Enqueue(db, EventTypes.MessageCreated, conversationId, conversation.WorkspaceId, new MessageCreated
        {
            Id = message.Id,
            ConversationId = conversationId,
            Seq = message.Seq,
            ClientRequestId = message.ClientRequestId,
            Kind = message.Kind,
            Sender = new UserRef(senderId, senderName),
            Text = message.Text,
            MentionedUserIds = mentions,
            ParentMessageId = message.ParentMessageId,
            CreatedAtUtc = now,
            ParticipantUserIds = participantIds,
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return message;
    }

    private async Task<SendResult?> FindReplayAsync(Guid conversationId, Guid clientRequestId, Guid senderId, CancellationToken ct)
    {
        var existing = await db.Messages.AsNoTracking()
            .FirstOrDefaultAsync(m => m.ConversationId == conversationId && m.ClientRequestId == clientRequestId, ct);
        if (existing is null)
            return null;

        // clientRequestId – kliento sugeneruotas; kitas vartotojas jo „atspėti“ ir perimti svetimos žinutės negali.
        if (existing.SenderId != senderId)
            throw ApiException.Validation("clientRequestId", FieldErrorCodes.NotAllowed, "This clientRequestId is already used.");

        return new SendResult(await reader.ToModelAsync(existing, senderId, ct), Created: false);
    }

    /// <summary>
    /// Paminėti gali būti tik workspace nariai. Pirmiausia – projekcija; nežinomus (projekcija dar neatnaujinta)
    /// tikrina Workspace. Jei jis nepasiekiamas – paminėjimas praleidžiamas, bet žinutė vis tiek išsiunčiama.
    /// </summary>
    private async Task<IReadOnlyList<Guid>> FilterMembersAsync(Guid workspaceId, IReadOnlyList<Guid> candidates, CancellationToken ct)
    {
        if (candidates.Count == 0)
            return [];

        var known = await db.WorkspaceMembers.AsNoTracking()
            .Where(m => m.WorkspaceId == workspaceId && candidates.Contains(m.UserId))
            .ToDictionaryAsync(m => m.UserId, m => m.Active, ct);

        var result = new List<Guid>();
        foreach (var id in candidates)
        {
            if (known.TryGetValue(id, out var active))
            {
                if (active)
                    result.Add(id);
                continue;
            }

            try
            {
                if ((await access.CheckAsync(id, workspaceId, null, AccessActions.WorkspaceRead, ct)).Allowed)
                    result.Add(id);
            }
            catch (ApiException ex) when (ex.Code == ErrorCodes.DependencyUnavailable)
            {
                logger.LogWarning("Mention of {UserId} dropped: workspace access unavailable", id);
            }
        }
        return result;
    }
}
