using Microsoft.EntityFrameworkCore;
using Synq.Auth.Data;
using Synq.Auth.Data.Entities;
using Synq.Common.Events;
using Synq.Common.Events.Consuming;
using Synq.Common.Events.Payloads;

namespace Synq.Auth.Consumers;

/// <summary>
/// workspace.member-added / -removed → <see cref="WorkspaceMembershipProjection"/> (P-05).
/// Taikoma tik jei membershipVersion didesnis už turimą – taip pavėlavę ar pakartoti įvykiai nieko nesugadina.
/// </summary>
public sealed class MembershipConsumer(
    IServiceScopeFactory scopes, RabbitMqConnection rabbit, TimeProvider time, ILogger<MembershipConsumer> logger)
    : DurableConsumer<AuthDbContext>(scopes, rabbit, time, logger)
{
    protected override string QueueName => "auth.events";

    protected override IReadOnlyCollection<string> EventTypes =>
        [Common.Events.EventTypes.WorkspaceMemberAdded, Common.Events.EventTypes.WorkspaceMemberRemoved];

    protected override async Task HandleAsync(EventEnvelope envelope, AuthDbContext db, IServiceProvider services, CancellationToken ct)
    {
        if (envelope.WorkspaceId is not { } workspaceId)
            return;

        var payload = envelope.PayloadAs<MembershipChanged>();
        var isMember = envelope.EventType == Common.Events.EventTypes.WorkspaceMemberAdded;

        var row = await db.WorkspaceMemberships.FindAsync([workspaceId, payload.UserId], ct);
        if (row is null)
        {
            db.WorkspaceMemberships.Add(new WorkspaceMembershipProjection
            {
                WorkspaceId = workspaceId,
                UserId = payload.UserId,
                IsMember = isMember,
                MembershipVersion = payload.MembershipVersion,
            });
        }
        else if (payload.MembershipVersion > row.MembershipVersion)
        {
            row.IsMember = isMember;
            row.MembershipVersion = payload.MembershipVersion;
        }
    }
}
