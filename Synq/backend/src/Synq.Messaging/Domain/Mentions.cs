using System.Text.RegularExpressions;

namespace Synq.Messaging.Domain;

/// <summary>
/// &lt;@userId&gt; parseris (FR-024). Grąžina unikalius id pirmo paminėjimo tvarka, ne daugiau <see cref="MaxMentions"/>.
/// Ar paminėtas vartotojas yra workspace narys – tikrina kviečiantysis (nenariai atmetami tyliai).
/// </summary>
public static partial class Mentions
{
    public const int MaxMentions = 50;

    public static IReadOnlyList<Guid> Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return [];

        var result = new List<Guid>();
        foreach (Match match in MentionPattern().Matches(text))
        {
            if (Guid.TryParse(match.Groups[1].Value, out var id) && id != Guid.Empty && !result.Contains(id))
            {
                result.Add(id);
                if (result.Count == MaxMentions)
                    break;
            }
        }
        return result;
    }

    [GeneratedRegex(@"<@([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})>")]
    private static partial Regex MentionPattern();
}
