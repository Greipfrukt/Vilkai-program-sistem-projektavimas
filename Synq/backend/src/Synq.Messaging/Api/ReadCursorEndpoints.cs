using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Common.Time;
using Synq.Messaging.Data;
using Synq.Messaging.Domain;
using Synq.Messaging.Realtime;

namespace Synq.Messaging.Api;

public sealed record SetReadCursorRequest(long? LastReadSeq);

/// <summary>
/// PUT /conversations/{id}/read-cursor (R-08, FR-021). Monotoniškas: mažesnė reikšmė ignoruojama ir grąžinama saugoma;
/// didesnė už latestSeq → 422. Pasikeitus – <c>read-cursor.updated</c> (mano kitoms sesijoms per WS).
/// Kanalą, kurį skaitau nebūdamas dalyviu (viešas / per rolę), žymeklis saugomas <c>via_role</c> eilutėje.
/// </summary>
public static class ReadCursorEndpoints
{
    public static void MapReadCursorEndpoints(this IEndpointRouteBuilder app) =>
        app.MapPut("/api/v1/conversations/{conversationId:guid}/read-cursor", Set);

    private static async Task<IResult> Set(
        Guid conversationId, SetReadCursorRequest request, HttpContext http, ConversationGuard guard,
        MessagingDbContext db, OutboxWriter outbox, TimeProvider time, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var v = new Validator();
        var requested = v.Required("lastReadSeq", request.LastReadSeq);
        if (request.LastReadSeq is < 0)
            v.Add("lastReadSeq", FieldErrorCodes.OutOfRange, "Must be 0 or greater.");
        v.ThrowIfInvalid();

        var conversation = await guard.RequireAsync(conversationId, me, ConversationAccessLevel.Read, ct);
        if (requested > conversation.LastSeq)
            throw ApiException.Validation("lastReadSeq", FieldErrorCodes.OutOfRange, $"Must not exceed latestSeq ({conversation.LastSeq}).");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.Participants
            .Where(p => p.ConversationId == conversationId && p.UserId == me && p.LastReadSeq < requested)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.LastReadSeq, requested), ct) > 0;

        if (!changed && conversation.Type == ConversationType.Channel)
        {
            // Skaitau kanalą be dalyvio eilutės – sukuriame via_role eilutę (lygiagretus kūrimas → DO NOTHING).
            var inserted = await db.Database.ExecuteSqlAsync($"""
                INSERT INTO messaging.conversation_participants (conversation_id, user_id, last_read_seq, via_role, joined_at_utc)
                VALUES ({conversationId}, {me}, {requested}, TRUE, {time.UtcNowMs()})
                ON CONFLICT (conversation_id, user_id) DO NOTHING
                """, ct);
            changed = inserted > 0 && requested > 0;
        }

        if (changed)
        {
            outbox.Enqueue(db, EventTypes.ReadCursorUpdated, conversationId, conversation.WorkspaceId,
                new ReadCursorUpdated(me, conversationId, requested));
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);

        var stored = await db.Participants.AsNoTracking()
            .Where(p => p.ConversationId == conversationId && p.UserId == me)
            .Select(p => (long?)p.LastReadSeq)
            .FirstOrDefaultAsync(ct) ?? 0;
        var counts = await Unread.CountAsync(db, me, new Dictionary<Guid, long> { [conversationId] = stored }, ct);
        return Results.Ok(new ReadStateDto(conversationId, stored, conversation.LastSeq, counts[conversationId].UnreadCount));
    }
}
