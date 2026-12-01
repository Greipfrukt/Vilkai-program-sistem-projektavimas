using Synq.Common;
using Synq.Common.Data;
using Synq.Common.Events;
using Synq.Common.Health;
using Synq.Workspace.Api;
using Synq.Workspace.Consumers;
using Synq.Workspace.Data;

// P-06 – P-09 – Workspace Service (FR-004–010): workspace'ai, nariai, kvietimai, kanalai, vidinė prieiga.
var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.AddSynqDefaults("workspace");
builder.Services.AddSynqDbContext<WorkspaceDbContext>(config, WorkspaceDbContext.Schema);
builder.Services.AddSynqRabbitMq(config, "workspace");
builder.Services.AddOutboxRelay<WorkspaceDbContext>(config);
builder.Services.AddEventConsumer<UserProfileConsumer>(config);
builder.Services.AddHealthChecks().AddPostgresCheck(config).AddRabbitMqCheck();

var app = builder.Build();

app.UseSynqDefaults();
app.MapWorkspacesEndpoints();
app.MapMembersEndpoints();
app.MapInvitationsEndpoints();
app.MapChannelsEndpoints();
app.MapParticipantsEndpoints();
app.MapInternalAccessEndpoints();

await app.MigrateDatabaseAsync<WorkspaceDbContext>();
app.Run();

public partial class Program;
