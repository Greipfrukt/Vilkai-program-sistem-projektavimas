using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Messaging.Api;
using Synq.Messaging.Data;
using Synq.Messaging.Data.Entities;

namespace Synq.Messaging.Domain;

/// <summary>
/// yaml <c>Conversation</c> sudarymas konkrečiam vartotojui: vardas (kanalo pavadinimas arba kitų dalyvių vardai),
/// dalyviai, latestSeq, mano lastReadSeq ir neperskaitytų suvestinė (R-04).
/// </summary>
public sealed class ConversationViews(MessagingDbContext db, MessageReader reader)
{
    public sealed record Row(Conversation Conversation, long LastReadSeq, IReadOnlyList<UserRef> Participants);

    /// <summary>Visi mano pokalbiai workspace'e (be via_role eilučių), su dalyviais ir vardais.</summary>
    public async Task<List<Row>> MineAsync(Guid userId, Guid workspaceId, ConversationType? type, CancellationToken ct)
    {
        var mine = await db.Participants.AsNoTracking()
            .Where(p => p.UserId == userId && !p.ViaRole && p.Conversation.WorkspaceId == workspaceId
                && (type == null || p.Conversation.Type == type))
            .Select(p => new { p.Conversation, p.LastReadSeq })
            .ToListAsync(ct);
        // Kanalų dalyvių sąraše nerodome (jų gali būti daug) – juos krauname tik DIRECT/GROUP vardams.
        return await WithParticipantsAsync(mine.Select(m => (m.Conversation, m.LastReadSeq)).ToList(), includeChannels: false, ct);
    }

    /// <summary>Vienas pokalbis; lastReadSeq = 0, jei neturiu dalyvio eilutės (pvz. skaitau viešą kanalą).</summary>
    public async Task<Row> OneAsync(Conversation conversation, Guid userId, CancellationToken ct)
    {
        var lastRead = await db.Participants.AsNoTracking()
            .Where(p => p.ConversationId == conversation.Id && p.UserId == userId)
            .Select(p => (long?)p.LastReadSeq)
            .FirstOrDefaultAsync(ct) ?? 0;
        return (await WithParticipantsAsync([(conversation, lastRead)], includeChannels: true, ct))[0];
    }

    public static string NameFor(Row row, Guid viewerId)
    {
        if (row.Conversation.Type == ConversationType.Channel)
            return row.Conversation.Name ?? "";
        var others = row.Participants.Where(p => p.UserId != viewerId).Select(p => p.DisplayName).ToList();
        if (others.Count == 0)
            others = row.Participants.Select(p => p.DisplayName).ToList();
        return string.Join(", ", others.Order(StringComparer.CurrentCultureIgnoreCase));
    }

    /// <summary>DTO puslapio eilutėms; neperskaitytos skaičiuojamos tik joms.</summary>
    public async Task<List<ConversationDto>> ToDtosAsync(IReadOnlyList<Row> rows, Guid viewerId, bool alwaysIncludeParticipants, CancellationToken ct)
    {
        var unread = await Unread.CountAsync(db, viewerId, rows.ToDictionary(r => r.Conversation.Id, r => r.LastReadSeq), ct);
        return rows.Select(r =>
        {
            var c = r.Conversation;
            var isChannel = c.Type == ConversationType.Channel;
            var counts = unread.GetValueOrDefault(c.Id);
            return new ConversationDto(
                c.Id, c.WorkspaceId, c.Type, NameFor(r, viewerId),
                isChannel ? c.Id : null,
                alwaysIncludeParticipants || !isChannel ? r.Participants : null,
                c.LastSeq, Math.Min(r.LastReadSeq, c.LastSeq), counts.UnreadCount, counts.MentionCount,
                c.LastMessageAtUtc,
                isChannel ? c.Archived : null,
                c.CreatedAtUtc);
        }).ToList();
    }

    public async Task<ConversationDto> ToDtoAsync(Conversation conversation, Guid viewerId, CancellationToken ct) =>
        (await ToDtosAsync([await OneAsync(conversation, viewerId, ct)], viewerId, alwaysIncludeParticipants: true, ct))[0];

    private async Task<List<Row>> WithParticipantsAsync(
        IReadOnlyList<(Conversation Conversation, long LastReadSeq)> items, bool includeChannels, CancellationToken ct)
    {
        var ids = items.Where(i => includeChannels || i.Conversation.Type != ConversationType.Channel).Select(i => i.Conversation.Id).ToList();
        var participants = await db.Participants.AsNoTracking()
            .Where(p => ids.Contains(p.ConversationId) && !p.ViaRole)
            .OrderBy(p => p.JoinedAtUtc).ThenBy(p => p.UserId)
            .Select(p => new { p.ConversationId, p.UserId })
            .ToListAsync(ct);
        var names = await reader.UserNamesAsync(participants.Select(p => p.UserId).Distinct().ToList(), ct);
        var byConversation = participants.ToLookup(p => p.ConversationId,
            p => new UserRef(p.UserId, names.GetValueOrDefault(p.UserId, MessageReader.UnknownUserName)));

        return items.Select(i => new Row(i.Conversation, i.LastReadSeq, byConversation[i.Conversation.Id].ToList())).ToList();
    }
}
