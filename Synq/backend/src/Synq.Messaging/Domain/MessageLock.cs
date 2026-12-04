using Microsoft.EntityFrameworkCore;
using Synq.Messaging.Data;
using Synq.Messaging.Data.Entities;

namespace Synq.Messaging.Domain;

public static class MessageLock
{
    /// <summary>
    /// Užrakina žinutės eilutę iki transakcijos pabaigos ir grąžina naujausią jos būseną (sekama EF).
    /// Tuščias UPDATE (edit_version = edit_version) per EF ExecuteUpdate laiko eilutės užraktą taip pat kaip
    /// SELECT ... FOR UPDATE, tik be gryno SQL. Kviesti tik atidarytoje transakcijoje.
    /// </summary>
    public static async Task<Message> LockMessageAsync(this MessagingDbContext db, Guid messageId, CancellationToken ct)
    {
        await db.Messages
            .Where(m => m.Id == messageId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.EditVersion, m => m.EditVersion), ct);
        return await db.Messages.SingleAsync(m => m.Id == messageId, ct);
    }
}
