using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.TestKit;
using Synq.Workspace.Data;
using Synq.Workspace.Data.Entities;

namespace Synq.Workspace.Tests;

[Collection(InfrastructureCollection.Name)]
public sealed class WorkspaceApiTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly ServiceFactory<Program> _factory = new(infra);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    /// <summary>Vartotojas su profilio projekcija (tarsi user.profile-updated jau atėjo iš Auth).</summary>
    private async Task<(Guid Id, string Email, HttpClient Client)> UserAsync(string name)
    {
        var id = Guid.NewGuid();
        var email = HttpTestExtensions.UniqueEmail(name.ToLowerInvariant());
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkspaceDbContext>();
        db.UserProfiles.Add(new UserProfile { UserId = id, DisplayName = name, Email = email, ProfileVersion = 1 });
        await db.SaveChangesAsync();
        return (id, email, _factory.CreateClientAs(id));
    }

    private static async Task<Guid> CreateWorkspaceAsync(HttpClient owner, string name = "Vilkai")
    {
        var response = await owner.PostJsonAsync("/api/v1/workspaces", new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.ReadJsonAsync()).GetProperty("id").GetGuid();
    }

    /// <summary>Pakviečia ir priima kvietimą – grąžina naujo nario klientą.</summary>
    private async Task<(Guid Id, HttpClient Client)> AddMemberAsync(HttpClient owner, Guid workspaceId, string name)
    {
        var user = await UserAsync(name);
        var invitation = await (await owner.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/invitations", new { email = user.Email })).ReadJsonAsync();
        var token = invitation.GetProperty("link").GetString()!.Split('/').Last();
        var join = await user.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/members", new { invitationToken = token });
        Assert.Equal(HttpStatusCode.Created, join.StatusCode);
        return (user.Id, user.Client);
    }

    [Fact]
    public async Task Creator_becomes_owner_and_member_added_event_is_written()
    {
        var alice = await UserAsync("Alice");
        var workspaceId = await CreateWorkspaceAsync(alice.Client);

        var workspace = await (await alice.Client.GetAsync($"/api/v1/workspaces/{workspaceId}")).ReadJsonAsync();
        Assert.Equal("OWNER", workspace.GetProperty("myRole").GetString());
        Assert.Equal(1, workspace.GetProperty("memberCount").GetInt32());

        var list = await (await alice.Client.GetAsync("/api/v1/workspaces")).ReadJsonAsync();
        Assert.Contains(list.GetProperty("items").EnumerateArray(), w => w.GetProperty("id").GetGuid() == workspaceId);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkspaceDbContext>();
        var evt = await db.Set<OutboxMessage>().SingleAsync(o => o.AggregateId == workspaceId);
        Assert.Equal(EventTypes.WorkspaceMemberAdded, evt.EventType);
    }

    [Fact]
    public async Task Non_member_gets_403_and_missing_workspace_404()
    {
        var alice = await UserAsync("Alice");
        var eve = await UserAsync("Eve");
        var workspaceId = await CreateWorkspaceAsync(alice.Client);

        Assert.Equal(HttpStatusCode.Forbidden, (await eve.Client.GetAsync($"/api/v1/workspaces/{workspaceId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await eve.Client.GetAsync($"/api/v1/workspaces/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Invitation_flow_creates_exactly_one_membership()
    {
        var alice = await UserAsync("Alice");
        var bob = await UserAsync("Bob");
        var workspaceId = await CreateWorkspaceAsync(alice.Client);

        var created = await alice.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/invitations", new { email = bob.Email.ToUpperInvariant() });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var invitation = await created.ReadJsonAsync();
        var token = invitation.GetProperty("link").GetString()!.Split('/').Last();
        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);

        // Peržiūra be prisijungimo – el. paštas maskuotas.
        var preview = await (await _factory.CreateClient().GetAsync($"/api/v1/invitations/{token}")).ReadJsonAsync();
        Assert.Equal("PENDING", preview.GetProperty("status").GetString());
        Assert.StartsWith("b***@", preview.GetProperty("maskedEmail").GetString());

        // Bob mato kvietimą „mano kvietimuose“ ir priima pagal id.
        var mine = await (await bob.Client.GetAsync("/api/v1/invitations")).ReadJsonAsync();
        Assert.Equal(1, mine.GetProperty("total").GetInt32());
        var invitationId = invitation.GetProperty("id").GetGuid();
        var join = await bob.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/members", new { invitationId });
        Assert.Equal(HttpStatusCode.Created, join.StatusCode);
        Assert.Equal("MEMBER", (await join.ReadJsonAsync()).GetProperty("role").GetString());

        // Antras bandymas – jau narys.
        var again = await bob.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/members", new { invitationToken = token });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("ALREADY_MEMBER", (await again.ReadErrorAsync()).Code);

        var members = await (await alice.Client.GetAsync($"/api/v1/workspaces/{workspaceId}/members")).ReadJsonAsync();
        Assert.Equal(2, members.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Invitation_for_another_email_is_403_and_revoked_is_409()
    {
        var alice = await UserAsync("Alice");
        var bob = await UserAsync("Bob");
        var carol = await UserAsync("Carol");
        var workspaceId = await CreateWorkspaceAsync(alice.Client);

        var first = await (await alice.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/invitations", new { email = bob.Email })).ReadJsonAsync();
        var firstToken = first.GetProperty("link").GetString()!.Split('/').Last();

        var mismatch = await carol.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/members", new { invitationToken = firstToken });
        Assert.Equal(HttpStatusCode.Forbidden, mismatch.StatusCode);
        Assert.Equal("INVITATION_EMAIL_MISMATCH", (await mismatch.ReadErrorAsync()).Code);

        // Naujas kvietimas tam pačiam el. paštui atšaukia senąjį.
        await alice.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/invitations", new { email = bob.Email });
        var revoked = await bob.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/members", new { invitationToken = firstToken });
        Assert.Equal(HttpStatusCode.Conflict, revoked.StatusCode);
        Assert.Equal("INVITATION_REVOKED", (await revoked.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Member_cannot_invite_or_see_emails()
    {
        var alice = await UserAsync("Alice");
        var workspaceId = await CreateWorkspaceAsync(alice.Client);
        var bob = await AddMemberAsync(alice.Client, workspaceId, "Bob");

        var invite = await bob.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/invitations", new { email = HttpTestExtensions.UniqueEmail() });
        Assert.Equal(HttpStatusCode.Forbidden, invite.StatusCode);

        var asMember = await (await bob.Client.GetAsync($"/api/v1/workspaces/{workspaceId}/members")).ReadJsonAsync();
        Assert.All(asMember.GetProperty("items").EnumerateArray(), m => Assert.False(m.TryGetProperty("email", out _)));

        var asOwner = await (await alice.Client.GetAsync($"/api/v1/workspaces/{workspaceId}/members?role=MEMBER&sort=-joinedAtUtc")).ReadJsonAsync();
        var onlyMember = Assert.Single(asOwner.GetProperty("items").EnumerateArray());
        Assert.True(onlyMember.TryGetProperty("email", out _));
    }

    [Fact]
    public async Task Unknown_sort_field_is_400()
    {
        var alice = await UserAsync("Alice");
        var response = await alice.Client.GetAsync("/api/v1/workspaces?sort=ownerPassword");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("BAD_REQUEST", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Channel_rules_create_visibility_join_archive()
    {
        var alice = await UserAsync("Alice");
        var workspaceId = await CreateWorkspaceAsync(alice.Client);
        var bob = await AddMemberAsync(alice.Client, workspaceId, "Bob");

        // Paprastas narys kanalų nekuria.
        var memberCreate = await bob.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/channels", new { name = "bobs", visibility = "PUBLIC" });
        Assert.Equal(HttpStatusCode.Forbidden, memberCreate.StatusCode);

        var general = await (await alice.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/channels", new { name = "General", visibility = "PUBLIC" })).ReadJsonAsync();
        var secret = await (await alice.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/channels", new { name = "secret", visibility = "PRIVATE" })).ReadJsonAsync();
        var generalId = general.GetProperty("id").GetGuid();
        var secretId = secret.GetProperty("id").GetGuid();

        // Pavadinimas unikalus be raidžių dydžio skirtumo.
        var duplicate = await alice.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/channels", new { name = "general", visibility = "PRIVATE" });
        Assert.Equal("CHANNEL_NAME_TAKEN", (await duplicate.ReadErrorAsync()).Code);

        // Bob nemato privataus kanalo.
        var bobList = await (await bob.Client.GetAsync($"/api/v1/workspaces/{workspaceId}/channels")).ReadJsonAsync();
        var visible = bobList.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToList();
        Assert.Equal([generalId], visible);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.Client.GetAsync($"/api/v1/channels/{secretId}")).StatusCode);

        // Bob gali skaityti viešą, bet rašyti tik prisijungęs.
        var before = (await (await bob.Client.GetAsync($"/api/v1/channels/{generalId}")).ReadJsonAsync()).GetProperty("myAccess");
        Assert.False(before.GetProperty("canWrite").GetBoolean());
        var join = await bob.Client.PostJsonAsync($"/api/v1/channels/{generalId}/participants", new { userId = bob.Id });
        Assert.Equal(HttpStatusCode.Created, join.StatusCode);
        var joinAgain = await bob.Client.PostJsonAsync($"/api/v1/channels/{generalId}/participants", new { userId = bob.Id });
        Assert.Equal(HttpStatusCode.OK, joinAgain.StatusCode);

        // Archyvavimas: negrįžtamas, po jo pervadinti negalima, rašyti negalima.
        var unarchive = await alice.Client.PatchJsonAsync($"/api/v1/channels/{generalId}", new { archived = false });
        Assert.Equal("UNARCHIVE_NOT_SUPPORTED", (await unarchive.ReadErrorAsync()).Code);
        var archived = await (await alice.Client.PatchJsonAsync($"/api/v1/channels/{generalId}", new { archived = true })).ReadJsonAsync();
        Assert.True(archived.GetProperty("archived").GetBoolean());
        var rename = await alice.Client.PatchJsonAsync($"/api/v1/channels/{generalId}", new { name = "renamed" });
        Assert.Equal(HttpStatusCode.Forbidden, rename.StatusCode);
        Assert.Equal("CHANNEL_ARCHIVED", (await rename.ReadErrorAsync()).Code);
    }

    private async Task<List<(string Type, Guid UserId, string? Role, long Version)>> EventsAsync(Guid workspaceId, params string[] types)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkspaceDbContext>();
        var rows = await db.Set<OutboxMessage>().Where(o => o.WorkspaceId == workspaceId && types.Contains(o.EventType))
            .ToListAsync();
        // Tvarka neapibrėžta: vienos transakcijos įvykių OccurredAtUtc sutampa, o Guid v7 toje pačioje milisekundėje atsitiktinis.
        // Vieno vartotojo įvykiai rikiuojami pagal membershipVersion (garantuotai didėja), kiti lyginami nepriklausomai nuo tvarkos.
        return rows.Select(o =>
        {
            var payload = JsonDocument.Parse(o.Body).RootElement.GetProperty("payload");
            return (o.EventType, payload.GetProperty("userId").GetGuid(),
                payload.TryGetProperty("role", out var role) ? role.GetString() : null,
                payload.GetProperty("membershipVersion").GetInt64());
        }).ToList();
    }

    private static async Task<string?> RoleOfAsync(HttpClient client, Guid workspaceId, Guid userId)
    {
        var members = await (await client.GetAsync($"/api/v1/workspaces/{workspaceId}/members?limit=100")).ReadJsonAsync();
        return members.GetProperty("items").EnumerateArray()
            .Where(m => m.GetProperty("userId").GetGuid() == userId)
            .Select(m => m.GetProperty("role").GetString()).SingleOrDefault();
    }

    [Fact]
    public async Task Only_owner_changes_member_and_administrator_roles()
    {
        var alice = await UserAsync("Alice");
        var workspaceId = await CreateWorkspaceAsync(alice.Client);
        var bob = await AddMemberAsync(alice.Client, workspaceId, "Bob");
        var carol = await AddMemberAsync(alice.Client, workspaceId, "Carol");
        string Url(Guid userId) => $"/api/v1/workspaces/{workspaceId}/members/{userId}";

        var promote = await alice.Client.PatchJsonAsync(Url(bob.Id), new { role = "ADMINISTRATOR" });
        Assert.Equal(HttpStatusCode.OK, promote.StatusCode);
        var promoted = await promote.ReadJsonAsync();
        Assert.Equal(("ADMINISTRATOR", "Bob"), (promoted.GetProperty("role").GetString(), promoted.GetProperty("displayName").GetString()));

        // Administratorius kitų rolių nekeičia – nei kito nario, nei savo.
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.Client.PatchJsonAsync(Url(carol.Id), new { role = "ADMINISTRATOR" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.Client.PatchJsonAsync(Url(bob.Id), new { role = "MEMBER" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await carol.Client.PatchJsonAsync(Url(carol.Id), new { role = "ADMINISTRATOR" })).StatusCode);

        // OWNER rolė – tik per ownership-transfers.
        var toOwner = await alice.Client.PatchJsonAsync(Url(bob.Id), new { role = "OWNER" });
        Assert.Equal((HttpStatusCode)422, toOwner.StatusCode);
        Assert.Equal("USE_OWNERSHIP_TRANSFER", (await toOwner.ReadErrorAsync()).Code);
        var demoteOwner = await alice.Client.PatchJsonAsync(Url(alice.Id), new { role = "MEMBER" });
        Assert.Equal("USE_OWNERSHIP_TRANSFER", (await demoteOwner.ReadErrorAsync()).Code);

        Assert.Equal(HttpStatusCode.NotFound, (await alice.Client.PatchJsonAsync(Url(Guid.NewGuid()), new { role = "MEMBER" })).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await alice.Client.PatchJsonAsync(Url(bob.Id), new { })).StatusCode);

        // Ta pati rolė – 200 be naujo įvykio; grąžinimas į MEMBER – naujas įvykis su didesne versija.
        Assert.Equal(HttpStatusCode.OK, (await alice.Client.PatchJsonAsync(Url(bob.Id), new { role = "ADMINISTRATOR" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.Client.PatchJsonAsync(Url(bob.Id), new { role = "MEMBER" })).StatusCode);
        Assert.Equal("MEMBER", await RoleOfAsync(alice.Client, workspaceId, bob.Id));

        var events = await EventsAsync(workspaceId, EventTypes.WorkspaceMemberAdded, EventTypes.WorkspaceRoleChanged);
        var bobs = events.Where(e => e.UserId == bob.Id).OrderBy(e => e.Version).ToList();
        Assert.Equal([EventTypes.WorkspaceMemberAdded, EventTypes.WorkspaceRoleChanged, EventTypes.WorkspaceRoleChanged], bobs.Select(e => e.Type));
        Assert.Equal(["MEMBER", "ADMINISTRATOR", "MEMBER"], bobs.Select(e => e.Role));
        Assert.Equal([1L, 2L, 3L], bobs.Select(e => e.Version));
    }

    [Fact]
    public async Task Removal_and_leaving_follow_role_rules()
    {
        var alice = await UserAsync("Alice");
        var workspaceId = await CreateWorkspaceAsync(alice.Client);
        var admin = await AddMemberAsync(alice.Client, workspaceId, "Admin");
        var admin2 = await AddMemberAsync(alice.Client, workspaceId, "Admin2");
        var member = await AddMemberAsync(alice.Client, workspaceId, "Member");
        var member2 = await AddMemberAsync(alice.Client, workspaceId, "Member2");
        var leaver = await AddMemberAsync(alice.Client, workspaceId, "Leaver");
        string Url(Guid userId) => $"/api/v1/workspaces/{workspaceId}/members/{userId}";
        await alice.Client.PatchJsonAsync(Url(admin.Id), new { role = "ADMINISTRATOR" });
        await alice.Client.PatchJsonAsync(Url(admin2.Id), new { role = "ADMINISTRATOR" });

        // MEMBER kitų nešalina; ADMINISTRATOR nešalina kito ADMINISTRATOR ir OWNER.
        Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.DeleteAsync(Url(member2.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Client.DeleteAsync(Url(admin2.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.Client.DeleteAsync(Url(alice.Id))).StatusCode);

        // OWNER išeiti negali.
        var ownerLeaves = await alice.Client.DeleteAsync(Url(alice.Id));
        Assert.Equal(HttpStatusCode.Conflict, ownerLeaves.StatusCode);
        Assert.Equal("OWNER_MUST_TRANSFER", (await ownerLeaves.ReadErrorAsync()).Code);

        // Leidžiami atvejai.
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Client.DeleteAsync(Url(member.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await alice.Client.DeleteAsync(Url(admin2.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await leaver.Client.DeleteAsync(Url(leaver.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.Client.DeleteAsync(Url(member.Id))).StatusCode);

        // Pašalintas narys netenka prieigos.
        Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.GetAsync($"/api/v1/workspaces/{workspaceId}")).StatusCode);
        var removed = (await EventsAsync(workspaceId, EventTypes.WorkspaceMemberRemoved)).Select(e => (e.UserId, e.Role)).ToList();
        Assert.Equal(new[] { member.Id, admin2.Id, leaver.Id }.Order(), removed.Select(r => r.UserId).Order());
        Assert.All(removed, r => Assert.Null(r.Role));

        var workspace = await (await alice.Client.GetAsync($"/api/v1/workspaces/{workspaceId}")).ReadJsonAsync();
        Assert.Equal(3, workspace.GetProperty("memberCount").GetInt32());
    }

    [Fact]
    public async Task Removed_member_loses_channels_and_rejoins_with_higher_version()
    {
        var alice = await UserAsync("Alice");
        var workspaceId = await CreateWorkspaceAsync(alice.Client);
        var bob = await AddMemberAsync(alice.Client, workspaceId, "Bob");
        var secret = await (await alice.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/channels", new { name = "secret", visibility = "PRIVATE" })).ReadJsonAsync();
        var secretId = secret.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await alice.Client.PostJsonAsync($"/api/v1/channels/{secretId}/participants", new { userId = bob.Id })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await alice.Client.DeleteAsync($"/api/v1/workspaces/{workspaceId}/members/{bob.Id}")).StatusCode);

        // Kanalų dalyvavimas ištrintas; atskirų channel.participant-removed nesiunčiame (Messaging remiasi member-removed).
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkspaceDbContext>();
            Assert.False(await db.ChannelParticipants.AnyAsync(p => p.UserId == bob.Id));
            Assert.False(await db.Set<OutboxMessage>().AnyAsync(o => o.EventType == EventTypes.ChannelParticipantRemoved && o.WorkspaceId == workspaceId));
        }

        // Grįžus per naują kvietimą – privataus kanalo nemato, o narystės versija didesnė už pašalinimo.
        var invitation = await (await alice.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/invitations",
            new { email = await EmailOfAsync(bob.Id) })).ReadJsonAsync();
        var rejoin = await bob.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/members",
            new { invitationToken = invitation.GetProperty("link").GetString()!.Split('/').Last() });
        Assert.Equal(HttpStatusCode.Created, rejoin.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.Client.GetAsync($"/api/v1/channels/{secretId}")).StatusCode);

        var bobs = (await EventsAsync(workspaceId, EventTypes.WorkspaceMemberAdded, EventTypes.WorkspaceMemberRemoved))
            .Where(e => e.UserId == bob.Id).OrderBy(e => e.Version).Select(e => (e.Type, e.Version)).ToList();
        Assert.Equal([(EventTypes.WorkspaceMemberAdded, 1L), (EventTypes.WorkspaceMemberRemoved, 2L), (EventTypes.WorkspaceMemberAdded, 3L)], bobs);
    }

    private async Task<string> EmailOfAsync(Guid userId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<WorkspaceDbContext>().UserProfiles
            .Where(p => p.UserId == userId).Select(p => p.Email).SingleAsync();
    }

    [Fact]
    public async Task Ownership_transfer_is_atomic_and_keeps_exactly_one_owner()
    {
        var alice = await UserAsync("Alice");
        var outsider = await UserAsync("Outsider");
        var workspaceId = await CreateWorkspaceAsync(alice.Client);
        var bob = await AddMemberAsync(alice.Client, workspaceId, "Bob");
        var carol = await AddMemberAsync(alice.Client, workspaceId, "Carol");
        var url = $"/api/v1/workspaces/{workspaceId}/ownership-transfers";

        Assert.Equal(HttpStatusCode.Forbidden, (await bob.Client.PostJsonAsync(url, new { newOwnerUserId = carol.Id })).StatusCode);
        var notMember = await alice.Client.PostJsonAsync(url, new { newOwnerUserId = outsider.Id });
        Assert.Equal((HttpStatusCode)422, notMember.StatusCode);
        Assert.Equal("NOT_A_MEMBER", (await notMember.ReadErrorAsync()).Code);
        Assert.Equal((HttpStatusCode)422, (await alice.Client.PostJsonAsync(url, new { newOwnerUserId = alice.Id })).StatusCode);

        // Du perdavimai vienu metu – vienas laimi, antrasis jau nebe OWNER → 403.
        var results = await Task.WhenAll(
            alice.Client.PostJsonAsync(url, new { newOwnerUserId = bob.Id }),
            alice.Client.PostJsonAsync(url, new { newOwnerUserId = carol.Id }));
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Forbidden], results.Select(r => r.StatusCode).Order());
        var winner = results.Single(r => r.StatusCode == HttpStatusCode.Created);
        var body = await winner.ReadJsonAsync();
        var newOwnerId = body.GetProperty("ownerUserId").GetGuid();
        Assert.Equal("ADMINISTRATOR", body.GetProperty("myRole").GetString());
        Assert.Contains(newOwnerId, new[] { bob.Id, carol.Id });

        var members = await (await alice.Client.GetAsync($"/api/v1/workspaces/{workspaceId}/members?limit=100")).ReadJsonAsync();
        var owners = members.GetProperty("items").EnumerateArray().Where(m => m.GetProperty("role").GetString() == "OWNER")
            .Select(m => m.GetProperty("userId").GetGuid()).ToList();
        Assert.Equal([newOwnerId], owners);
        Assert.Equal("ADMINISTRATOR", await RoleOfAsync(alice.Client, workspaceId, alice.Id));

        // Buvęs OWNER dabar gali išeiti; naujas – ne.
        Assert.Equal(HttpStatusCode.NoContent, (await alice.Client.DeleteAsync($"/api/v1/workspaces/{workspaceId}/members/{alice.Id}")).StatusCode);
        var newOwnerClient = newOwnerId == bob.Id ? bob.Client : carol.Client;
        Assert.Equal(HttpStatusCode.Conflict, (await newOwnerClient.DeleteAsync($"/api/v1/workspaces/{workspaceId}/members/{newOwnerId}")).StatusCode);

        var roleEvents = (await EventsAsync(workspaceId, EventTypes.WorkspaceRoleChanged)).Select(e => (e.UserId, e.Role)).OrderBy(e => e.Role).ToList();
        Assert.Equal([(alice.Id, "ADMINISTRATOR"), (newOwnerId, "OWNER")], roleEvents);
    }

    [Fact]
    public async Task Internal_access_answers_for_other_services_and_fails_closed()
    {
        var alice = await UserAsync("Alice");
        var workspaceId = await CreateWorkspaceAsync(alice.Client);
        var bob = await AddMemberAsync(alice.Client, workspaceId, "Bob");
        var secret = await (await alice.Client.PostJsonAsync($"/api/v1/workspaces/{workspaceId}/channels", new { name = "secret", visibility = "PRIVATE" })).ReadJsonAsync();
        var secretId = secret.GetProperty("id").GetGuid();
        var internalClient = _factory.CreateInternalClient();

        async Task<JsonElement> Check(Guid userId, string action, Guid? channelId = null) =>
            await (await internalClient.GetAsync(
                $"/internal/v1/access?userId={userId}&workspaceId={workspaceId}&action={action}" +
                (channelId is null ? "" : $"&channelId={channelId}"))).ReadJsonAsync();

        var aliceWrite = await Check(alice.Id, "channel.write", secretId);
        Assert.True(aliceWrite.GetProperty("allowed").GetBoolean());
        Assert.Equal("OWNER", aliceWrite.GetProperty("workspaceRole").GetString());
        Assert.False(aliceWrite.GetProperty("channelArchived").GetBoolean());

        Assert.False((await Check(bob.Id, "channel.read", secretId)).GetProperty("allowed").GetBoolean());
        Assert.True((await Check(bob.Id, "workspace.read")).GetProperty("allowed").GetBoolean());
        Assert.False((await Check(Guid.NewGuid(), "workspace.read")).GetProperty("allowed").GetBoolean());
        Assert.False((await Check(alice.Id, "channel.read", Guid.NewGuid())).GetProperty("allowed").GetBoolean());

        var ids = await (await internalClient.GetAsync($"/internal/v1/workspaces/{workspaceId}/users/{bob.Id}/channel-ids")).ReadJsonAsync();
        Assert.Empty(ids.GetProperty("channelIds").EnumerateArray());

        // Be X-Internal-Token – 401.
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _factory.CreateClient().GetAsync($"/internal/v1/access?userId={alice.Id}&workspaceId={workspaceId}&action=workspace.read")).StatusCode);
    }
}
