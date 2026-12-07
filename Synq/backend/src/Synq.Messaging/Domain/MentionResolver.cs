using Microsoft.EntityFrameworkCore;
using Synq.Common.Errors;
using Synq.Messaging.Clients;
using Synq.Messaging.Data;

namespace Synq.Messaging.Domain;

/// <summary>Teksto <c>&lt;@userId&gt;</c> paminėjimai, palikti tik workspace nariams (siuntimas R-02, redagavimas R-06).</summary>
public sealed class MentionResolver(MessagingDbContext db, IWorkspaceAccess access, ILogger<MentionResolver> logger)
{
    /// <summary>
    /// Paminėti gali būti tik workspace nariai. Pirmiausia – projekcija; nežinomus (projekcija dar neatnaujinta)
    /// tikrina Workspace. Jei jis nepasiekiamas – paminėjimas praleidžiamas, bet žinutė vis tiek išsiunčiama.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> ResolveAsync(Guid workspaceId, string text, CancellationToken ct)
    {
        var candidates = Mentions.Parse(text);
        if (candidates.Count == 0)
            return [];

        var known = await db.WorkspaceMembers.AsNoTracking()
            .Where(m => m.WorkspaceId == workspaceId && candidates.Contains(m.UserId))
            .ToDictionaryAsync(m => m.UserId, m => m.Active, ct);

        var result = new List<Guid>();
        foreach (var id in candidates)
        {
            if (known.TryGetValue(id, out var active))
            {
                if (active)
                    result.Add(id);
                continue;
            }

            try
            {
                if ((await access.CheckAsync(id, workspaceId, null, AccessActions.WorkspaceRead, ct)).Allowed)
                    result.Add(id);
            }
            catch (ApiException ex) when (ex.Code == ErrorCodes.DependencyUnavailable)
            {
                logger.LogWarning("Mention of {UserId} dropped: workspace access unavailable", id);
            }
        }
        return result;
    }
}
