using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Workspace.Data;
using Synq.Workspace.Data.Entities;
using Synq.Workspace.Domain;

namespace Synq.Workspace.Api;

/// <summary>Bendri „ar galiu?“ patikrinimai endpoint'ams. Pačios taisyklės – <see cref="AccessRules"/>.</summary>
public static class WorkspaceGuard
{
    public const string UnknownUserName = "Unknown user";

    /// <summary>
    /// Mano narystė workspace'e. Workspace nėra → 404; esu ne narys → 403
    /// (yaml: 403 = prisijungęs, bet neleidžiama; turinio neatskleidžiame).
    /// </summary>
    public static async Task<Membership> RequireMemberAsync(this WorkspaceDbContext db, Guid workspaceId, Guid userId, CancellationToken ct)
    {
        var membership = await db.Memberships.AsNoTracking()
            .FirstOrDefaultAsync(m => m.WorkspaceId == workspaceId && m.UserId == userId, ct);
        if (membership is not null)
            return membership;

        throw await db.Workspaces.AnyAsync(w => w.Id == workspaceId, ct) ? ApiException.Forbidden() : ApiException.NotFound();
    }

    /// <summary>
    /// Užrakina workspace eilutę iki transakcijos pabaigos (SELECT … FOR UPDATE). Visi rolių ir narysčių pakeitimai
    /// eina pro šį užraktą, todėl lygiagrečios operacijos (pvz. du perdavimai) vykdomos paeiliui ir OWNER visada lieka vienas.
    /// </summary>
    public static async Task LockWorkspaceAsync(this WorkspaceDbContext db, Guid workspaceId, CancellationToken ct)
    {
        var found = await db.Database.SqlQuery<Guid>(
            $"SELECT id AS \"Value\" FROM workspace.workspaces WHERE id = {workspaceId} FOR UPDATE").ToListAsync(ct);
        if (found.Count == 0)
            throw ApiException.NotFound();
    }

    public static async Task<Membership> RequireManagerAsync(this WorkspaceDbContext db, Guid workspaceId, Guid userId, CancellationToken ct)
    {
        var membership = await db.RequireMemberAsync(workspaceId, userId, ct);
        return AccessRules.CanManageMembers(membership.Role) ? membership : throw ApiException.Forbidden();
    }

    /// <summary>Kanalas + mano prieiga. Kanalo nėra → 404; negaliu jo skaityti → 403.</summary>
    public static async Task<(Channel Channel, Membership Membership, ChannelAccess Access)> RequireReadableChannelAsync(
        this WorkspaceDbContext db, Guid channelId, Guid userId, CancellationToken ct, bool track = false)
    {
        var query = track ? db.Channels : db.Channels.AsNoTracking();
        var channel = await query.FirstOrDefaultAsync(c => c.Id == channelId, ct) ?? throw ApiException.NotFound();
        var membership = await db.RequireMemberAsync(channel.WorkspaceId, userId, ct);
        var isParticipant = await db.ChannelParticipants.AnyAsync(p => p.ChannelId == channelId && p.UserId == userId, ct);
        var access = AccessRules.ForChannel(membership.Role, channel.Visibility, channel.Archived, isParticipant);
        return access.CanRead ? (channel, membership, access) : throw ApiException.Forbidden();
    }

    /// <summary>
    /// Enum iš query parametro: priima kontrakto formą (<c>ADMINISTRATOR</c>, <c>PUBLIC</c>).
    /// Minimal API standartinis enum parseris to nemoka (jis tikisi <c>Administrator</c>).
    /// </summary>
    public static T? ParseQueryEnum<T>(string? value, string name) where T : struct, Enum
    {
        if (string.IsNullOrEmpty(value))
            return null;
        return Enum.TryParse<T>(value.Replace("_", ""), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            && !int.TryParse(value, out _)
            ? parsed
            : throw ApiException.BadRequest($"Invalid value for '{name}'.");
    }

    /// <summary>ILIKE šablonas „turi poeilutę“ su išvengtais %, _ ir \.</summary>
    public static string ContainsPattern(string q) =>
        "%" + q.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    public static void ValidateQ(string? q)
    {
        if (q is not null && (q.Trim().Length == 0 || q.Trim().Length > 100))
            throw ApiException.BadRequest("q must be 1-100 characters.");
    }
}
