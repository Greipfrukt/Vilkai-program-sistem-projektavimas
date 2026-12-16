using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Http;
using Synq.Search.Data;

namespace Synq.Search;

/// <summary>
/// Pokalbis, kurio nėra projekcijoje (sukurtas anksčiau nei atsirado search.events arba jo įvykis prarastas): tipas, kanalo
/// pavadinimas ir DIRECT/GROUP dalyviai paklausiami Messaging (<see cref="IConversationDirectory"/>) ir įrašomi į projekciją.
/// „Best effort“: Messaging nepasiekiamas ar pokalbio nerado → null, o kviečiantysis naudoja atsarginę reikšmę.
/// </summary>
public sealed class ConversationLookup(IConversationDirectory directory, IUserDirectory users, ILogger<ConversationLookup> logger)
{
    /// <summary>Įrašo pokalbį į <paramref name="db"/> (SaveChanges nekviečia). Grąžina naują įrašą arba null.</summary>
    public async Task<SearchConversation?> LearnAsync(SearchDbContext db, Guid conversationId, Guid askingUserId, CancellationToken ct)
    {
        ConversationInfo? info;
        try
        {
            info = await directory.GetAsync(conversationId, askingUserId, ct);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning("Conversation {ConversationId} unknown and Messaging unavailable: {Error}", conversationId, ex.Message);
            return null;
        }
        if (info is null)
            return null;

        var conversation = new SearchConversation
        {
            Id = info.Id,
            WorkspaceId = info.WorkspaceId,
            Type = info.Type,
            Name = info.Type == ConversationType.Channel ? info.Name : null,
        };
        db.Conversations.Add(conversation);

        if (info.Type != ConversationType.Channel)
        {
            var participants = info.Participants ?? [];
            var ids = participants.Select(p => p.UserId).ToList();
            var knownUsers = await db.Users.Where(u => ids.Contains(u.UserId)).Select(u => u.UserId).ToListAsync(ct);
            foreach (var participant in participants.DistinctBy(p => p.UserId))
            {
                db.Participants.Add(new SearchParticipant { ConversationId = info.Id, UserId = participant.UserId });
                if (knownUsers.Contains(participant.UserId) || db.Users.Local.Any(u => u.UserId == participant.UserId))
                    continue;
                // Vardų šaltinis – Auth; Messaging projekcija pati gali vardo nežinoti („Unknown user“).
                var name = await users.DisplayNameAsync(participant.UserId, askingUserId, ct) ?? participant.DisplayName;
                db.Users.Add(new SearchUser { UserId = participant.UserId, DisplayName = name, ProfileVersion = 0 });
            }
        }
        return conversation;
    }
}
