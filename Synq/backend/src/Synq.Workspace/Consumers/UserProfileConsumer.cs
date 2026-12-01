using Synq.Common.Events;
using Synq.Common.Events.Consuming;
using Synq.Common.Events.Payloads;
using Synq.Workspace.Data;
using Synq.Workspace.Data.Entities;

namespace Synq.Workspace.Consumers;

/// <summary>
/// user.profile-updated → <see cref="UserProfile"/> projekcija (P-06). Iš jos – narių vardai, el. paštai
/// (kvietimų atitikimui) ir „mano kvietimai“. Taikomas tik didesnis profileVersion.
/// </summary>
public sealed class UserProfileConsumer(
    IServiceScopeFactory scopes, RabbitMqConnection rabbit, TimeProvider time, ILogger<UserProfileConsumer> logger)
    : DurableConsumer<WorkspaceDbContext>(scopes, rabbit, time, logger)
{
    protected override string QueueName => "workspace.events";

    protected override IReadOnlyCollection<string> EventTypes => [Common.Events.EventTypes.UserProfileUpdated];

    protected override async Task HandleAsync(EventEnvelope envelope, WorkspaceDbContext db, IServiceProvider services, CancellationToken ct)
    {
        var payload = envelope.PayloadAs<UserProfileUpdated>();
        var profile = await db.UserProfiles.FindAsync([payload.UserId], ct);
        if (profile is null)
        {
            db.UserProfiles.Add(new UserProfile
            {
                UserId = payload.UserId,
                DisplayName = payload.DisplayName,
                Email = payload.Email,
                ProfileVersion = payload.ProfileVersion,
            });
        }
        else if (payload.ProfileVersion > profile.ProfileVersion)
        {
            profile.DisplayName = payload.DisplayName;
            profile.Email = payload.Email;
            profile.ProfileVersion = payload.ProfileVersion;
        }
    }
}
