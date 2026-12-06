import Foundation

public struct RegisterRequest: Codable, Sendable, Equatable {
    public var email: String
    public var displayName: String
    public var password: String

    public init(email: String, displayName: String, password: String) {
        self.email = email
        self.displayName = displayName
        self.password = password
    }
}

public struct SignInRequest: Codable, Sendable, Equatable {
    public var email: String
    public var password: String

    public init(email: String, password: String) {
        self.email = email
        self.password = password
    }
}

/// yaml `PublicUser`. avatarUrl visada null (profilio nuotraukų nedarome).
public struct PublicUser: Codable, Sendable, Equatable, Hashable {
    public let id: UUID
    public let displayName: String
    public let avatarUrl: String?
}

/// yaml `OwnUser` = PublicUser + email, createdAtUtc.
public struct OwnUser: Codable, Sendable, Equatable, Hashable {
    public let id: UUID
    public let displayName: String
    public let avatarUrl: String?
    public let email: String
    public let createdAtUtc: Date
}

/// yaml `SessionInfo`. Pats tokenas – HttpOnly cookie `synq_session`, jį tvarko URLSession.
public struct SessionInfo: Codable, Sendable, Equatable {
    public let sessionId: UUID
    public let expiresAtUtc: Date
    public let user: OwnUser
}

public struct UpdateProfileRequest: Codable, Sendable, Equatable {
    public var displayName: String

    public init(displayName: String) {
        self.displayName = displayName
    }
}
