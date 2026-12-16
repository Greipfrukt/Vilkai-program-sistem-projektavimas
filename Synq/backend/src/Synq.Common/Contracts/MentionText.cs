using System.Text.RegularExpressions;

namespace Synq.Common.Contracts;

/// <summary>
/// Žinutės tekste paminėjimai saugomi kaip <c>&lt;@userId&gt;</c>. Paieškos fragmentai (A-07) ir pranešimų peržiūros (A-08)
/// klientuose rodomi kaip paprastas tekstas, todėl serveris žymes pakeičia į <c>@Vardas</c>.
/// </summary>
public static partial class MentionText
{
    public const string UnknownName = "unknown";

    /// <summary>Unikalūs paminėtų vartotojų id tekste.</summary>
    public static IReadOnlyList<Guid> UserIds(string? text) =>
        string.IsNullOrEmpty(text)
            ? []
            : Pattern().Matches(text).Select(m => Guid.Parse(m.Groups[1].Value)).Distinct().ToList();

    /// <summary><c>&lt;@id&gt;</c> → <c>@Vardas</c>; nežinomas vartotojas → <c>@unknown</c>.</summary>
    public static string Render(string text, IReadOnlyDictionary<Guid, string> names) =>
        Pattern().Replace(text, m => "@" + names.GetValueOrDefault(Guid.Parse(m.Groups[1].Value), UnknownName));

    [GeneratedRegex(@"<@([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})>")]
    private static partial Regex Pattern();
}
