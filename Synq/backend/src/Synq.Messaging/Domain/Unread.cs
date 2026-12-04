using Microsoft.EntityFrameworkCore;
using Synq.Messaging.Data;

namespace Synq.Messaging.Domain;

/// <summary>Vieno pokalbio neperskaitytų suvestinė vartotojui.</summary>
public readonly record struct UnreadCounts(int UnreadCount, int MentionCount);

/// <summary>
/// Neperskaitytų skaičiavimas (FR-021): žinutės su seq &gt; lastReadSeq, neištrintos ir ne mano paties
/// (savo žinučių neskaičiuojame „neperskaitytomis“). mentionCount – iš jų tos, kuriose esu paminėtas.
/// Po dvi COUNT užklausas pokalbiui (tik puslapio pokalbiams, ≤ 100), naudoja (conversation_id, seq) indeksą.
/// </summary>
public static class Unread
{
    public static async Task<Dictionary<Guid, UnreadCounts>> CountAsync(
        MessagingDbContext db, Guid userId, IReadOnlyDictionary<Guid, long> lastReadSeqByConversation, CancellationToken ct)
    {
        var result = new Dictionary<Guid, UnreadCounts>();
        foreach (var (conversationId, lastRead) in lastReadSeqByConversation)
        {
            var unread = db.Messages.AsNoTracking()
                .Where(m => m.ConversationId == conversationId && m.Seq > lastRead && !m.Deleted && m.SenderId != userId);
            result[conversationId] = new UnreadCounts(
                await unread.CountAsync(ct),
                await unread.CountAsync(m => m.Mentions.Any(x => x.UserId == userId), ct));
        }
        return result;
    }
}
