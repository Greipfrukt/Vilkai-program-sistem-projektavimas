namespace Synq.Auth.Data.Entities;

/// <summary>Vartotojas (P-05). Auth – vienintelis el. pašto ir slaptažodžio savininkas.</summary>
public sealed class User
{
    public Guid Id { get; set; }

    /// <summary>Visada mažosiomis raidėmis; unikalus indeksas.</summary>
    public required string Email { get; set; }

    public required string DisplayName { get; set; }

    /// <summary>PBKDF2 formatas, žr. <see cref="Domain.PasswordHasher"/>.</summary>
    public required string PasswordHash { get; set; }

    /// <summary>Didėja kiekvieną kartą keičiant profilį; įvykio user.profile-updated laukas profileVersion.</summary>
    public int ProfileVersion { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
