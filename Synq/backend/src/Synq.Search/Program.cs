using Synq.Common;
using Synq.Common.Data;
using Synq.Common.Events;
using Synq.Common.Health;
using Synq.Common.Http;
using Synq.Search;
using Synq.Search.Api;
using Synq.Search.Data;

// A-07 – Search Service (FR-022, SHOULD): žinučių indeksas iš search.events ir paieška pagal teises.
var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.AddSynqDefaults("search");
builder.Services.AddSynqDbContext<SearchDbContext>(config, SearchDbContext.Schema);
builder.Services.AddSynqRabbitMq(config, "search");
builder.Services.AddEventConsumer<SearchConsumer>(config);
builder.Services.AddScoped<Indexer>();
builder.Services.AddScoped<ConversationLookup>();

builder.Services.AddSynqInternalClient(AccessFilter.WorkspaceClient, config["Services:Workspace"] ?? "http://workspace:8080");
// Adresai imami iš Services:Messaging (žr. AccessFilter); bazinis – tik kad klientas būtų sukonfigūruotas.
// Tą patį „messaging“ klientą naudoja ir MessagingConversationDirectory.
builder.Services.AddSynqInternalClient(AccessFilter.MessagingClient, "http://messaging-1:8080");
builder.Services.AddSingleton<IAccessFilter, AccessFilter>();
builder.Services.AddSingleton<IConversationDirectory, MessagingConversationDirectory>();
builder.Services.AddSynqInternalClient(AuthUserDirectory.ClientName, config["Services:Auth"] ?? "http://auth:8080");
builder.Services.AddSingleton<IUserDirectory, AuthUserDirectory>();

builder.Services.AddHealthChecks().AddPostgresCheck(config).AddRabbitMqCheck();

var app = builder.Build();

app.UseSynqDefaults();
app.MapSearchEndpoints();

await app.MigrateDatabaseAsync<SearchDbContext>();
app.Run();

public partial class Program;
