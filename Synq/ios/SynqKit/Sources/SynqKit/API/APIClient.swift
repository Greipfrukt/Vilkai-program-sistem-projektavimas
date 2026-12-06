import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

/// Synq REST klientas (I-02) pagal Synq.yaml. Visi keliai – per gateway: `{baseURL}/api/v1/...`.
/// Klaidos – visada `SynqError`.
public final class APIClient: Sendable {
    public let baseURL: URL
    private let transport: HTTPTransport

    /// - Parameter baseURL: gateway adresas, pvz. `http://localhost:8080` (simuliatorius) arba `http://<mac-ip>:8080`.
    public init(baseURL: URL, transport: HTTPTransport = URLSessionTransport()) {
        self.baseURL = baseURL
        self.transport = transport
    }

    // MARK: - Branduolys

    func send<Response: Decodable>(
        _ method: String, _ path: String, query: [URLQueryItem] = [], as _: Response.Type = Response.self
    ) async throws -> Response {
        try await send(method, path, query: query, body: Optional<EmptyResponse>.none)
    }

    func send<Body: Encodable, Response: Decodable>(
        _ method: String, _ path: String, query: [URLQueryItem] = [], body: Body?, as _: Response.Type = Response.self
    ) async throws -> Response {
        var request = URLRequest(url: try url(path, query: query))
        request.httpMethod = method
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        if let body {
            request.httpBody = try SynqJSON.encoder().encode(body)
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }

        let data: Data
        let response: HTTPURLResponse
        do {
            (data, response) = try await transport.send(request)
        } catch let error as SynqError {
            throw error
        } catch {
            throw SynqError.transport(error.localizedDescription)
        }

        guard (200..<300).contains(response.statusCode) else {
            throw Self.error(status: response.statusCode, data: data, retryAfter: response.value(forHTTPHeaderField: "Retry-After"))
        }
        if Response.self == EmptyResponse.self, let empty = EmptyResponse() as? Response {
            return empty
        }
        do {
            return try SynqJSON.decoder().decode(Response.self, from: data)
        } catch {
            throw SynqError.decoding(String(describing: error))
        }
    }

    func url(_ path: String, query: [URLQueryItem]) throws -> URL {
        guard var components = URLComponents(url: baseURL, resolvingAgainstBaseURL: false) else {
            throw SynqError.transport("Invalid base URL")
        }
        let base = components.percentEncodedPath.hasSuffix("/") ? String(components.percentEncodedPath.dropLast()) : components.percentEncodedPath
        components.percentEncodedPath = base + "/api/v1" + path
        let items = query.filter { $0.value != nil }
        components.queryItems = items.isEmpty ? nil : items
        // „+“ query reikšmėje serveris skaito kaip tarpą – užkoduojame (pvz. datoms su laiko zona).
        components.percentEncodedQuery = components.percentEncodedQuery?.replacingOccurrences(of: "+", with: "%2B")
        guard let url = components.url else { throw SynqError.transport("Invalid URL for \(path)") }
        return url
    }

    static func error(status: Int, data: Data, retryAfter: String?) -> SynqError {
        guard let body = try? SynqJSON.decoder().decode(APIErrorBody.self, from: data) else {
            return .http(status: status)
        }
        return .api(status: status, body: body, retryAfter: retryAfter.flatMap(TimeInterval.init))
    }

    /// Kelio segmentas (pvz. emoji shortcode ar kvietimo tokenas) – be „/“ ir kitų rezervuotų simbolių.
    static func segment(_ value: String) -> String {
        var allowed = CharacterSet.urlPathAllowed
        allowed.remove(charactersIn: "/?#")
        return value.addingPercentEncoding(withAllowedCharacters: allowed) ?? value
    }
}

private extension URLQueryItem {
    init(_ name: String, _ value: String?) { self.init(name: name, value: value) }
}

private func q(_ name: String, _ value: Bool?) -> URLQueryItem { URLQueryItem(name, value.map { $0 ? "true" : "false" }) }
private func q(_ name: String, _ value: UUID?) -> URLQueryItem { URLQueryItem(name, value?.uuidString.lowercased()) }
private func q(_ name: String, _ value: Int64?) -> URLQueryItem { URLQueryItem(name, value.map(String.init)) }
private func q(_ name: String, _ value: Int?) -> URLQueryItem { URLQueryItem(name, value.map(String.init)) }
private func q(_ name: String, _ value: String?) -> URLQueryItem { URLQueryItem(name, value) }
private func q(_ name: String, _ value: Date?) -> URLQueryItem { URLQueryItem(name, value.map(SynqJSON.formatDate)) }
private func id(_ value: UUID) -> String { value.uuidString.lowercased() }

// MARK: - Auth (FR-001 – FR-003)

public extension APIClient {
    /// Registracija + iškart prisijungimas (201, nustato cookie).
    func register(_ request: RegisterRequest) async throws -> SessionInfo {
        try await send("POST", "/users", body: request)
    }

    func signIn(email: String, password: String) async throws -> SessionInfo {
        try await send("POST", "/sessions", body: SignInRequest(email: email, password: password))
    }

    /// Sesijos atkūrimas paleidus programėlę: 401 → reikia prisijungti.
    func currentSession() async throws -> SessionInfo {
        try await send("GET", "/sessions/current")
    }

    func signOut() async throws {
        let _: EmptyResponse = try await send("DELETE", "/sessions/current")
    }

    func me() async throws -> OwnUser {
        try await send("GET", "/users/me")
    }

    func updateMe(displayName: String) async throws -> OwnUser {
        try await send("PATCH", "/users/me", body: UpdateProfileRequest(displayName: displayName))
    }

    func user(_ userId: UUID) async throws -> PublicUser {
        try await send("GET", "/users/\(id(userId))")
    }
}

// MARK: - Workspace'ai, nariai, kvietimai (FR-004 – FR-008)

public extension APIClient {
    func workspaces(page: PageRequest = .init(), sort: String? = nil) async throws -> Page<Workspace> {
        try await send("GET", "/workspaces", query: page.queryItems + [q("sort", sort)])
    }

    func createWorkspace(name: String) async throws -> Workspace {
        try await send("POST", "/workspaces", body: CreateWorkspaceRequest(name: name))
    }

    func workspace(_ workspaceId: UUID) async throws -> Workspace {
        try await send("GET", "/workspaces/\(id(workspaceId))")
    }

    func members(
        of workspaceId: UUID, role: WorkspaceRole? = nil, search: String? = nil, sort: String? = nil, page: PageRequest = .init()
    ) async throws -> Page<Member> {
        try await send("GET", "/workspaces/\(id(workspaceId))/members",
                       query: page.queryItems + [q("role", role?.rawValue), q("q", search), q("sort", sort)])
    }

    /// Prisijungimas prie workspace su kvietimu (tokenu iš nuorodos arba id iš „mano kvietimų“).
    func join(_ workspaceId: UUID, with invitation: JoinWorkspaceRequest) async throws -> Member {
        try await send("POST", "/workspaces/\(id(workspaceId))/members", body: invitation)
    }

    /// Tik OWNER: MEMBER ↔ ADMINISTRATOR.
    func changeRole(of userId: UUID, in workspaceId: UUID, to role: WorkspaceRole) async throws -> Member {
        try await send("PATCH", "/workspaces/\(id(workspaceId))/members/\(id(userId))", body: ChangeRoleRequest(role: role))
    }

    /// Kito nario šalinimas arba savo išėjimas (userId = mano). OWNER išeiti negali – 409 OWNER_MUST_TRANSFER.
    func removeMember(_ userId: UUID, from workspaceId: UUID) async throws {
        let _: EmptyResponse = try await send("DELETE", "/workspaces/\(id(workspaceId))/members/\(id(userId))")
    }

    /// Grąžina workspace, kuriame aš jau ADMINISTRATOR.
    func transferOwnership(of workspaceId: UUID, to newOwnerUserId: UUID) async throws -> Workspace {
        try await send("POST", "/workspaces/\(id(workspaceId))/ownership-transfers",
                       body: TransferOwnershipRequest(newOwnerUserId: newOwnerUserId))
    }

    func invite(email: String, to workspaceId: UUID) async throws -> CreatedInvitation {
        try await send("POST", "/workspaces/\(id(workspaceId))/invitations", body: CreateInvitationRequest(email: email))
    }

    func invitations(of workspaceId: UUID, page: PageRequest = .init()) async throws -> Page<Invitation> {
        try await send("GET", "/workspaces/\(id(workspaceId))/invitations", query: page.queryItems)
    }

    func revokeInvitation(_ invitationId: UUID, in workspaceId: UUID) async throws {
        let _: EmptyResponse = try await send("DELETE", "/workspaces/\(id(workspaceId))/invitations/\(id(invitationId))")
    }

    /// Man skirti kvietimai.
    func myInvitations(page: PageRequest = .init()) async throws -> Page<Invitation> {
        try await send("GET", "/invitations", query: page.queryItems)
    }

    /// Peržiūra pagal tokeną – veikia ir neprisijungus.
    func previewInvitation(token: String) async throws -> InvitationPreview {
        try await send("GET", "/invitations/\(Self.segment(token))")
    }
}

// MARK: - Kanalai (FR-009, FR-010)

public extension APIClient {
    func channels(in workspaceId: UUID, filter: ChannelFilter = .init(), page: PageRequest = .init()) async throws -> Page<Channel> {
        try await send("GET", "/workspaces/\(id(workspaceId))/channels", query: page.queryItems + [
            q("visibility", filter.visibility?.rawValue), q("archived", filter.archived), q("joined", filter.joined),
            q("q", filter.q), q("sort", filter.sort),
        ])
    }

    func createChannel(in workspaceId: UUID, name: String, visibility: ChannelVisibility) async throws -> Channel {
        try await send("POST", "/workspaces/\(id(workspaceId))/channels", body: CreateChannelRequest(name: name, visibility: visibility))
    }

    func channel(_ channelId: UUID) async throws -> Channel {
        try await send("GET", "/channels/\(id(channelId))")
    }

    func updateChannel(_ channelId: UUID, _ update: UpdateChannelRequest) async throws -> Channel {
        try await send("PATCH", "/channels/\(id(channelId))", body: update)
    }

    func participants(of channelId: UUID, page: PageRequest = .init()) async throws -> Page<Participant> {
        try await send("GET", "/channels/\(id(channelId))/participants", query: page.queryItems)
    }

    /// PUBLIC – prisijungti gali tik pats (userId = mano); PRIVATE – prideda OWNER/ADMINISTRATOR. Jau dalyvis → 200.
    func addParticipant(_ userId: UUID, to channelId: UUID) async throws -> Participant {
        try await send("POST", "/channels/\(id(channelId))/participants", body: AddParticipantRequest(userId: userId))
    }

    func removeParticipant(_ userId: UUID, from channelId: UUID) async throws {
        let _: EmptyResponse = try await send("DELETE", "/channels/\(id(channelId))/participants/\(id(userId))")
    }
}

// MARK: - Pokalbiai ir žinutės (FR-011 – FR-018)

public extension APIClient {
    func conversations(
        in workspaceId: UUID, type: ConversationType? = nil, sort: String? = nil, page: PageRequest = .init()
    ) async throws -> Page<Conversation> {
        try await send("GET", "/workspaces/\(id(workspaceId))/conversations",
                       query: page.queryItems + [q("type", type?.rawValue), q("sort", sort)])
    }

    /// DM arba grupė. Esamas DM grąžinamas su 200, naujas – 201 (abu atvejai grąžina Conversation).
    func createConversation(in workspaceId: UUID, with participantUserIds: [UUID]) async throws -> Conversation {
        try await send("POST", "/workspaces/\(id(workspaceId))/conversations",
                       body: CreateConversationRequest(participantUserIds: participantUserIds))
    }

    func conversation(_ conversationId: UUID) async throws -> Conversation {
        try await send("GET", "/conversations/\(id(conversationId))")
    }

    func history(
        of conversationId: UUID, _ position: HistoryPosition = .latest, limit: Int = 50, thread: ThreadFilter = .top
    ) async throws -> MessageSlice {
        var query = [q("limit", limit), q("thread", thread.rawValue)]
        switch position {
        case .latest: break
        case let .before(seq): query.append(q("beforeSeq", seq))
        case let .after(seq): query.append(q("afterSeq", seq))
        }
        return try await send("GET", "/conversations/\(id(conversationId))/messages", query: query)
    }

    /// Siuntimas idempotentiškas pagal clientRequestId: pakartojus su tuo pačiu grąžinama ta pati žinutė.
    func send(_ message: SendMessageRequest, to conversationId: UUID) async throws -> Message {
        try await send("POST", "/conversations/\(id(conversationId))/messages", body: message)
    }

    func message(_ messageId: UUID) async throws -> Message {
        try await send("GET", "/messages/\(id(messageId))")
    }

    /// 409 EDIT_CONFLICT – kažkas pakeitė anksčiau; perkrauti žinutę ir leisti vartotojui bandyti dar kartą.
    func editMessage(_ messageId: UUID, text: String, expectedEditVersion: Int) async throws -> Message {
        try await send("PATCH", "/messages/\(id(messageId))", body: EditMessageRequest(text: text, expectedEditVersion: expectedEditVersion))
    }

    /// Autorius trina savo; OWNER/ADMINISTRATOR moderuoja kitų žinutes kanaluose (reason – auditui).
    func deleteMessage(_ messageId: UUID, reason: String? = nil) async throws {
        let _: EmptyResponse = try await send("DELETE", "/messages/\(id(messageId))", query: [q("reason", reason)])
    }

    func replies(to messageId: UUID, afterSeq: Int64? = nil, limit: Int = 50) async throws -> MessageSlice {
        try await send("GET", "/messages/\(id(messageId))/replies", query: [q("afterSeq", afterSeq), q("limit", limit)])
    }

    /// Idempotentiška; nežinomas emoji → 422 UNKNOWN_EMOJI.
    func addReaction(_ emoji: String, to messageId: UUID) async throws {
        let _: EmptyResponse = try await send("PUT", "/messages/\(id(messageId))/reactions/\(Self.segment(emoji))")
    }

    func removeReaction(_ emoji: String, from messageId: UUID) async throws {
        let _: EmptyResponse = try await send("DELETE", "/messages/\(id(messageId))/reactions/\(Self.segment(emoji))")
    }

    /// Skaitymo žymeklis tik didėja (mažesnė reikšmė ignoruojama).
    func markRead(_ conversationId: UUID, upTo lastReadSeq: Int64) async throws -> ReadState {
        try await send("PUT", "/conversations/\(id(conversationId))/read-cursor", body: ReadCursorRequest(lastReadSeq: lastReadSeq))
    }

    func presence(in workspaceId: UUID) async throws -> [Presence] {
        let list: PresenceList = try await send("GET", "/workspaces/\(id(workspaceId))/presence")
        return list.items
    }
}

// MARK: - Paieška ir pranešimai (FR-020 – FR-024)

public extension APIClient {
    func searchMessages(in workspaceId: UUID, _ query: SearchQuery, page: PageRequest = .init()) async throws -> Page<SearchHit> {
        try await send("GET", "/workspaces/\(id(workspaceId))/search/messages", query: page.queryItems + [
            q("q", query.q), q("conversationId", query.conversationId), q("senderId", query.senderId),
            q("fromUtc", query.fromUtc), q("toUtc", query.toUtc), q("sort", query.sort.rawValue),
        ])
    }

    func notifications(workspaceId: UUID? = nil, read: Bool? = nil, page: PageRequest = .init()) async throws -> NotificationPage {
        try await send("GET", "/notifications", query: page.queryItems + [q("workspaceId", workspaceId), q("read", read)])
    }

    func markNotificationRead(_ notificationId: UUID) async throws -> SynqNotification {
        try await send("PATCH", "/notifications/\(id(notificationId))", body: MarkNotificationRead())
    }

    /// Grąžina, kiek pranešimų pažymėta.
    @discardableResult
    func markAllNotificationsRead(in workspaceId: UUID) async throws -> Int {
        let result: UpdatedCount = try await send("PATCH", "/notifications", body: MarkAllNotificationsRead(workspaceId: workspaceId))
        return result.updated
    }
}
