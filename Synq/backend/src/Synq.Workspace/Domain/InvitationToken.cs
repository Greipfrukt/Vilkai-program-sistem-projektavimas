namespace Synq.Workspace.Domain;

/// <summary>Kvietimų taisyklės (P-06). Tokenas – <see cref="Common.Security.SecureTokens"/> (43 simb. base64url, saugomas tik hash).</summary>
public static class InvitationRules
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary><c>jonas@example.com</c> → <c>j***@example.com</c> (peržiūra be prisijungimo neatskleidžia viso adreso).</summary>
    public static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 0)
            return "***";
        return $"{email[0]}***{email[at..]}";
    }
}
