namespace Synq.Auth.Data.Entities;

/// <summary>
/// Narysčių projekcija iš workspace.member-* įvykių (P-05). Reikalinga tik GET /users/{userId}:
/// profilį galima matyti tik vartotojo, su kuriuo turi bendrą workspace.
/// Eilutė netrinama pašalinus narį (<see cref="IsMember"/> = false) – taip išsaugomas membershipVersion
/// ir pavėlavęs senesnis įvykis nebegali „atgaivinti“ narystės.
/// </summary>
public sealed class WorkspaceMembershipProjection
{
    public Guid WorkspaceId { get; set; }
    public Guid UserId { get; set; }
    public bool IsMember { get; set; }
    public long MembershipVersion { get; set; }
}
