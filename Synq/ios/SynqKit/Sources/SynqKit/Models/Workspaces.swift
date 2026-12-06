import Foundation

public enum WorkspaceRole: String, Codable, Sendable, CaseIterable {
    case owner = "OWNER"
    case administrator = "ADMINISTRATOR"
    case member = "MEMBER"

    /// OWNER ir ADMINISTRATOR – kviečia, šalina narius, valdo kanalus.
    public var isManager: Bool { self != .member }
}

/// yaml `Workspace`.
public struct Workspace: Codable, Sendable, Equatable, Hashable, Identifiable {
    public let id: UUID
    public let name: String
    public let ownerUserId: UUID
    public let myRole: WorkspaceRole
    public let memberCount: Int
    public let createdAtUtc: Date
}

public struct CreateWorkspaceRequest: Codable, Sendable, Equatable {
    public var name: String

    public init(name: String) {
        self.name = name
    }
}

/// yaml `Member`. email grąžinamas tik OWNER/ADMINISTRATOR.
public struct Member: Codable, Sendable, Equatable, Hashable, Identifiable {
    public let userId: UUID
    public let displayName: String
    public let avatarUrl: String?
    public let email: String?
    public let role: WorkspaceRole
    public let joinedAtUtc: Date

    public var id: UUID { userId }
}

/// yaml `JoinWorkspaceRequest` – lygiai vienas laukas.
public struct JoinWorkspaceRequest: Codable, Sendable, Equatable {
    public var invitationToken: String?
    public var invitationId: UUID?

    public static func token(_ token: String) -> Self { .init(invitationToken: token, invitationId: nil) }
    public static func id(_ id: UUID) -> Self { .init(invitationToken: nil, invitationId: id) }
}

/// yaml `ChangeRoleRequest`. OWNER → 422 USE_OWNERSHIP_TRANSFER (naudoti transferOwnership).
public struct ChangeRoleRequest: Codable, Sendable, Equatable {
    public var role: WorkspaceRole

    public init(role: WorkspaceRole) {
        self.role = role
    }
}

public struct TransferOwnershipRequest: Codable, Sendable, Equatable {
    public var newOwnerUserId: UUID

    public init(newOwnerUserId: UUID) {
        self.newOwnerUserId = newOwnerUserId
    }
}

public enum InvitationStatus: String, Codable, Sendable, CaseIterable {
    case pending = "PENDING"
    case used = "USED"
    case expired = "EXPIRED"
    case revoked = "REVOKED"
}

/// yaml `Invitation`.
public struct Invitation: Codable, Sendable, Equatable, Hashable, Identifiable {
    public let id: UUID
    public let workspaceId: UUID
    public let workspaceName: String
    public let email: String
    public let invitedBy: UserRef
    public let status: InvitationStatus
    public let createdAtUtc: Date
    public let expiresAtUtc: Date
}

/// yaml `CreatedInvitation` = Invitation + link (rodomas tik šiame atsakyme).
public struct CreatedInvitation: Codable, Sendable, Equatable {
    public let id: UUID
    public let workspaceId: UUID
    public let workspaceName: String
    public let email: String
    public let invitedBy: UserRef
    public let status: InvitationStatus
    public let createdAtUtc: Date
    public let expiresAtUtc: Date
    public let link: String

    /// Tokenas – paskutinė nuorodos dalis (`https://<host>/invite/{token}`).
    public var token: String { String(link.split(separator: "/").last ?? "") }
}

public struct CreateInvitationRequest: Codable, Sendable, Equatable {
    public var email: String

    public init(email: String) {
        self.email = email
    }
}

/// yaml `InvitationPreview` – matoma be prisijungimo.
public struct InvitationPreview: Codable, Sendable, Equatable {
    public let workspaceId: UUID
    public let workspaceName: String
    public let inviterDisplayName: String
    public let maskedEmail: String
    public let status: InvitationStatus
    public let expiresAtUtc: Date
}
