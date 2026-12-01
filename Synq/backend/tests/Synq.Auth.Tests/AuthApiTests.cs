using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Synq.Auth.Data;
using Synq.Auth.Domain;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.TestKit;

namespace Synq.Auth.Tests;

[Collection(InfrastructureCollection.Name)]
public sealed class AuthApiTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly ServiceFactory<Program> _factory = new(infra);
    private HttpClient _anonymous = null!;

    public Task InitializeAsync()
    {
        _anonymous = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<(HttpResponseMessage Response, JsonElement Body, string Email)> RegisterAsync(string password = "correct-horse-1")
    {
        var email = HttpTestExtensions.UniqueEmail("auth");
        var response = await _anonymous.PostJsonAsync("/api/v1/users", new { email, displayName = "Alice", password });
        return (response, await response.ReadJsonAsync(), email);
    }

    private static int ProfileVersion(OutboxMessage evt) =>
        JsonDocument.Parse(evt.Body).RootElement.GetProperty("payload").GetProperty("profileVersion").GetInt32();

    private static string SessionToken(HttpResponseMessage response)
    {
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("synq_session="));
        return cookie.Split(';')[0]["synq_session=".Length..];
    }

    [Fact]
    public async Task Register_creates_user_session_cookie_and_profile_event()
    {
        var (response, body, email) = await RegisterAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(email, body.GetProperty("user").GetProperty("email").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("user").GetProperty("avatarUrl").ValueKind);

        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("synq_session="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", SessionToken(response));

        // Įvykis įrašytas į outbox toje pačioje transakcijoje.
        var userId = body.GetProperty("user").GetProperty("id").GetGuid();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var evt = await db.Set<OutboxMessage>().SingleAsync(o => o.AggregateId == userId);
        Assert.Equal(EventTypes.UserProfileUpdated, evt.EventType);
        Assert.Equal(1, ProfileVersion(evt));

        // Slaptažodis ir tokenas DB nesaugomi atviru tekstu.
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        Assert.StartsWith("pbkdf2-sha512$", user.PasswordHash);
        Assert.False(await db.Sessions.AnyAsync(s => s.UserId == userId && s.TokenHash.Length != 32));
    }

    [Fact]
    public async Task Register_with_taken_email_is_409_case_insensitive()
    {
        var (_, _, email) = await RegisterAsync();
        var response = await _anonymous.PostJsonAsync("/api/v1/users",
            new { email = email.ToUpperInvariant(), displayName = "Bob", password = "correct-horse-1" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("EMAIL_TAKEN", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Register_with_invalid_fields_is_422_with_fieldErrors()
    {
        var response = await _anonymous.PostJsonAsync("/api/v1/users", new { email = "nope", displayName = "", password = "short" });

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("VALIDATION_FAILED", error.Code);
        Assert.Equal(["email", "displayName", "password"], error.FieldErrors!.Select(f => f.Field));
        Assert.NotEqual(Guid.Empty, error.CorrelationId);
    }

    [Fact]
    public async Task Malformed_json_is_400_BAD_REQUEST()
    {
        var response = await _anonymous.PostAsync("/api/v1/users",
            new StringContent("{not json", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("BAD_REQUEST", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_give_the_same_401()
    {
        var (_, _, email) = await RegisterAsync();

        var wrongPassword = await _anonymous.PostJsonAsync("/api/v1/sessions", new { email, password = "wrong-password" });
        var unknownEmail = await _anonymous.PostJsonAsync("/api/v1/sessions",
            new { email = HttpTestExtensions.UniqueEmail(), password = "wrong-password" });

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        var a = await wrongPassword.ReadErrorAsync();
        var b = await unknownEmail.ReadErrorAsync();
        Assert.Equal("INVALID_CREDENTIALS", a.Code);
        Assert.Equal((a.Code, a.Message), (b.Code, b.Message));
    }

    [Fact]
    public async Task Ten_failed_sign_ins_return_429_with_Retry_After()
    {
        var (_, _, email) = await RegisterAsync();
        for (var i = 0; i < 10; i++)
            await _anonymous.PostJsonAsync("/api/v1/sessions", new { email, password = "wrong-password" });

        var response = await _anonymous.PostJsonAsync("/api/v1/sessions", new { email, password = "correct-horse-1" });

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("RATE_LIMITED", (await response.ReadErrorAsync()).Code);
        Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero);
    }

    private async Task<HttpStatusCode> SignInFromAsync(string ip, string email, string password)
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", ip);
        return (await client.PostJsonAsync("/api/v1/sessions", new { email, password })).StatusCode;
    }

    [Fact]
    public async Task Failed_sign_ins_from_another_ip_do_not_lock_out_the_owner()
    {
        var (_, _, email) = await RegisterAsync();
        for (var i = 0; i < LoginRateLimiter.MaxFailuresPerIp; i++)
            await SignInFromAsync("203.0.113.1", email, "wrong-password");

        Assert.Equal(HttpStatusCode.TooManyRequests, await SignInFromAsync("203.0.113.1", email, "correct-horse-1"));
        Assert.Equal(HttpStatusCode.Created, await SignInFromAsync("203.0.113.2", email, "correct-horse-1"));
    }

    [Fact]
    public async Task Failed_sign_ins_from_many_ips_hit_the_total_limit()
    {
        var (_, _, email) = await RegisterAsync();
        var limiter = _factory.Services.GetRequiredService<LoginRateLimiter>();
        for (var i = 0; i < LoginRateLimiter.MaxFailuresTotal; i++)
            await limiter.RecordFailureAsync(email, $"198.51.100.{i}");

        Assert.Equal(HttpStatusCode.TooManyRequests, await SignInFromAsync("203.0.113.3", email, "correct-horse-1"));
    }

    [Fact]
    public async Task Validate_returns_session_and_sign_out_revokes_it()
    {
        var (signUp, body, email) = await RegisterAsync();
        var token = SessionToken(signUp);
        var internalClient = _factory.CreateInternalClient();

        var valid = await (await internalClient.PostJsonAsync("/internal/v1/sessions/validate", new { token })).ReadJsonAsync();
        Assert.True(valid.GetProperty("valid").GetBoolean());
        var userId = valid.GetProperty("userId").GetGuid();
        var sessionId = valid.GetProperty("sessionId").GetGuid();
        Assert.Equal(body.GetProperty("sessionId").GetGuid(), sessionId);

        var user = _factory.CreateClientAs(userId, sessionId);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/v1/sessions/current")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await user.DeleteAsync("/api/v1/sessions/current")).StatusCode);

        var after = await (await internalClient.PostJsonAsync("/internal/v1/sessions/validate", new { token })).ReadJsonAsync();
        Assert.False(after.GetProperty("valid").GetBoolean());

        var current = await user.GetAsync("/api/v1/sessions/current");
        Assert.Equal(HttpStatusCode.Unauthorized, current.StatusCode);
        Assert.Equal("SESSION_EXPIRED", (await current.ReadErrorAsync()).Code);

        // Prisijungti vėl galima.
        Assert.Equal(HttpStatusCode.Created,
            (await _anonymous.PostJsonAsync("/api/v1/sessions", new { email, password = "correct-horse-1" })).StatusCode);
    }

    [Fact]
    public async Task Internal_endpoint_requires_internal_token()
    {
        var response = await _anonymous.PostJsonAsync("/internal/v1/sessions/validate", new { token = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Changing_display_name_increments_profile_version()
    {
        var (_, body, _) = await RegisterAsync();
        var userId = body.GetProperty("user").GetProperty("id").GetGuid();
        var user = _factory.CreateClientAs(userId);

        var response = await user.PatchJsonAsync("/api/v1/users/me", new { displayName = "  Alice B  " });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Alice B", (await response.ReadJsonAsync()).GetProperty("displayName").GetString());

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var events = await db.Set<OutboxMessage>().Where(o => o.AggregateId == userId).OrderBy(o => o.OccurredAtUtc).ToListAsync();
        Assert.Equal(2, events.Count);
        Assert.Equal(2, ProfileVersion(events[1]));
    }

    [Fact]
    public async Task Concurrent_display_name_changes_get_distinct_profile_versions()
    {
        var (_, body, _) = await RegisterAsync();
        var userId = body.GetProperty("user").GetProperty("id").GetGuid();

        var responses = await Task.WhenAll(Enumerable.Range(1, 5).Select(i =>
            _factory.CreateClientAs(userId).PatchJsonAsync("/api/v1/users/me", new { displayName = $"Alice {i}" })));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var events = await db.Set<OutboxMessage>().Where(o => o.AggregateId == userId).ToListAsync();
        Assert.Equal([1, 2, 3, 4, 5, 6], events.Select(ProfileVersion).Order());

        // Didžiausios versijos įvykis turi tą patį vardą kaip Auth DB – kitaip projekcijos liktų su kitu vardu.
        var latest = events.MaxBy(ProfileVersion)!;
        var latestName = JsonDocument.Parse(latest.Body).RootElement.GetProperty("payload").GetProperty("displayName").GetString();
        Assert.Equal((await db.Users.SingleAsync(u => u.Id == userId)).DisplayName, latestName);
    }

    [Fact]
    public async Task Other_users_profile_is_hidden_without_a_shared_workspace()
    {
        var (_, a, _) = await RegisterAsync();
        var (_, b, _) = await RegisterAsync();
        var userA = _factory.CreateClientAs(a.GetProperty("user").GetProperty("id").GetGuid());

        var response = await userA.GetAsync($"/api/v1/users/{b.GetProperty("user").GetProperty("id").GetGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Requests_without_gateway_identity_are_401()
    {
        var response = await _anonymous.GetAsync("/api/v1/users/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("AUTH_REQUIRED", (await response.ReadErrorAsync()).Code);
    }
}
