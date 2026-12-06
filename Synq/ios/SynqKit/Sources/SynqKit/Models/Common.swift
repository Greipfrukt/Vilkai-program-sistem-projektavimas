import Foundation

/// Puslapis (yaml `PageMeta` + `items`).
public struct Page<Item: Codable & Sendable & Equatable>: Codable, Sendable, Equatable {
    public let items: [Item]
    public let total: Int
    public let offset: Int
    public let limit: Int
}

/// Puslapiavimas užklausai: offset ≥ 0, limit 1–100 (numatyta 50).
public struct PageRequest: Sendable, Equatable {
    public var offset: Int
    public var limit: Int

    public init(offset: Int = 0, limit: Int = 50) {
        self.offset = offset
        self.limit = limit
    }

    var queryItems: [URLQueryItem] {
        [URLQueryItem(name: "offset", value: String(offset)), URLQueryItem(name: "limit", value: String(limit))]
    }
}

/// yaml `UserRef`.
public struct UserRef: Codable, Sendable, Equatable, Hashable {
    public let userId: UUID
    public let displayName: String
}

/// Atsakymas be kūno (204) arba kūnas, kurio nereikia.
public struct EmptyResponse: Codable, Sendable, Equatable {
    public init() {}
}
