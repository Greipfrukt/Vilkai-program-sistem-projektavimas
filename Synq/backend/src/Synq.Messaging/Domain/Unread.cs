using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Synq.Messaging.Data;
using Synq.Messaging.Data.Entities;

namespace Synq.Messaging.Domain;

/// <summary>Vieno pokalbio neperskaitytų suvestinė vartotojui.</summary>
public readonly record struct UnreadCounts(int UnreadCount, int MentionCount);

/// <summary>
/// Neperskaitytų skaičiavimas (FR-021): žinutės su seq &gt; lastReadSeq, neištrintos ir ne mano paties
/// (savo žinučių neskaičiuojame „neperskaitytomis“). mentionCount – iš jų tos, kuriose esu paminėtas.
/// <para>
/// <b>Viena SQL užklausa visiems pokalbiams</b> (NFR-002): kiekvieno pokalbio sąlyga
/// <c>(conversation_id = c AND seq &gt; lastRead)</c> sujungiama per OR, rezultatas grupuojamas pagal pokalbį,
/// o abu skaičiai gaunami tame pačiame SELECT (<c>COUNT(*)</c> ir filtruotas <c>COUNT</c>). Anksčiau buvo
/// po dvi užklausas kiekvienam pokalbiui – 100 pokalbių sąrašui iki 200 užklausų. Naudoja (conversation_id, seq) indeksą.
/// </para>
/// </summary>
public static class Unread
{
    public static async Task<Dictionary<Guid, UnreadCounts>> CountAsync(
        MessagingDbContext db, Guid userId, IReadOnlyDictionary<Guid, long> lastReadSeqByConversation, CancellationToken ct)
    {
        // Pokalbiai be neperskaitytų į grupavimo rezultatą nepatenka – jiems lieka 0.
        var result = lastReadSeqByConversation.Keys.ToDictionary(id => id, _ => new UnreadCounts(0, 0));
        if (result.Count == 0)
            return result;

        var counts = await db.Messages.AsNoTracking()
            .Where(AfterLastRead(lastReadSeqByConversation))
            .Where(m => !m.Deleted && m.SenderId != userId)
            .GroupBy(m => m.ConversationId)
            .Select(g => new
            {
                ConversationId = g.Key,
                Unread = g.Count(),
                Mentions = g.Count(m => m.Mentions.Any(x => x.UserId == userId)),
            })
            .ToListAsync(ct);

        foreach (var row in counts)
            result[row.ConversationId] = new UnreadCounts(row.Unread, row.Mentions);
        return result;
    }

    /// <summary>
    /// <c>m =&gt; (m.ConversationId == c1 &amp;&amp; m.Seq &gt; l1) || (m.ConversationId == c2 &amp;&amp; m.Seq &gt; l2) || …</c>.
    /// Reikšmės perduodamos SQL <b>parametrais</b> (<see cref="Param{T}"/>), ne literalais: tada SQL tekstas priklauso tik nuo
    /// pokalbių skaičiaus (≤ 100 variantų), EF kešuoja sukompiliuotą užklausą, o Postgres – jos planą.
    /// Su <c>Expression.Constant(reikšmė)</c> kiekvienas kvietimas būtų naujas SQL tekstas.
    /// </summary>
    private static Expression<Func<Message, bool>> AfterLastRead(IReadOnlyDictionary<Guid, long> lastReadSeqByConversation)
    {
        var message = Expression.Parameter(typeof(Message), "m");
        Expression? body = null;
        foreach (var (conversationId, lastRead) in lastReadSeqByConversation)
        {
            var term = Expression.AndAlso(
                Expression.Equal(Expression.Property(message, nameof(Message.ConversationId)), Param(conversationId)),
                Expression.GreaterThan(Expression.Property(message, nameof(Message.Seq)), Param(lastRead)));
            body = body is null ? term : Expression.OrElse(body, term);
        }
        return Expression.Lambda<Func<Message, bool>>(body!, message);
    }

    /// <summary>Reikšmė, įvilkta į objektą – EF ją mato kaip uždarymo (closure) lauką ir paverčia SQL parametru.</summary>
    private static MemberExpression Param<T>(T value) =>
        Expression.Property(Expression.Constant(new Box<T>(value)), nameof(Box<T>.Value));

    private sealed record Box<T>(T Value);
}
