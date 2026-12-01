using Microsoft.EntityFrameworkCore;
using Npgsql;
using Synq.Auth.Data;
using Synq.Auth.Data.Entities;
using Synq.Auth.Domain;
using Synq.Common.Errors;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Common.Time;

namespace Synq.Auth.Api;

/// <summary>POST /users, GET/PATCH /users/me, GET /users/{id} (P-05, FR-001, FR-003).</summary>
public static class UsersEndpoints
{
    private const int MaxUpdateAttempts = 10;

    public static void MapUsersEndpoints(this IEndpointRouteBuilder app)
    {
        var users = app.MapGroup("/api/v1/users");
        users.MapPost("", Register);
        users.MapGet("/me", GetMe);
        users.MapPatch("/me", UpdateMe);
        users.MapGet("/{userId:guid}", GetUser);
    }

    /// <summary>Registracija + iškart prisijungimas (viena transakcija: vartotojas, sesija, įvykis).</summary>
    private static async Task<IResult> Register(
        RegisterRequest request, AuthDbContext db, PasswordHasher hasher, SessionService sessions,
        OutboxWriter outbox, TimeProvider time, HttpContext http, CancellationToken ct)
    {
        var v = new Validator();
        var email = v.Email("email", request.Email);
        var displayName = v.Text("displayName", request.DisplayName, min: 1, max: 50);
        var password = v.Password("password", request.Password, min: 8, max: 128);
        v.ThrowIfInvalid();

        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            throw new ApiException(ErrorCodes.EmailTaken);

        var user = new User
        {
            Id = Guid.CreateVersion7(),
            Email = email,
            DisplayName = displayName,
            PasswordHash = hasher.Hash(password),
            ProfileVersion = 1,
            CreatedAtUtc = time.UtcNowMs(),
        };
        var (session, token) = sessions.Create(user.Id);
        db.Users.Add(user);
        db.Sessions.Add(session);
        outbox.Enqueue(db, EventTypes.UserProfileUpdated, user.Id, null, ProfileEvent(user));

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Dvi registracijos su tuo pačiu el. paštu vienu metu – laimi viena, kita gauna 409.
            throw new ApiException(ErrorCodes.EmailTaken);
        }

        sessions.WriteCookie(http.Response, token, session);
        return Results.Created($"/api/v1/users/{user.Id}", SessionInfoDto.From(session, user));
    }

    private static async Task<IResult> GetMe(AuthDbContext db, HttpContext http, CancellationToken ct)
    {
        var user = await FindCurrentUser(db, http, ct);
        return Results.Ok(OwnUserDto.From(user));
    }

    private static async Task<IResult> UpdateMe(
        UpdateProfileRequest request, AuthDbContext db, OutboxWriter outbox, HttpContext http, CancellationToken ct)
    {
        var v = new Validator();
        var displayName = v.Text("displayName", request.DisplayName, min: 1, max: 50);
        v.ThrowIfInvalid();

        for (var attempt = 1; ; attempt++)
        {
            var user = await FindCurrentUser(db, http, ct);
            if (user.DisplayName == displayName)
                return Results.Ok(OwnUserDto.From(user));

            user.DisplayName = displayName;
            user.ProfileVersion++;
            outbox.Enqueue(db, EventTypes.UserProfileUpdated, user.Id, null, ProfileEvent(user));
            try
            {
                await db.SaveChangesAsync(ct);
                return Results.Ok(OwnUserDto.From(user));
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxUpdateAttempts)
            {
                // Profilį ką tik pakeitė kita užklausa – kartojame su nauja versija, kad dvi užklausos negautų tos pačios.
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// Viešas profilis tik tam, su kuriuo turiu bendrą workspace (kitaip 404 – neatskleidžiame, kad vartotojas egzistuoja).
    /// </summary>
    private static async Task<IResult> GetUser(Guid userId, AuthDbContext db, HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        if (userId != me)
        {
            var sharesWorkspace = await db.WorkspaceMemberships
                .Where(m => m.UserId == me && m.IsMember)
                .AnyAsync(mine => db.WorkspaceMemberships.Any(other =>
                    other.WorkspaceId == mine.WorkspaceId && other.UserId == userId && other.IsMember), ct);
            if (!sharesWorkspace)
                throw ApiException.NotFound();
        }

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw ApiException.NotFound();
        return Results.Ok(PublicUserDto.From(user));
    }

    private static async Task<User> FindCurrentUser(AuthDbContext db, HttpContext http, CancellationToken ct)
    {
        var userId = http.RequireUserId();
        return await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new ApiException(ErrorCodes.SessionExpired);
    }

    internal static UserProfileUpdated ProfileEvent(User user) =>
        new(user.Id, user.DisplayName, AvatarVersion: 0, user.Email, user.ProfileVersion);
}
