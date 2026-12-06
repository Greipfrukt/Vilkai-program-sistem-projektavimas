import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif
import XCTest
@testable import SynqKit

final class APIClientTests: XCTestCase {
    private let base = URL(string: "http://localhost:8080")!
    private let conversation = UUID(uuidString: "0193A1B2-0000-7000-8000-000000000020")!
    private let workspace = UUID(uuidString: "0193A1B2-0000-7000-8000-0000000000AA")!
    private let message = UUID(uuidString: "0193A1B2-0000-7000-8000-000000000031")!

    private let messageJSON = """
    {"id":"0193a1b2-0000-7000-8000-000000000031","conversationId":"0193a1b2-0000-7000-8000-000000000020","seq":7,
     "clientRequestId":"0193a1b2-0000-7000-8000-000000000041","kind":"USER","sender":{"userId":"0193a1b2-0000-7000-8000-000000000001","displayName":"Alice"},
     "text":"Labas","mentionedUserIds":[],"attachments":[],"replyCount":0,"reactions":[],"createdAtUtc":"2026-12-01T18:29:00.250Z",
     "editVersion":0,"deleted":false}
    """

    func testSendMessagePostsJsonToConversation() async throws {
        let transport = MockTransport(.json(messageJSON, status: 201))
        let client = APIClient(baseURL: base, transport: transport)
        let requestId = UUID()

        let sent = try await client.send(SendMessageRequest(clientRequestId: requestId, text: "Labas"), to: conversation)

        XCTAssertEqual(sent.seq, 7)
        XCTAssertEqual(transport.last.httpMethod, "POST")
        XCTAssertEqual(transport.last.url?.absoluteString, "http://localhost:8080/api/v1/conversations/0193a1b2-0000-7000-8000-000000000020/messages")
        XCTAssertEqual(transport.last.value(forHTTPHeaderField: "Content-Type"), "application/json")
        let body = try transport.lastBody()
        XCTAssertEqual(body["text"] as? String, "Labas")
        XCTAssertEqual((body["clientRequestId"] as? String).flatMap(UUID.init(uuidString:)), requestId)
        XCTAssertNil(body["parentMessageId"], "nil laukai nesiunčiami")
    }

    func testHistoryQueryParameters() async throws {
        let transport = MockTransport(.json(#"{"items":[],"hasMore":true}"#), .json(#"{"items":[],"hasMore":false}"#))
        let client = APIClient(baseURL: URL(string: "http://localhost:8080/")!, transport: transport)

        let older = try await client.history(of: conversation, .before(seq: 51), limit: 50)
        XCTAssertTrue(older.hasMore)
        XCTAssertEqual(query(transport.last), ["limit": "50", "thread": "top", "beforeSeq": "51"])
        XCTAssertEqual(transport.last.url?.path, "/api/v1/conversations/0193a1b2-0000-7000-8000-000000000020/messages")

        _ = try await client.history(of: conversation, .after(seq: 0), thread: .all)
        XCTAssertEqual(query(transport.last), ["limit": "50", "thread": "all", "afterSeq": "0"])
    }

    func testWorkspaceEndpointsUseContractPathsAndBodies() async throws {
        let bob = UUID()
        let memberJSON = #"{"userId":"\#(bob.uuidString.lowercased())","displayName":"Bob","avatarUrl":null,"role":"ADMINISTRATOR","joinedAtUtc":"2026-12-01T18:27:00.817Z"}"#
        let workspaceJSON = #"{"id":"\#(workspace.uuidString.lowercased())","name":"Vilkai","ownerUserId":"\#(bob.uuidString.lowercased())","myRole":"ADMINISTRATOR","memberCount":2,"createdAtUtc":"2026-12-01T18:27:00.817Z"}"#
        let transport = MockTransport(.json(memberJSON), .init(status: 204, body: ""), .json(workspaceJSON, status: 201))
        let client = APIClient(baseURL: base, transport: transport)

        let changed = try await client.changeRole(of: bob, in: workspace, to: .administrator)
        XCTAssertEqual(changed.role, .administrator)
        XCTAssertEqual(transport.last.httpMethod, "PATCH")
        XCTAssertEqual(try transport.lastBody()["role"] as? String, "ADMINISTRATOR")

        try await client.removeMember(bob, from: workspace)
        XCTAssertEqual(transport.last.httpMethod, "DELETE")
        XCTAssertEqual(transport.last.url?.path, "/api/v1/workspaces/\(workspace.uuidString.lowercased())/members/\(bob.uuidString.lowercased())")
        XCTAssertNil(transport.last.httpBody)

        let transferred = try await client.transferOwnership(of: workspace, to: bob)
        XCTAssertEqual(transferred.myRole, .administrator)
        XCTAssertEqual(transport.last.url?.path, "/api/v1/workspaces/\(workspace.uuidString.lowercased())/ownership-transfers")
    }

    func testFiltersOmitUnsetQueryParameters() async throws {
        let transport = MockTransport(.json(#"{"items":[],"total":0,"offset":0,"limit":50}"#))
        let client = APIClient(baseURL: base, transport: transport)

        _ = try await client.channels(in: workspace, filter: ChannelFilter(visibility: .private, joined: true))
        XCTAssertEqual(query(transport.last), ["offset": "0", "limit": "50", "visibility": "PRIVATE", "joined": "true"])
    }

    func testReactionEmojiAndSearchDatesAreEncoded() async throws {
        let transport = MockTransport(.init(status: 204, body: ""), .json(#"{"items":[],"total":0,"offset":0,"limit":50}"#))
        let client = APIClient(baseURL: base, transport: transport)

        try await client.addReaction("thumbs_up", to: message)
        XCTAssertEqual(transport.last.httpMethod, "PUT")
        XCTAssertTrue(transport.last.url!.absoluteString.hasSuffix("/messages/0193a1b2-0000-7000-8000-000000000031/reactions/thumbs_up"))

        let from = Date(timeIntervalSince1970: 1_796_634_930.123)
        _ = try await client.searchMessages(in: workspace, SearchQuery(q: "labas vakaras", fromUtc: from, sort: .newest))
        XCTAssertEqual(query(transport.last)["q"], "labas vakaras")
        XCTAssertEqual(query(transport.last)["fromUtc"], "2026-12-07T09:15:30.123Z")
        XCTAssertEqual(query(transport.last)["sort"], "-createdAtUtc")
    }

    func testValidationErrorExposesFieldErrorsAndCorrelationId() async {
        let transport = MockTransport(.json("""
        {"code":"VALIDATION_FAILED","message":"Some fields are invalid.","correlationId":"0193a1b2-0000-7000-8000-0000000000cc",
         "fieldErrors":[{"field":"password","code":"TOO_SHORT","message":"At least 8 characters."}]}
        """, status: 422))
        let client = APIClient(baseURL: base, transport: transport)

        do {
            _ = try await client.register(RegisterRequest(email: "a@b.lt", displayName: "A", password: "short"))
            XCTFail("expected error")
        } catch let error as SynqError {
            XCTAssertEqual(error.status, 422)
            XCTAssertEqual(error.code, ErrorCodes.validationFailed)
            XCTAssertEqual(error.fieldErrors.map(\.field), ["password"])
            XCTAssertEqual(error.correlationId, UUID(uuidString: "0193a1b2-0000-7000-8000-0000000000cc"))
            XCTAssertEqual(error.message, "Some fields are invalid.")
            XCTAssertFalse(error.requiresSignIn)
        } catch {
            XCTFail("unexpected \(error)")
        }
    }

    func testRateLimitCarriesRetryAfterAndSessionExpiryRequiresSignIn() async {
        let transport = MockTransport(
            .init(status: 429, body: #"{"code":"RATE_LIMITED","message":"Too many requests.","correlationId":"0193a1b2-0000-7000-8000-0000000000cd"}"#,
                  headers: ["Retry-After": "12"]),
            .json(#"{"code":"SESSION_EXPIRED","message":"Your session has expired.","correlationId":"0193a1b2-0000-7000-8000-0000000000ce"}"#, status: 401),
            .json(#"{"code":"INVALID_CREDENTIALS","message":"Email or password is incorrect.","correlationId":"0193a1b2-0000-7000-8000-0000000000cf"}"#, status: 401))
        let client = APIClient(baseURL: base, transport: transport)

        await assertError(try await client.send(SendMessageRequest(text: "x"), to: conversation)) { error in
            guard case let .api(_, _, retryAfter) = error else { return XCTFail("\(error)") }
            XCTAssertEqual(retryAfter, 12)
        }
        await assertError(try await client.me()) { XCTAssertTrue($0.requiresSignIn) }
        await assertError(try await client.signIn(email: "a@b.lt", password: "wrong")) { XCTAssertFalse($0.requiresSignIn) }
    }

    func testNonContractErrorsAndTransportFailures() async {
        let transport = MockTransport(.init(status: 502, body: "<html>Bad Gateway</html>"), .json(#"{"unexpected":true}"#))
        let client = APIClient(baseURL: base, transport: transport)

        await assertError(try await client.workspaces()) { XCTAssertEqual($0, .http(status: 502)) }
        await assertError(try await client.workspaces()) { error in
            guard case .decoding = error else { return XCTFail("\(error)") }
        }

        transport.failure = URLError(.notConnectedToInternet)
        await assertError(try await client.workspaces()) { error in
            guard case .transport = error else { return XCTFail("\(error)") }
            XCTAssertNil(error.status)
        }
    }

    // MARK: - Pagalbinės

    private func query(_ request: URLRequest) -> [String: String] {
        let items = URLComponents(url: request.url!, resolvingAgainstBaseURL: false)?.queryItems ?? []
        return Dictionary(uniqueKeysWithValues: items.map { ($0.name, $0.value ?? "") })
    }

    private func assertError<T>(_ call: @autoclosure () async throws -> T, file: StaticString = #filePath, line: UInt = #line,
                                _ check: (SynqError) -> Void) async {
        do {
            _ = try await call()
            XCTFail("expected SynqError", file: file, line: line)
        } catch let error as SynqError {
            check(error)
        } catch {
            XCTFail("unexpected \(error)", file: file, line: line)
        }
    }
}
