using Synq.Common;
using Synq.Common.Caching;
using Synq.Common.Health;
using Synq.Common.Http;
using Synq.Gateway;

// P-04 – API gateway (YARP). Maršrutai – appsettings.json pagal Synq.yaml „Gateway routing“.
// /internal/** ir /health/** neperduodami (tokių maršrutų nėra → 404).
// Limits: 429, 413, 504, 503 + Retry-After.
var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.AddSynqDefaults("gateway");
builder.Services.AddSynqRedis(config);
builder.Services.AddSynqInternalClient("auth", config["Services:Auth"] ?? "http://auth:8080");
builder.Services.AddSingleton<SessionValidator>();
builder.Services.AddHealthChecks().AddRedisCheck();
builder.Services.AddGatewayLimits();
builder.Services.AddReverseProxy().LoadFromConfig(config.GetSection("ReverseProxy"));

var app = builder.Build();

app.UseSynqDefaults();
app.UseMiddleware<OriginCheck>();
app.UseMiddleware<SessionValidationMiddleware>();
app.UseGatewayLimits();
app.MapReverseProxy();

app.Run();

public partial class Program;
