using Synq.Common.Http;
using Synq.Messaging.Domain;

namespace Synq.Messaging.Api;

/// <summary>PUT/DELETE /messages/{id}/reactions/{emoji} (R-07, FR-018).</summary>
public static class ReactionsEndpoints
{
    public static void MapReactionsEndpoints(this IEndpointRouteBuilder app)
    {
        var reactions = app.MapGroup("/api/v1/messages/{messageId:guid}/reactions/{emoji}");
        reactions.MapPut("", Add);
        reactions.MapDelete("", Remove);
    }

    /// <summary>200 + visų žinutės reakcijų suvestinė (su reactedByMe), net jei reakcija jau buvo.</summary>
    private static async Task<IResult> Add(Guid messageId, string emoji, HttpContext http, ReactionService reactions, CancellationToken ct) =>
        Results.Ok(await reactions.AddAsync(messageId, http.RequireUserId(), emoji, ct));

    /// <summary>204, net jei reakcijos nebuvo.</summary>
    private static async Task<IResult> Remove(Guid messageId, string emoji, HttpContext http, ReactionService reactions, CancellationToken ct)
    {
        await reactions.RemoveAsync(messageId, http.RequireUserId(), emoji, ct);
        return Results.NoContent();
    }
}
