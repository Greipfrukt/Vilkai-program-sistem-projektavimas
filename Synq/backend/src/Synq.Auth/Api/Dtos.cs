using Synq.Auth.Data.Entities;
using Synq.Auth.Domain;

namespace Synq.Auth.Api;

// Užklausų ir atsakymų formos – 1:1 su Synq.yaml schemomis.

public sealed record RegisterRequest(string? Email, string? DisplayName, string? Password);

public sealed record SignInRequest(string? Email, string? Password);

public sealed record UpdateProfileRequest(string? DisplayName);

/// <summary>yaml <c>PublicUser</c>. avatarUrl visada null (profilio nuotraukos ne apimtyje).</summary>
public sealed record PublicUserDto(Guid Id, string DisplayName, string? AvatarUrl)
{
    public static PublicUserDto From(User user) => new(user.Id, user.DisplayName, null);
}

/// <summary>yaml <c>OwnUser</c> = PublicUser + email + createdAtUtc.</summary>
public sealed record OwnUserDto(Guid Id, string DisplayName, string? AvatarUrl, string Email, DateTime CreatedAtUtc)
{
    public static OwnUserDto From(User user) => new(user.Id, user.DisplayName, null, user.Email, user.CreatedAtUtc);
}

/// <summary>yaml <c>SessionInfo</c>.</summary>
public sealed record SessionInfoDto(Guid SessionId, DateTime ExpiresAtUtc, OwnUserDto User)
{
    public static SessionInfoDto From(Session session, User user) =>
        new(session.Id, SessionService.ExpiresAt(session), OwnUserDto.From(user));
}

public sealed record ValidateSessionRequest(string? Token);

public sealed record ValidateSessionResponse(bool Valid, Guid? UserId = null, Guid? SessionId = null, DateTime? ExpiresAtUtc = null);
