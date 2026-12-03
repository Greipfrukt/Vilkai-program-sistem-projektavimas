using Microsoft.EntityFrameworkCore;
using Synq.Common.Errors;
using Synq.Common.Http;
using Synq.Messaging.Data;
using Synq.Messaging.Data.Entities;
using Synq.Messaging.Domain;

namespace Synq.Messaging.Api;

/// <summary>
/// Siuntimas (R-02), istorija ir viena žinutė (R-03), redagavimas ir trynimas (R-06), gijos atsakymai (R-07).
/// </summary>
public static class MessagesEndpoints
{
    public const int MaxTextLength = 4000;
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;

    public static void MapMessagesEndpoints(this IEndpointRouteBuilder app)
    {
        var conversations = app.MapGroup("/api/v1/conversations/{conversationId:guid}/messages");
        conversations.MapPost("", Send);
        conversations.MapGet("", History);

        var message = app.MapGroup("/api/v1/messages/{messageId:guid}");
        message.MapGet("", Get);
        message.MapPatch("", Edit);
        message.MapDelete("", Delete);
        message.MapGet("/replies", Replies);
    }

    /// <summary>GET /messages/{id}/replies?afterSeq&amp;limit – gijos atsakymai didėjančia seq tvarka (ir tombstone'ai).</summary>
    private static async Task<IResult> Replies(
        Guid messageId, long? afterSeq, int? limit, HttpContext http,
        ConversationGuard guard, MessagingDbContext db, MessageReader reader, CancellationToken ct)
    {
        var me = http.RequireUserId();

        if (afterSeq is < 0)
            throw ApiException.BadRequest("afterSeq must be 0 or greater.");
        var take = limit ?? DefaultLimit;
        if (take is < 1 or > MaxLimit)
            throw ApiException.BadRequest($"limit must be between 1 and {MaxLimit}.");

        var parent = await db.Messages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == messageId, ct)
            ?? throw ApiException.NotFound();
        await guard.RequireAsync(parent.ConversationId, me, ConversationAccessLevel.Read, ct);

        var after = afterSeq ?? 0;
        var page = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == parent.ConversationId && m.ParentMessageId == messageId && m.Seq > after)
            .OrderBy(m => m.Seq)
            .Take(take + 1)
            .ToListAsync(ct);

        var hasMore = page.Count > take;
        if (hasMore)
            page.RemoveAt(page.Count - 1);
        return Results.Ok(new MessageSliceDto(await reader.ToModelsAsync(page, me, ct), hasMore));
    }

    public const int MaxReasonLength = 200;

    /// <summary>PATCH /messages/{id} – tik autorius; expectedEditVersion nesutampa → 409 EDIT_CONFLICT.</summary>
    private static async Task<IResult> Edit(
        Guid messageId, EditMessageRequest request, HttpContext http, MessageEditor editor, CancellationToken ct)
    {
        var me = http.RequireUserId();

        var v = new Validator();
        var text = v.Text("text", request.Text, min: 1, max: MaxTextLength);
        var expected = v.Required("expectedEditVersion", request.ExpectedEditVersion);
        if (request.ExpectedEditVersion is < 0)
            v.Add("expectedEditVersion", FieldErrorCodes.OutOfRange, "Must be 0 or greater.");
        v.ThrowIfInvalid();

        return Results.Ok(await editor.EditAsync(messageId, me, text, expected, ct));
    }

    /// <summary>DELETE /messages/{id}?reason – autorius arba moderatorius (audito įrašas); lieka tombstone.</summary>
    private static async Task<IResult> Delete(
        Guid messageId, string? reason, HttpContext http, MessageEditor editor, CancellationToken ct)
    {
        var me = http.RequireUserId();

        var trimmed = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (trimmed is not null && Validator.CodePointLength(trimmed) > MaxReasonLength)
            throw ApiException.Validation("reason", FieldErrorCodes.TooLong, $"Must be at most {MaxReasonLength} characters.");

        await editor.DeleteAsync(messageId, me, trimmed, ct);
        return Results.NoContent();
    }

    /// <summary>POST /conversations/{id}/messages – 201 nauja, 200 pakartotas clientRequestId.</summary>
    private static async Task<IResult> Send(
        Guid conversationId, SendMessageRequest request, HttpContext http,
        ConversationGuard guard, MessageSender sender, CancellationToken ct)
    {
        var me = http.RequireUserId();

        var v = new Validator();
        var clientRequestId = v.Required("clientRequestId", request.ClientRequestId);
        var text = v.Text("text", request.Text, min: 1, max: MaxTextLength);
        if (request.AttachmentIds is { Count: > 0 })
            v.Add("attachmentIds", FieldErrorCodes.NotAllowed, "Attachments are not supported.");
        v.ThrowIfInvalid();

        var conversation = await guard.RequireAsync(conversationId, me, ConversationAccessLevel.Write, ct);
        var result = await sender.SendAsync(conversation, me, new SendCommand(clientRequestId, text, request.ParentMessageId), ct);

        return result.Created
            ? Results.Created($"/api/v1/messages/{result.Message.Id}", result.Message)
            : Results.Ok(result.Message);
    }

    /// <summary>
    /// GET /conversations/{id}/messages – didėjanti seq tvarka.
    /// Be parametrų – naujausias puslapis; beforeSeq – senesni; afterSeq – naujesni (catch-up). Abu kartu → 400.
    /// hasMore – ar yra daugiau prašoma kryptimi. thread=top – tik viršutinio lygio, all – ir atsakymai gijose.
    /// </summary>
    private static async Task<IResult> History(
        Guid conversationId, long? beforeSeq, long? afterSeq, int? limit, string? thread, HttpContext http,
        ConversationGuard guard, MessagingDbContext db, MessageReader reader, CancellationToken ct)
    {
        var me = http.RequireUserId();

        if (beforeSeq is not null && afterSeq is not null)
            throw ApiException.BadRequest("beforeSeq and afterSeq cannot be combined.");
        if (beforeSeq is < 1)
            throw ApiException.BadRequest("beforeSeq must be 1 or greater.");
        if (afterSeq is < 0)
            throw ApiException.BadRequest("afterSeq must be 0 or greater.");
        var take = limit ?? DefaultLimit;
        if (take is < 1 or > MaxLimit)
            throw ApiException.BadRequest($"limit must be between 1 and {MaxLimit}.");
        var topOnly = (thread ?? "top") switch
        {
            "top" => true,
            "all" => false,
            _ => throw ApiException.BadRequest("thread must be 'top' or 'all'."),
        };

        await guard.RequireAsync(conversationId, me, ConversationAccessLevel.Read, ct);

        var query = db.Messages.AsNoTracking().Where(m => m.ConversationId == conversationId);
        if (topOnly)
            query = query.Where(m => m.ParentMessageId == null);

        List<Message> page;
        if (afterSeq is { } after)
        {
            page = await query.Where(m => m.Seq > after).OrderBy(m => m.Seq).Take(take + 1).ToListAsync(ct);
        }
        else
        {
            if (beforeSeq is { } before)
                query = query.Where(m => m.Seq < before);
            page = await query.OrderByDescending(m => m.Seq).Take(take + 1).ToListAsync(ct);
            page.Reverse();
        }

        var hasMore = page.Count > take;
        if (hasMore)
        {
            if (afterSeq is not null)
                page.RemoveAt(page.Count - 1);
            else
                page.RemoveAt(0);
        }

        return Results.Ok(new MessageSliceDto(await reader.ToModelsAsync(page, me, ct), hasMore));
    }

    /// <summary>GET /messages/{id} – su tomis pačiomis teisėmis kaip jo pokalbio istorija.</summary>
    private static async Task<IResult> Get(
        Guid messageId, HttpContext http, ConversationGuard guard, MessagingDbContext db, MessageReader reader, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var message = await db.Messages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == messageId, ct)
            ?? throw ApiException.NotFound();
        await guard.RequireAsync(message.ConversationId, me, ConversationAccessLevel.Read, ct);
        return Results.Ok(await reader.ToModelAsync(message, me, ct));
    }
}
