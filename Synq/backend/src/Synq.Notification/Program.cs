using Synq.Common;
using Synq.Common.Data;
using Synq.Common.Events;
using Synq.Common.Health;
using Synq.Common.Http;
using Synq.Notification;
using Synq.Notification.Api;
using Synq.Notification.Data;

// A-08 – Notification Service (FR-023, SHOULD): DIRECT_MESSAGE ir MENTION pranešimai iš notification.events.
var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.AddSynqDefaults("notification");
builder.Services.AddSynqDbContext<NotificationDbContext>(config, NotificationDbContext.Schema);
builder.Services.AddSynqRabbitMq(config, "notification");
builder.Services.AddOutboxRelay<NotificationDbContext>(config);
builder.Services.AddEventConsumer<NotificationConsumer>(config);
builder.Services.AddScoped<NotificationCreator>();

builder.Services.AddSynqInternalClient(WorkspaceChannelAccess.ClientName, config["Services:Workspace"] ?? "http://workspace:8080");
builder.Services.AddSingleton<IChannelAccess, WorkspaceChannelAccess>();
builder.Services.AddSynqInternalClient(AuthUserDirectory.ClientName, config["Services:Auth"] ?? "http://auth:8080");
builder.Services.AddSingleton<IUserDirectory, AuthUserDirectory>();
// Adresai imami iš Services:Messaging (žr. MessagingConversationDirectory); bazinis – tik kad klientas būtų sukonfigūruotas.
builder.Services.AddSynqInternalClient(MessagingConversationDirectory.ClientName, "http://messaging-1:8080");
builder.Services.AddSingleton<IConversationDirectory, MessagingConversationDirectory>();

builder.Services.AddHealthChecks().AddPostgresCheck(config).AddRabbitMqCheck();

var app = builder.Build();

app.UseSynqDefaults();
app.MapNotificationsEndpoints();

await app.MigrateDatabaseAsync<NotificationDbContext>();
app.Run();

public partial class Program;
