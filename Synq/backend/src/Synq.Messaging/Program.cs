using Microsoft.Extensions.Diagnostics.HealthChecks;
using Synq.Common;
using Synq.Common.Caching;
using Synq.Common.Data;
using Synq.Common.Events;
using Synq.Common.Health;
using Synq.Common.Http;
using Synq.Messaging.Api;
using Synq.Messaging.Clients;
using Synq.Messaging.Consumers;
using Synq.Messaging.Data;
using Synq.Messaging.Domain;
using Synq.Messaging.Realtime;

// R-01–R-08 – Messaging Service (FR-011–019, 021), 2 instancijos.
var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.AddSynqDefaults("messaging");
builder.Services.AddSynqDbContext<MessagingDbContext>(config, MessagingDbContext.Schema);
builder.Services.AddSynqRedis(config);
builder.Services.AddSynqRabbitMq(config, $"messaging:{config["Messaging:InstanceId"] ?? "local"}");
builder.Services.AddOutboxRelay<MessagingDbContext>(config);
builder.Services.AddEventConsumer<ProjectionConsumer>(config);
builder.Services.AddScoped<ProjectionHandler>();

builder.Services.AddSynqInternalClient(WorkspaceAccessClient.ClientName, config["Services:Workspace"] ?? "http://workspace:8080");
builder.Services.AddSingleton<IWorkspaceAccess, WorkspaceAccessClient>();
builder.Services.AddSingleton<ISendRateLimiter, RedisSendRateLimiter>();
builder.Services.AddScoped<ConversationGuard>();
builder.Services.AddScoped<MessageReader>();
builder.Services.AddScoped<MentionResolver>();
builder.Services.AddScoped<MessageSender>();
builder.Services.AddScoped<MessageEditor>();
builder.Services.AddScoped<ReactionService>();
builder.Services.AddScoped<ConversationViews>();

// R-05 – WebSocket ir gyvas fan-out.
var realtime = new RealtimeOptions();
config.GetSection("Messaging:Ws").Bind(realtime);
builder.Services.AddSingleton(realtime);
builder.Services.AddSingleton<ConnectionRegistry>();
builder.Services.AddSingleton<RevocationHandler>();
builder.Services.AddSingleton<LiveEventDispatcher>();
builder.Services.AddHostedService<HeartbeatMonitor>();

// R-09 – Presence heartbeat iš WS.
builder.Services.AddSynqInternalClient(PresenceClient.ClientName, config["Services:Presence"] ?? "http://presence:8080");
builder.Services.AddSingleton<IPresenceClient, PresenceClient>();
builder.Services.AddSingleton<IConnectionHooks, PresenceHooks>();

// Sesijos tikrinimas per heartbeat: atsijungus WS uždaromas su 4001.
builder.Services.AddSynqInternalClient(AuthSessionCheck.ClientName, config["Services:Auth"] ?? "http://auth:8080");
builder.Services.AddSingleton<ISessionCheck, AuthSessionCheck>();
builder.Services.AddSingleton<IConnectionHooks, SessionHooks>();
if (RabbitMqOptions.From(config).Enabled)
    builder.Services.AddHostedService<LiveEventFanout>();

// Redis čia tik siuntimo limitui, kuris be jo leidžia siųsti - jo gedimas neturi išjungti abiejų instancijų gateway'uje.
builder.Services.AddHealthChecks().AddPostgresCheck(config).AddRedisCheck(HealthStatus.Degraded).AddRabbitMqCheck();

var app = builder.Build();

app.UseSynqDefaults();
app.UseWebSockets();
app.MapConversationsEndpoints();
app.MapMessagesEndpoints();
app.MapReactionsEndpoints();
app.MapReadCursorEndpoints();
app.MapMessagingInternalEndpoints();
app.MapWsEndpoint();

await app.MigrateDatabaseAsync<MessagingDbContext>();
app.Run();

public partial class Program;
