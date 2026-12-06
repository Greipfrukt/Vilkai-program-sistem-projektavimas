import Foundation

public enum ConversationType: String, Codable, Sendable, CaseIterable {
    case channel = "CHANNEL"
    case direct = "DIRECT"
    case group = "GROUP"
}

/// yaml `Conversation`.
public struct Conversation: Codable, Sendable, Equatable, Hashable, Identifiable {
    public let id: UUID
    public let workspaceId: UUID
    public let type: ConversationType
    /// Kanalo pavadinimas arba kitų dalyvių vardai per ", " (DIRECT/GROUP).
    public let name: String
    public let channelId: UUID?
    public let participants: [UserRef]?
    public let latestSeq: Int64
    public let lastReadSeq: Int64
    public let unreadCount: Int
    public let mentionCount: Int
    public let lastMessageAtUtc: Date?
    public let archived: Bool?
    public let createdAtUtc: Date
}

/// 1 kitas dalyvis → DIRECT (esamas grąžinamas su 200), 2–19 → GROUP. Pats kūrėjas pridedamas automatiškai.
public struct CreateConversationRequest: Codable, Sendable, Equatable {
    public var participantUserIds: [UUID]

    public init(participantUserIds: [UUID]) {
        self.participantUserIds = participantUserIds
    }
}

public enum MessageKind: String, Codable, Sendable, CaseIterable {
    case user = "USER"
    case documentCard = "DOCUMENT_CARD"
    case system = "SYSTEM"
}

public enum DeletedBy: String, Codable, Sendable, CaseIterable {
    case author = "AUTHOR"
    case moderator = "MODERATOR"
}

/// yaml `ReactionSummary`.
public struct ReactionSummary: Codable, Sendable, Equatable, Hashable {
    public let emoji: String
    public let count: Int
    public let reactedByMe: Bool
}

/// yaml `Attachment`. Failų nedarome – masyvas visada tuščias, bet laukas kontrakte privalomas.
public struct Attachment: Codable, Sendable, Equatable, Hashable {
    public let fileId: UUID
    public let name: String
    public let mimeType: String
    public let sizeBytes: Int
}

/// yaml `Message`. Vienintelis tvarkos raktas – `seq`.
public struct Message: Codable, Sendable, Equatable, Hashable, Identifiable {
    public let id: UUID
    public let conversationId: UUID
    public let seq: Int64
    public let clientRequestId: UUID?
    public let kind: MessageKind
    public let sender: UserRef
    /// null, kai žinutė ištrinta.
    public let text: String?
    public let mentionedUserIds: [UUID]?
    public let attachments: [Attachment]
    public let parentMessageId: UUID?
    public let replyCount: Int
    public let lastReplyAtUtc: Date?
    public let reactions: [ReactionSummary]
    public let documentId: UUID?
    public let createdAtUtc: Date
    public let editVersion: Int
    public let editedAtUtc: Date?
    public let deleted: Bool
    public let deletedBy: DeletedBy?
}

/// yaml `MessageSlice` – didėjančia seq tvarka.
public struct MessageSlice: Codable, Sendable, Equatable {
    public let items: [Message]
    public let hasMore: Bool
}

/// Istorijos užklausa: be parametrų – naujausias puslapis; beforeSeq – senesni; afterSeq – pasivijimas.
public enum HistoryPosition: Sendable, Equatable {
    case latest
    case before(seq: Int64)
    case after(seq: Int64)
}

public enum ThreadFilter: String, Sendable {
    case top
    case all
}

/// Siuntimas. clientRequestId sugeneruokite vieną kartą ir naudokite tą patį kiekvienam pakartojimui.
public struct SendMessageRequest: Codable, Sendable, Equatable {
    public var clientRequestId: UUID
    public var text: String
    public var parentMessageId: UUID?

    public init(clientRequestId: UUID = UUID(), text: String, parentMessageId: UUID? = nil) {
        self.clientRequestId = clientRequestId
        self.text = text
        self.parentMessageId = parentMessageId
    }
}

/// Redagavimas su versijos patikra (kitaip 409 EDIT_CONFLICT).
public struct EditMessageRequest: Codable, Sendable, Equatable {
    public var text: String
    public var expectedEditVersion: Int

    public init(text: String, expectedEditVersion: Int) {
        self.text = text
        self.expectedEditVersion = expectedEditVersion
    }
}

/// yaml `ReadState`.
public struct ReadState: Codable, Sendable, Equatable {
    public let conversationId: UUID
    public let lastReadSeq: Int64
    public let latestSeq: Int64
    public let unreadCount: Int
}

struct ReadCursorRequest: Codable, Sendable, Equatable {
    var lastReadSeq: Int64
}

public enum PresenceStatus: String, Codable, Sendable, CaseIterable {
    case online = "ONLINE"
    case offline = "OFFLINE"
}

/// yaml `Presence`.
public struct Presence: Codable, Sendable, Equatable, Hashable {
    public let userId: UUID
    public let status: PresenceStatus
    public let lastSeenAtUtc: Date?
}

struct PresenceList: Codable, Sendable, Equatable {
    let items: [Presence]
}
