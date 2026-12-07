using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Http;

namespace Synq.Presence.Api;

public sealed record HeartbeatRequest(Guid? UserId, IReadOnlyList<Guid>? WorkspaceIds);

/// <summary>yaml <c>Presence</c>.</summary>
public sealed record PresenceDto(Guid UserId, PresenceStatus Status, DateTime? LastSeenAtUtc);

public sealed record PresenceListDto(IReadOnlyList<PresenceDto> Items);

/// <summary>
/// Presence API (R-09, FR-020):
/// <list type="bullet">
/// <item><c>PUT /internal/v1/sessions/{sessionId}/heartbeat</c> – Messaging kas WS heartbeat (sessionId = WS prisijungimo id);</item>
/// <item><c>DELETE /internal/v1/sessions/{sessionId}?userId=</c> – socket'as užsidarė;</item>
/// <item><c>GET /api/v1/workspaces/{id}/presence</c> – visų narių būsena su lastSeenAtUtc (OFFLINE).</item>
/// </list>
/// presence.changed publikuojamas tik pasikeitus būsenai.
/// </summary>
public static class PresenceEndpoints
{
    public static void MapPresenceEndpoints(this IEndpointRouteBuilder app)
    {
        var internalApi = app.MapGroup("/internal/v1/sessions/{sessionId:guid}").RequireInternalToken();
        internalApi.MapPut("/heartbeat", Heartbeat);
        internalApi.MapDelete("", EndSession);

        app.MapGet("/api/v1/workspaces/{workspaceId:guid}/presence", List);
    }

    private static async Task<IResult> Heartbeat(
        Guid sessionId, HeartbeatRequest request, PresenceStore store, IPresencePublisher publisher, CancellationToken ct)
    {
        if (request.UserId is not { } userId || userId == Guid.Empty)
            throw ApiException.Validation("userId", FieldErrorCodes.Required, "This field is required.");

        if (await store.HeartbeatAsync(userId, sessionId, request.WorkspaceIds ?? []))
            await publisher.PublishAsync(userId, PresenceStatus.Online, null, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> EndSession(
        Guid sessionId, Guid userId, PresenceStore store, IPresencePublisher publisher, CancellationToken ct)
    {
        if (await store.RemoveAsync(userId, sessionId) is { } offline)
            await publisher.PublishAsync(userId, PresenceStatus.Offline, offline.LastSeenAtUtc, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> List(
        Guid workspaceId, HttpContext http, IWorkspaceMembers members, PresenceStore store, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var memberIds = await members.ListAsync(workspaceId, me, http.FindSessionId(), ct);
        var states = await store.GetAsync(memberIds);
        return Results.Ok(new PresenceListDto(states
            .Select(s => new PresenceDto(s.UserId, s.Online ? PresenceStatus.Online : PresenceStatus.Offline, s.LastSeenAtUtc))
            .ToList()));
    }
}
