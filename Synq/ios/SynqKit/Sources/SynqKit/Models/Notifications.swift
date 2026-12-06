import Foundation

public enum NotificationType: String, Codable, Sendable, CaseIterable {
    case directMessage = "DIRECT_MESSAGE"
    case mention = "MENTION"
}

/// yaml `Notification`.
public struct SynqNotification: Codable, Sendable, Equatable, Hashable, Identifiable {
    public let id: UUID
    public let type: NotificationType
    public let workspaceId: UUID
    public let conversationId: UUID
    public let messageId: UUID
    public let actor: UserRef
    public let preview: String
    public let read: Bool
    public let createdAtUtc: Date
}

/// yaml `NotificationPage` = puslapis + unreadTotal.
public struct NotificationPage: Codable, Sendable, Equatable {
    public let items: [SynqNotification]
    public let total: Int
    public let offset: Int
    public let limit: Int
    public let unreadTotal: Int
}

struct MarkNotificationRead: Codable, Sendable, Equatable {
    var read = true
}

struct MarkAllNotificationsRead: Codable, Sendable, Equatable {
    var read = true
    var workspaceId: UUID
}

struct UpdatedCount: Codable, Sendable, Equatable {
    let updated: Int
}

/// yaml `SearchHit`.
public struct SearchHit: Codable, Sendable, Equatable, Hashable {
    public struct Highlight: Codable, Sendable, Equatable, Hashable {
        public let start: Int
        public let length: Int
    }

    public let messageId: UUID
    public let conversationId: UUID
    public let conversationName: String
    public let conversationType: ConversationType
    public let seq: Int64
    public let sender: UserRef
    public let snippet: String
    public let highlights: [Highlight]
    public let createdAtUtc: Date
}

public struct SearchQuery: Sendable, Equatable {
    public enum Sort: String, Sendable {
        case relevance
        case newest = "-createdAtUtc"
    }

    /// 2–200 simbolių.
    public var q: String
    public var conversationId: UUID?
    public var senderId: UUID?
    public var fromUtc: Date?
    public var toUtc: Date?
    public var sort: Sort

    public init(q: String, conversationId: UUID? = nil, senderId: UUID? = nil, fromUtc: Date? = nil, toUtc: Date? = nil, sort: Sort = .relevance) {
        self.q = q
        self.conversationId = conversationId
        self.senderId = senderId
        self.fromUtc = fromUtc
        self.toUtc = toUtc
        self.sort = sort
    }
}
