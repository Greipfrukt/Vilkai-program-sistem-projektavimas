using Microsoft.EntityFrameworkCore;
using Synq.Auth.Data;
using Synq.Auth.Domain;
using Synq.Common.Http;
using Synq.Common.Security;

namespace Synq.Auth.Api;

/// <summary>POST /internal/v1/sessions/validate – gateway kviečia kiekvienai užklausai, kurios nėra cache (P-05).</summary>
public static class InternalEndpoints
{
    public static void MapInternalEndpoints(this IEndpointRouteBuilder app)
    {
        var internalApi = app.MapGroup("/internal/v1").RequireInternalToken();
        internalApi.MapPost("/sessions/validate", Validate);
    }

    private static async Task<IResult> Validate(
        ValidateSessionRequest request, AuthDbContext db, SessionService sessions, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(request.Token) || request.Token.Length > 100)
            return Results.Ok(new ValidateSessionResponse(false));

        var hash = SecureTokens.Hash(request.Token);
        var session = await db.Sessions.FirstOrDefaultAsync(s => s.TokenHash == hash, ct);
        if (session is null || !sessions.IsActive(session))
            return Results.Ok(new ValidateSessionResponse(false));

        if (sessions.Touch(session))
            await db.SaveChangesAsync(ct);

        return Results.Ok(new ValidateSessionResponse(true, session.UserId, session.Id, SessionService.ExpiresAt(session)));
    }
}
