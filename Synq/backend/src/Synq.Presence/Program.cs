using Synq.Common;
using Synq.Common.Caching;
using Synq.Common.Events;
using Synq.Common.Health;
using Synq.Common.Http;
using Synq.Presence;
using Synq.Presence.Api;

// R-09 – Presence Service (FR-020): online būsena Redis'e, presence.changed per synq.transient.
var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.AddSynqDefaults("presence");
builder.Services.AddSynqRedis(config);
builder.Services.AddSynqRabbitMq(config, "presence");
builder.Services.AddHealthChecks().AddRedisCheck().AddRabbitMqCheck();

var options = new PresenceOptions();
config.GetSection("Presence").Bind(options);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<PresenceStore>();
if (RabbitMqOptions.From(config).Enabled)
    builder.Services.AddSingleton<IPresencePublisher, RabbitPresencePublisher>();
else
    builder.Services.AddSingleton<IPresencePublisher, NoopPresencePublisher>();
builder.Services.AddHostedService<ExpiryWatcher>();

builder.Services.AddSynqInternalClient(WorkspaceMembersClient.ClientName, config["Services:Workspace"] ?? "http://workspace:8080");
builder.Services.AddSingleton<IWorkspaceMembers, WorkspaceMembersClient>();

var app = builder.Build();

app.UseSynqDefaults();
app.MapPresenceEndpoints();

app.Run();

public partial class Program;
