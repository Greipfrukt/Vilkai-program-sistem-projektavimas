namespace Synq.Auth.Data.Entities;

/// <summary>
/// Sesija (P-05). Pats tokenas niekur nesaugomas – tik jo SHA-256 (<see cref="TokenHash"/>).
/// Galioja 24 h nuo paskutinės veiklos ir ne ilgiau nei 7 d. nuo prisijungimo.
/// </summary>
public sealed class Session
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public required byte[] TokenHash { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime LastSeenAtUtc { get; set; }
    public DateTime AbsoluteExpiresAtUtc { get; set; }

    /// <summary>Nustatoma atsijungus. Atšaukta sesija niekada nebegalioja.</summary>
    public DateTime? RevokedAtUtc { get; set; }
}
