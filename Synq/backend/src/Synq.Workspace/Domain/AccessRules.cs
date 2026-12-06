using Synq.Common.Contracts;

namespace Synq.Workspace.Domain;

/// <summary>Kanalo prieiga konkrečiam vartotojui – yaml <c>ChannelAccess</c>.</summary>
public sealed record ChannelAccess(bool IsParticipant, bool CanRead, bool CanWrite, bool CanManage)
{
    public static readonly ChannelAccess None = new(false, false, false, false);
}

/// <summary>
/// <b>Vienintelė vieta teisių taisyklėms</b> (README „Taisyklės“). REST endpoint'ai ir /internal/v1/access
/// naudoja tas pačias funkcijas, todėl Workspace ir kiti servisai niekada nesprendžia skirtingai.
/// Funkcijos grynos (be DB) – lengva testuoti visą teisių matricą (P-10).
/// <code>
///                         OWNER  ADMIN  MEMBER  ne narys
/// workspace.read            ✓      ✓      ✓        ✗
/// manage-members            ✓      ✓      ✗        ✗   (kvietimai, MEMBER šalinimas)
/// manage-administrators     ✓      ✗      ✗        ✗
/// transfer-ownership        ✓      ✗      ✗        ✗
/// šalinti MEMBER            ✓      ✓      ✗        ✗   (išeiti pats gali bet kas, išskyrus OWNER)
/// šalinti ADMINISTRATOR     ✓      ✗      ✗        ✗
/// channel.manage            ✓      ✓      ✗        ✗   (kurti, pervadinti, archyvuoti, privatūs dalyviai)
/// channel.read  PUBLIC      ✓      ✓      ✓        ✗
/// channel.read  PRIVATE     ✓      ✓    dalyvis    ✗
/// channel.write             dalyvis ir neužarchyvuotas
/// message.moderate          ✓      ✓      ✗        ✗   (kai kanalą gali skaityti)
/// </code>
/// </summary>
public static class AccessRules
{
    public const string WorkspaceRead = "workspace.read";
    public const string WorkspaceManageMembers = "workspace.manage-members";
    public const string WorkspaceManageAdministrators = "workspace.manage-administrators";
    public const string WorkspaceTransferOwnership = "workspace.transfer-ownership";
    public const string ChannelRead = "channel.read";
    public const string ChannelWrite = "channel.write";
    public const string ChannelManage = "channel.manage";
    public const string MessageModerate = "message.moderate";

    public static readonly IReadOnlySet<string> ChannelActions =
        new HashSet<string> { ChannelRead, ChannelWrite, ChannelManage, MessageModerate };

    public static readonly IReadOnlySet<string> AllActions = new HashSet<string>(ChannelActions)
    {
        WorkspaceRead, WorkspaceManageMembers, WorkspaceManageAdministrators, WorkspaceTransferOwnership,
    };

    public static bool CanManageMembers(WorkspaceRole? role) => role?.IsManager() == true;

    public static bool CanManageChannels(WorkspaceRole? role) => role?.IsManager() == true;

    public static bool IsOwner(WorkspaceRole? role) => role == WorkspaceRole.Owner;

    /// <summary>
    /// Ar <paramref name="actor"/> gali pašalinti kitą narį su role <paramref name="target"/> (FR-007).
    /// OWNER šalinamas niekada – jis gali tik perduoti nuosavybę.
    /// </summary>
    public static bool CanRemoveMember(WorkspaceRole actor, WorkspaceRole target) => (actor, target) switch
    {
        (_, WorkspaceRole.Owner) => false,
        (WorkspaceRole.Owner, _) => true,
        (WorkspaceRole.Administrator, WorkspaceRole.Member) => true,
        _ => false,
    };

    /// <summary>
    /// Viešą kanalą skaityti gali bet kuris narys (net neprisijungęs prie jo) – kad galėtų jį peržiūrėti kataloge.
    /// Rašyti – tik dalyvis: į viešą kanalą pirmiausia reikia prisijungti (POST participants).
    /// OWNER/ADMIN privatų kanalą mato ir valdo nebūdami dalyviais, bet rašyti gali tik prisidėję.
    /// </summary>
    public static ChannelAccess ForChannel(WorkspaceRole? role, ChannelVisibility visibility, bool archived, bool isParticipant)
    {
        if (role is null)
            return ChannelAccess.None;

        var canManage = role.Value.IsManager();
        var canRead = visibility == ChannelVisibility.Public || isParticipant || canManage;
        var canWrite = canRead && isParticipant && !archived;
        return new ChannelAccess(isParticipant, canRead, canWrite, canManage);
    }

    /// <summary>
    /// /internal/v1/access sprendimas. <paramref name="channel"/> = null, kai kanalas nenurodytas arba nerastas.
    /// Nežinomas veiksmas ar trūkstami duomenys → false (fail closed).
    /// </summary>
    public static bool IsAllowed(string action, WorkspaceRole? role, ChannelAccess? channel) => action switch
    {
        WorkspaceRead => role is not null,
        WorkspaceManageMembers => CanManageMembers(role),
        WorkspaceManageAdministrators or WorkspaceTransferOwnership => IsOwner(role),
        ChannelRead => channel?.CanRead == true,
        ChannelWrite => channel?.CanWrite == true,
        ChannelManage => channel is not null && channel.CanManage,
        MessageModerate => channel is not null && channel.CanManage && channel.CanRead,
        _ => false,
    };
}
