import Foundation

/// yaml `FieldError` (tik 422 VALIDATION_FAILED).
public struct FieldError: Codable, Sendable, Equatable {
    public let field: String
    public let code: String
    public let message: String
}

/// yaml `Error` – kiekvieno ne 2xx atsakymo kūnas.
public struct APIErrorBody: Codable, Sendable, Equatable {
    /// Stabilus kodas (pvz. `INVALID_CREDENTIALS`) – raktas kalbų failams.
    public let code: String
    /// Angliškas tekstas, saugus rodyti vartotojui.
    public let message: String
    public let description: String?
    public let correlationId: UUID?
    public let fieldErrors: [FieldError]?
}

/// Visos SynqKit klaidos. UI rodo `message`, o `correlationId` – „pranešti apie klaidą“ / loguose.
public enum SynqError: Error, Sendable, Equatable {
    /// Serveris atsakė klaida pagal kontraktą.
    case api(status: Int, body: APIErrorBody, retryAfter: TimeInterval?)
    /// Serveris atsakė ne 2xx, bet be Error kūno (pvz. proxy klaida).
    case http(status: Int)
    /// Tinklo klaida (nėra ryšio, timeout) – idempotentišką užklausą galima kartoti.
    case transport(String)
    /// Atsakymas neatitinka modelio – kontrakto ir kliento nesutapimas.
    case decoding(String)

    public var status: Int? {
        switch self {
        case let .api(status, _, _), let .http(status): status
        case .transport, .decoding: nil
        }
    }

    public var code: String? {
        if case let .api(_, body, _) = self { return body.code }
        return nil
    }

    public var correlationId: UUID? {
        if case let .api(_, body, _) = self { return body.correlationId }
        return nil
    }

    public var fieldErrors: [FieldError] {
        if case let .api(_, body, _) = self { return body.fieldErrors ?? [] }
        return []
    }

    /// Tekstas vartotojui.
    public var message: String {
        switch self {
        case let .api(_, body, _): body.message
        case let .http(status): "Something went wrong (HTTP \(status)). Please try again."
        case .transport: "No connection to the server. Please try again."
        case .decoding: "Unexpected response from the server."
        }
    }

    /// 401 AUTH_REQUIRED / SESSION_EXPIRED – reikia prisijungti iš naujo.
    public var requiresSignIn: Bool { status == 401 && code != ErrorCodes.invalidCredentials }
}

/// Dažniausiai UI tikrinami klaidų kodai (yaml „Error code catalogue“).
public enum ErrorCodes {
    public static let validationFailed = "VALIDATION_FAILED"
    public static let invalidCredentials = "INVALID_CREDENTIALS"
    public static let authRequired = "AUTH_REQUIRED"
    public static let sessionExpired = "SESSION_EXPIRED"
    public static let forbidden = "FORBIDDEN"
    public static let notFound = "NOT_FOUND"
    public static let emailTaken = "EMAIL_TAKEN"
    public static let channelArchived = "CHANNEL_ARCHIVED"
    public static let channelNameTaken = "CHANNEL_NAME_TAKEN"
    public static let alreadyMember = "ALREADY_MEMBER"
    public static let notAMember = "NOT_A_MEMBER"
    public static let ownerMustTransfer = "OWNER_MUST_TRANSFER"
    public static let useOwnershipTransfer = "USE_OWNERSHIP_TRANSFER"
    public static let editConflict = "EDIT_CONFLICT"
    public static let rateLimited = "RATE_LIMITED"
}
