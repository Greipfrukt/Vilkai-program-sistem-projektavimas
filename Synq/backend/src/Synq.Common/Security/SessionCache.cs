namespace Synq.Common.Security;

/// <summary>
/// Bendras gateway ir Auth susitarimas dėl sesijų cache Redis'e.
/// Raktas sudarytas iš tokeno hash (ne paties tokeno), todėl Redis turinys taip pat nėra slaptas.
/// </summary>
public static class SessionCache
{
    /// <summary>Kiek laiko gateway laiko patvirtintą sesiją (atsijungus Auth ištrina įrašą iškart).</summary>
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    public static string KeyForTokenHash(byte[] tokenHash) => $"synq:session:{Convert.ToHexStringLower(tokenHash)}";

    public static string KeyForToken(string token) => KeyForTokenHash(SecureTokens.Hash(token));
}
