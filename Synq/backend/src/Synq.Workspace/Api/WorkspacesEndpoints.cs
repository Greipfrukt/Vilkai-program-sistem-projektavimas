using Microsoft.EntityFrameworkCore;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Events;
using Synq.Common.Events.Outbox;
using Synq.Common.Events.Payloads;
using Synq.Common.Http;
using Synq.Common.Time;
using Synq.Workspace.Data;
using Synq.Workspace.Data.Entities;

namespace Synq.Workspace.Api;

/// <summary>POST/GET /workspaces, GET /workspaces/{id} (P-06, FR-004, FR-008).</summary>
public static class WorkspacesEndpoints
{
    // Projekcija su init savybėmis (ne konstruktoriumi) – kad EF galėtų rūšiuoti pagal jos laukus SQL'e.
    private sealed class WorkspaceRow
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = "";
        public Guid OwnerUserId { get; init; }
        public WorkspaceRole MyRole { get; init; }
        public int MemberCount { get; init; }
        public DateTime CreatedAtUtc { get; init; }
    }

    private static readonly SortMap<WorkspaceRow> Sorts = new SortMap<WorkspaceRow>(w => w.Id)
        .Add("name", w => w.Name)
        .Add("createdAtUtc", w => w.CreatedAtUtc);

    public static void MapWorkspacesEndpoints(this IEndpointRouteBuilder app)
    {
        var workspaces = app.MapGroup("/api/v1/workspaces");
        workspaces.MapPost("", Create);
        workspaces.MapGet("", ListMine);
        workspaces.MapGet("/{workspaceId:guid}", Get);
    }

    /// <summary>Kūrėjas tampa OWNER. Workspace, narystė ir workspace.member-added – vienoje transakcijoje.</summary>
    private static async Task<IResult> Create(
        CreateWorkspaceRequest request, WorkspaceDbContext db, OutboxWriter outbox, TimeProvider time,
        HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var v = new Validator();
        var name = v.Text("name", request.Name, min: 2, max: 64);
        v.ThrowIfInvalid();

        var now = time.UtcNowMs();
        var workspace = new WorkspaceEntity { Id = Guid.CreateVersion7(), Name = name, OwnerUserId = me, CreatedAtUtc = now };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Workspaces.Add(workspace);
        db.Memberships.Add(new Membership { WorkspaceId = workspace.Id, UserId = me, Role = WorkspaceRole.Owner, JoinedAtUtc = now });
        var version = await db.NextMembershipVersionAsync(workspace.Id, me, ct);
        outbox.Enqueue(db, EventTypes.WorkspaceMemberAdded, workspace.Id, workspace.Id,
            new MembershipChanged(me, WorkspaceRole.Owner, version));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var dto = new WorkspaceDto(workspace.Id, workspace.Name, me, WorkspaceRole.Owner, 1, now);
        return Results.Created($"/api/v1/workspaces/{workspace.Id}", dto);
    }

    private static async Task<IResult> ListMine(
        WorkspaceDbContext db, HttpContext http, int? offset, int? limit, string? sort, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var page = PageRequest.From(offset, limit);

        var query = db.Memberships.AsNoTracking()
            .Where(m => m.UserId == me)
            .Select(m => new WorkspaceRow
            {
                Id = m.Workspace.Id,
                Name = m.Workspace.Name,
                OwnerUserId = m.Workspace.OwnerUserId,
                MyRole = m.Role,
                MemberCount = m.Workspace.Members.Count,
                CreatedAtUtc = m.Workspace.CreatedAtUtc,
            });

        var result = await Sorts.Apply(query, sort, defaultSort: "name").ToPageAsync(page, ct);
        return Results.Ok(result.Map(ToDto));
    }

    private static async Task<IResult> Get(Guid workspaceId, WorkspaceDbContext db, HttpContext http, CancellationToken ct)
    {
        var me = http.RequireUserId();
        var membership = await db.RequireMemberAsync(workspaceId, me, ct);
        var row = await db.Workspaces.AsNoTracking()
            .Where(w => w.Id == workspaceId)
            .Select(w => new { w.Id, w.Name, w.OwnerUserId, MemberCount = w.Members.Count, w.CreatedAtUtc })
            .FirstAsync(ct);
        return Results.Ok(new WorkspaceDto(row.Id, row.Name, row.OwnerUserId, membership.Role, row.MemberCount, row.CreatedAtUtc));
    }

    private static WorkspaceDto ToDto(WorkspaceRow r) => new(r.Id, r.Name, r.OwnerUserId, r.MyRole, r.MemberCount, r.CreatedAtUtc);
}
