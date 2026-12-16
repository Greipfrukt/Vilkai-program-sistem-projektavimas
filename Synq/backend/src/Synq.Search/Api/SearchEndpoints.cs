using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Http;
using Synq.Search.Data;

namespace Synq.Search.Api;

/// <summary>yaml <c>SearchHit</c> highlights elementas: pozicija ir ilgis snippet'e (UTF-16, kaip JS eilutėse).</summary>
public sealed record HighlightDto(int Start, int Length);

/// <summary>yaml <c>SearchHit</c>.</summary>
public sealed record SearchHitDto(
    Guid MessageId,
    Guid ConversationId,
    string ConversationName,
    ConversationType ConversationType,
    long Seq,
    UserRef Sender,
    string Snippet,
    IReadOnlyList<HighlightDto> Highlights,
    DateTime CreatedAtUtc);

/// <summary>
/// <c>GET /api/v1/workspaces/{id}/search/messages</c> (A-07, FR-022). Ieško tik pokalbiuose, kuriuos kviečiantysis gali
/// skaityti dabar (<see cref="IAccessFilter"/>): kanalo palikimas ar pašalinimas iš workspace iškart paslepia ir rezultatus.
/// <list type="bullet">
/// <item><c>q</c> – 2–200 simbolių; žodžiai per tarpą, žinutėje turi būti visi (be raidžių dydžio, poeilutė);</item>
/// <item>filtrai <c>conversationId</c>, <c>senderId</c>, <c>fromUtc</c>, <c>toUtc</c>; puslapiai offset/limit;</item>
/// <item><c>sort=relevance</c> (numatyta: Postgres ts_rank, po to naujausios) arba <c>-createdAtUtc</c>.</item>
/// </list>
/// </summary>
public static class SearchEndpoints
{
    public const int MinQueryLength = 2;
    public const int MaxQueryLength = 200;
    public const int MaxTerms = 10;
    private const string Relevance = "relevance";
    private const string Newest = "-createdAtUtc";

    public static void MapSearchEndpoints(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/workspaces/{workspaceId:guid}/search/messages", Search);

    private static async Task<IResult> Search(
        Guid workspaceId, HttpContext http, SearchDbContext db, IAccessFilter access, ConversationLookup lookup,
        string? q, Guid? conversationId, Guid? senderId, string? fromUtc, string? toUtc, int? offset, int? limit, string? sort,
        CancellationToken ct)
    {
        var me = http.RequireUserId();
        var page = PageRequest.From(offset, limit);
        var sortBy = string.IsNullOrEmpty(sort) ? Relevance : sort;
        if (sortBy is not (Relevance or Newest))
            throw ApiException.BadRequest($"sort must be '{Relevance}' or '{Newest}'.");
        var from = ParseTime(fromUtc, "fromUtc");
        var to = ParseTime(toUtc, "toUtc");

        var validator = new Validator();
        var query = validator.Text("q", q, MinQueryLength, MaxQueryLength);
        validator.ThrowIfInvalid();
        var terms = Terms(query);

        var readable = await access.ReadableConversationsAsync(workspaceId, me, ct);
        List<Guid> conversationIds = conversationId is { } only
            ? readable.Contains(only) ? [only] : []
            : readable.ToList();
        if (conversationIds.Count == 0)
            return Results.Ok(new Page<SearchHitDto>([], 0, page.Offset, page.Limit));

        var messages = db.Messages.AsNoTracking()
            .Where(m => m.WorkspaceId == workspaceId && conversationIds.Contains(m.ConversationId));
        foreach (var term in terms)
        {
            var pattern = ContainsPattern(term);
            messages = messages.Where(m => EF.Functions.ILike(m.Text, pattern, "\\"));
        }
        if (senderId is { } sender)
            messages = messages.Where(m => m.SenderId == sender);
        if (from is { } f)
            messages = messages.Where(m => m.CreatedAtUtc >= f);
        if (to is { } t)
            messages = messages.Where(m => m.CreatedAtUtc <= t);

        var total = await messages.CountAsync(ct);
        var tsQuery = TsQuery(terms);
        var ordered = sortBy == Relevance && tsQuery is not null
            ? messages
                .OrderByDescending(m => EF.Functions.ToTsVector("simple", m.Text).Rank(EF.Functions.ToTsQuery("simple", tsQuery)))
                .ThenByDescending(m => m.CreatedAtUtc).ThenBy(m => m.Id)
            : messages.OrderByDescending(m => m.CreatedAtUtc).ThenBy(m => m.Id);
        var rows = await ordered.Skip(page.Offset).Take(page.Limit).ToListAsync(ct);

        var hits = await ToHitsAsync(db, lookup, rows, terms, me, ct);
        return Results.Ok(new Page<SearchHitDto>(hits, total, page.Offset, page.Limit));
    }

    private static async Task<IReadOnlyList<SearchHitDto>> ToHitsAsync(
        SearchDbContext db, ConversationLookup lookup, List<IndexedMessage> rows, IReadOnlyList<string> terms, Guid viewerId, CancellationToken ct)
    {
        if (rows.Count == 0)
            return [];

        var conversationIds = rows.Select(r => r.ConversationId).Distinct().ToList();
        await LearnMissingAsync(db, lookup, conversationIds, viewerId, ct);
        var conversations = await db.Conversations.AsNoTracking()
            .Where(c => conversationIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var participants = await db.Participants.AsNoTracking()
            .Where(p => conversationIds.Contains(p.ConversationId)).ToListAsync(ct);

        var userIds = rows.Select(r => r.SenderId).Concat(participants.Select(p => p.UserId)).Distinct().ToList();
        var names = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.DisplayName, ct);

        return rows.Select(row =>
        {
            var conversation = conversations.GetValueOrDefault(row.ConversationId);
            var type = conversation?.Type ?? ConversationType.Channel;
            var name = type == ConversationType.Channel
                ? conversation?.Name ?? ""
                : ConversationName(participants.Where(p => p.ConversationId == row.ConversationId).Select(p => p.UserId), viewerId, names);
            var (snippet, highlights) = Snippets.Build(row.Text, terms);
            return new SearchHitDto(
                row.Id, row.ConversationId, name, type, row.Seq,
                new UserRef(row.SenderId, names.GetValueOrDefault(row.SenderId, row.SenderName)),
                snippet, highlights, row.CreatedAtUtc);
        }).ToList();
    }

    /// <summary>
    /// Pokalbiai, kurių vis dar nėra projekcijoje (pvz. indeksuojant Messaging buvo nepasiekiamas), paklausiami žiūrovo vardu ir
    /// įrašomi – kitaip DM rezultatas būtų rodomas kaip CHANNEL tuščiu pavadinimu. Nepavyko → lieka atsarginė reikšmė.
    /// </summary>
    private static async Task LearnMissingAsync(
        SearchDbContext db, ConversationLookup lookup, IReadOnlyList<Guid> conversationIds, Guid viewerId, CancellationToken ct)
    {
        var known = await db.Conversations.AsNoTracking().Where(c => conversationIds.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct);
        var learned = false;
        foreach (var id in conversationIds.Except(known))
            learned |= await lookup.LearnAsync(db, id, viewerId, ct) is not null;
        if (!learned)
            return;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Tą patį pokalbį tuo metu įrašė vartotojas ar kita užklausa – duomenys jau yra.
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>Kaip Messaging <c>ConversationViews.NameFor</c>: kitų dalyvių vardai abėcėlės tvarka per „, “; jei kitų nėra – visi.</summary>
    private static string ConversationName(IEnumerable<Guid> participantIds, Guid viewerId, IReadOnlyDictionary<Guid, string> names)
    {
        var ids = participantIds.ToList();
        var others = ids.Where(id => id != viewerId).ToList();
        return string.Join(", ", (others.Count > 0 ? others : ids)
            .Select(id => names.GetValueOrDefault(id, MentionText.UnknownName))
            .Order(StringComparer.CurrentCultureIgnoreCase));
    }

    public static IReadOnlyList<string> Terms(string query) =>
        query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxTerms)
            .ToList();

    /// <summary>Rangavimui: kiekvienas žodis kaip prefiksas („labas:* | rytas:*“); tik raidės ir skaitmenys – saugu tsquery sintaksei.</summary>
    private static string? TsQuery(IReadOnlyList<string> terms)
    {
        var parts = terms
            .Select(t => new string(t.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant())
            .Where(t => t.Length > 0)
            .Select(t => t + ":*")
            .ToList();
        return parts.Count == 0 ? null : string.Join(" | ", parts);
    }

    private static string ContainsPattern(string term) =>
        "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    private static DateTime? ParseTime(string? value, string name)
    {
        if (string.IsNullOrEmpty(value))
            return null;
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
            : throw ApiException.BadRequest($"{name} must be an ISO-8601 date-time.");
    }
}

/// <summary>
/// Fragmentas (≤ 200 simbolių) aplink pirmą atitikmenį ir visų žodžių pozicijos jame.
/// Pozicijos – UTF-16 vienetais, kaip JavaScript eilutėse (web <c>highlightSegments</c>).
/// </summary>
public static class Snippets
{
    public const int MaxLength = 200;
    private const int Lead = 60;
    private const string Ellipsis = "…";

    public static (string Snippet, IReadOnlyList<HighlightDto> Highlights) Build(string text, IReadOnlyList<string> terms)
    {
        var snippet = Cut(text, FirstMatch(text, terms));
        return (snippet, Highlights(snippet, terms));
    }

    private static int FirstMatch(string text, IReadOnlyList<string> terms)
    {
        var first = -1;
        foreach (var term in terms)
        {
            var index = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
            if (index >= 0 && (first < 0 || index < first))
                first = index;
        }
        return Math.Max(first, 0);
    }

    private static string Cut(string text, int match)
    {
        if (text.Length <= MaxLength)
            return text;

        var start = Math.Max(0, match - Lead);
        if (start > 0 && char.IsLowSurrogate(text[start]))
            start++;
        var prefix = start > 0 ? Ellipsis : "";
        var available = MaxLength - prefix.Length;
        if (text.Length - start <= available)
            return prefix + text[start..];

        var body = text.Substring(start, available - Ellipsis.Length);
        if (char.IsHighSurrogate(body[^1]))
            body = body[..^1];
        return prefix + body + Ellipsis;
    }

    private static IReadOnlyList<HighlightDto> Highlights(string snippet, IReadOnlyList<string> terms)
    {
        var ranges = new List<(int Start, int End)>();
        foreach (var term in terms)
        {
            for (var index = snippet.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                 index >= 0;
                 index = snippet.IndexOf(term, index + term.Length, StringComparison.OrdinalIgnoreCase))
                ranges.Add((index, index + term.Length));
        }

        var merged = new List<HighlightDto>();
        var end = -1;
        foreach (var (s, e) in ranges.OrderBy(r => r.Start))
        {
            if (merged.Count > 0 && s <= end)
            {
                end = Math.Max(end, e);
                merged[^1] = merged[^1] with { Length = end - merged[^1].Start };
                continue;
            }
            merged.Add(new HighlightDto(s, e - s));
            end = e;
        }
        return merged;
    }
}
