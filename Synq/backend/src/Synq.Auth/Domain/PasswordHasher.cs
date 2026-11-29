using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Synq.Auth.Domain;

/// <summary>
/// Adaptyvus slaptažodžių hash (P-05): PBKDF2-HMAC-SHA512, 210 000 iteracijų (OWASP 2023 rekomendacija),
/// 16 baitų atsitiktinė druska. Formatas <c>pbkdf2-sha512$iteracijos$druska$hash</c> – iteracijų skaičių
/// galima didinti nesugadinant senų hash'ų.
/// </summary>
public sealed class PasswordHasher
{
    private const string Algorithm = "pbkdf2-sha512";
    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    public const int DefaultIterations = 210_000;

    private readonly int _iterations;
    private readonly Lazy<string> _dummyHash;

    public PasswordHasher(int iterations = DefaultIterations)
    {
        _iterations = iterations;
        _dummyHash = new Lazy<string>(() => Hash("dummy-password-for-timing"));
    }

    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Derive(password, salt, _iterations);
        return string.Join('$', Algorithm, _iterations.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    public bool Verify(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Algorithm || !int.TryParse(parts[1], CultureInfo.InvariantCulture, out var iterations))
            return false;

        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Derive(password, salt, iterations);
        // Pastovaus laiko palyginimas – laikas neišduoda, kiek baitų sutapo.
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>
    /// Kai el. paštas nerastas, vis tiek atliekame tokį pat brangų skaičiavimą – kitaip pagal atsakymo laiką
    /// būtų galima sužinoti, ar el. paštas užregistruotas (tas pats tikslas kaip vienodas 401 INVALID_CREDENTIALS).
    /// </summary>
    public void VerifyDummy(string password) => Verify(password, _dummyHash.Value);

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA512, HashBytes);
}
