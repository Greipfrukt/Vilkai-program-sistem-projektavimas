import Foundation

public enum ChannelVisibility: String, Codable, Sendable, CaseIterable {
    case `public` = "PUBLIC"
    case `private` = "PRIVATE"
}

/// yaml `ChannelAccess`. canManage – tik workspace OWNER/ADMINISTRATOR.
public struct ChannelAccess: Codable, Sendable, Equatable, Hashable {
    public let isParticipant: Bool
    public let canRead: Bool
    public let canWrite: Bool
    public let canManage: Bool
}

/// yaml `Channel`.
public struct Channel: Codable, Sendable, Equatable, Hashable, Identifiable {
    public let id: UUID
    public let workspaceId: UUID
    public let name: String
    public let visibility: ChannelVisibility
    public let archived: Bool
    public let archivedAtUtc: Date?
    public let participantCount: Int
    public let createdAtUtc: Date
    public let myAccess: ChannelAccess
}

public struct CreateChannelRequest: Codable, Sendable, Equatable {
    public var name: String
    public var visibility: ChannelVisibility

    public init(name: String, visibility: ChannelVisibility) {
        self.name = name
        self.visibility = visibility
    }
}

/// yaml `UpdateChannelRequest`: bent vienas laukas; archived priimamas tik true (negrįžtama).
public struct UpdateChannelRequest: Codable, Sendable, Equatable {
    public var name: String?
    public var archived: Bool?

    public static func rename(_ name: String) -> Self { .init(name: name, archived: nil) }
    public static let archive = Self(name: nil, archived: true)
}

/// yaml `Participant`.
public struct Participant: Codable, Sendable, Equatable, Hashable, Identifiable {
    public let userId: UUID
    public let displayName: String
    public let avatarUrl: String?
    public let joinedAtUtc: Date

    public var id: UUID { userId }
}

public struct AddParticipantRequest: Codable, Sendable, Equatable {
    public var userId: UUID

    public init(userId: UUID) {
        self.userId = userId
    }
}

/// Kanalų sąrašo filtrai (GET /workspaces/{id}/channels).
public struct ChannelFilter: Sendable, Equatable {
    public var visibility: ChannelVisibility?
    public var archived: Bool?
    public var joined: Bool?
    public var q: String?
    public var sort: String?

    public init(visibility: ChannelVisibility? = nil, archived: Bool? = nil, joined: Bool? = nil, q: String? = nil, sort: String? = nil) {
        self.visibility = visibility
        self.archived = archived
        self.joined = joined
        self.q = q
        self.sort = sort
    }
}
