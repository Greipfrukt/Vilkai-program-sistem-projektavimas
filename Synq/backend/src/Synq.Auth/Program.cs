using Synq.Auth.Api;
using Synq.Auth.Consumers;
using Synq.Auth.Data;
using Synq.Auth.Domain;
using Synq.Common;
using Synq.Common.Caching;
using Synq.Common.Data;
using Synq.Common.Events;
using Synq.Common.Health;

// P-05 – Auth Service (FR-001–003): registracija, sesijos, profiliai.
var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.AddSynqDefaults("auth");
builder.Services.AddSynqDbContext<AuthDbContext>(config, AuthDbContext.Schema);
builder.Services.AddSynqRedis(config);
builder.Services.AddSynqRabbitMq(config, "auth");
builder.Services.AddOutboxRelay<AuthDbContext>(config);
builder.Services.AddEventConsumer<MembershipConsumer>(config);
builder.Services.AddHealthChecks().AddPostgresCheck(config).AddRabbitMqCheck().AddRedisCheck();

builder.Services.AddSingleton(new PasswordHasher(config.GetValue("Auth:PasswordIterations", PasswordHasher.DefaultIterations)));
builder.Services.AddSingleton<SessionService>();
builder.Services.AddSingleton<LoginRateLimiter>();

var app = builder.Build();

app.UseSynqDefaults();
app.MapUsersEndpoints();
app.MapSessionsEndpoints();
app.MapInternalEndpoints();

await app.MigrateDatabaseAsync<AuthDbContext>();
app.Run();

public partial class Program;
