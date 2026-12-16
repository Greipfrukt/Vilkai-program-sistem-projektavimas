using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Http;
using Synq.Notification.Data;

namespace Synq.Notification.Api;

/// <summary>yaml <c>NotificationPage</c>: PageMeta + items + unreadTotal.</summary>
public sealed record NotificationPageDto(IReadOnlyList<NotificationModel> Items, int Total, int Offset, int Limit, int UnreadTotal);

public sealed record MarkAllReadRequest(bool? Read, Guid? WorkspaceId);

public sealed record MarkReadRequest(bool? Read);

public sealed record MarkAllReadResponse(int Updated);

/// <summary>
/// Pranešimų API (A-08, FR-023). Vartotojas mato ir keičia tik savo pranešimus.
/// <list type="bullet">
/// <item><c>GET /notifications?workspaceId&amp;read&amp;offset&amp;limit&amp;sort</c> – naujausi pirmi; <c>unreadTotal</c> – visi neperskaityti
/// (to workspace, jei nurodytas), nepriklausomai nuo <c>read</c> filtro ir puslapio;</item>
/// <item><c>PATCH /notifications</c> <c>{read: true, workspaceId}</c> – visi to workspace pažymimi perskaitytais;</item>
/// <item><c>PATCH /notifications/{id}</c> <c>{read: true}</c> – vienas; svetimas → 403, nėra → 404.</item>
/// </list>
/// </summary>
public static class NotificationsEndpoints
{
    private static readonly SortMap<NotificationRecord> Sorts = new SortMap<NotificationRecord>(n => n.Id)
        .Add("createdAtUtc", n => n.CreatedAtUtc);

    public static void MapNotificationsEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/notifications");
        api.MapGet("", List);
        api.MapPatch("", MarkAllRead);
        api.MapPatch("/{notificationId:guid}", MarkRead);
    }

    private static async Task<IResult> List(
        HttpContext http, NotificationDbContext db, Guid? workspaceId, bool? read, int? offset, int? limit, string? sort, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var page = PageRequest.From(offset, limit);

        var mine = db.Notifications.AsNoTracking().Where(n => n.RecipientUserId == me);
        if (workspaceId is { } ws)
            mine = mine.Where(n => n.WorkspaceId == ws);

        var unreadTotal = await mine.CountAsync(n => !n.Read, ct);
        var filtered = read is { } r ? mine.Where(n => n.Read == r) : mine;
        var result = await Sorts.Apply(filtered, sort, defaultSort: "-createdAtUtc").ToPageAsync(page, ct);

        return Results.Ok(new NotificationPageDto(
            result.Items.Select(NotificationCreator.ToModel).ToList(), result.Total, result.Offset, result.Limit, unreadTotal));
    }

    private static async Task<IResult> MarkAllRead(HttpContext http, NotificationDbContext db, MarkAllReadRequest request, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var validator = new Validator();
        RequireReadTrue(validator, request.Read);
        var workspaceId = validator.Required("workspaceId", request.WorkspaceId);
        validator.ThrowIfInvalid();

        var updated = await db.Notifications
            .Where(n => n.RecipientUserId == me && n.WorkspaceId == workspaceId && !n.Read)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.Read, true), ct);
        return Results.Ok(new MarkAllReadResponse(updated));
    }

    private static async Task<IResult> MarkRead(
        Guid notificationId, HttpContext http, NotificationDbContext db, MarkReadRequest request, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var validator = new Validator();
        RequireReadTrue(validator, request.Read);
        validator.ThrowIfInvalid();

        var notification = await db.Notifications.FirstOrDefaultAsync(n => n.Id == notificationId, ct)
            ?? throw ApiException.NotFound();
        if (notification.RecipientUserId != me)
            throw ApiException.Forbidden();

        if (!notification.Read)
        {
            notification.Read = true;
            await db.SaveChangesAsync(ct);
        }
        return Results.Ok(NotificationCreator.ToModel(notification));
    }

    /// <summary>Kontraktas leidžia tik <c>read: true</c> – „neperskaitytu“ pažymėti negalima.</summary>
    private static void RequireReadTrue(Validator validator, bool? read)
    {
        if (read is null)
            validator.Add("read", FieldErrorCodes.Required, "This field is required.");
        else if (read == false)
            validator.Add("read", FieldErrorCodes.NotAllowed, "Only true is allowed.");
    }
}
