import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif
import XCTest
@testable import SynqKit

/// Prieš tikrą backend'ą per gateway. Paleidžiama tik nustačius SYNQ_LIVE_URL (pvz. http://localhost:8080),
/// kitaip praleidžiama – kad `swift test` veiktų ir be Docker.
final class LiveAPITests: XCTestCase {
    private func client() throws -> APIClient {
        guard let url = ProcessInfo.processInfo.environment["SYNQ_LIVE_URL"].flatMap(URL.init(string:)) else {
            throw XCTSkip("SYNQ_LIVE_URL not set")
        }
        // Kiekvienam vartotojui – savas cookie, kaip atskiri įrenginiai. iOS'e cookie tvarko URLSession,
        // o Windows Foundation neleidžia sukurti atskiros HTTPCookieStorage, todėl čia – mažas cookie jar.
        let configuration = URLSessionConfiguration.ephemeral
        configuration.httpCookieStorage = nil
        configuration.httpShouldSetCookies = false
        return APIClient(baseURL: url, transport: CookieJarTransport(URLSessionTransport(session: URLSession(configuration: configuration))))
    }

    func testFullFlowAgainstRealBackend() async throws {
        let alice = try client()
        let bob = try client()
        let suffix = UUID().uuidString.prefix(8).lowercased()
        let password = "Synq-live-1"

        // Auth: registracija, sesija, vardo keitimas, atsijungimas ir vėl prisijungimas.
        let aliceSession = try await alice.register(RegisterRequest(email: "alice-\(suffix)@synq.test", displayName: "Alice", password: password))
        let current = try await alice.currentSession()
        XCTAssertEqual(current.user.id, aliceSession.user.id)
        let renamed = try await alice.updateMe(displayName: "Alice L")
        XCTAssertEqual(renamed.displayName, "Alice L")
        try await alice.signOut()
        do {
            _ = try await alice.me()
            XCTFail("expected 401 after sign-out")
        } catch let error as SynqError {
            XCTAssertTrue(error.requiresSignIn)
        }
        _ = try await alice.signIn(email: "alice-\(suffix)@synq.test", password: password)
        let bobSession = try await bob.register(RegisterRequest(email: "bob-\(suffix)@synq.test", displayName: "Bob", password: password))

        // Workspace, kvietimas, prisijungimas.
        let workspace = try await alice.createWorkspace(name: "Live \(suffix)")
        XCTAssertEqual(workspace.myRole, .owner)
        let invitation = try await alice.invite(email: "bob-\(suffix)@synq.test", to: workspace.id)
        let preview = try await bob.previewInvitation(token: invitation.token)
        XCTAssertEqual(preview.status, .pending)
        let joinedAs = try await joinWithRetry(bob, workspace.id, invitation.token)
        XCTAssertEqual(joinedAs.role, .member)
        let members = try await alice.members(of: workspace.id)
        XCTAssertEqual(Set(members.items.map(\.userId)), [aliceSession.user.id, bobSession.user.id])

        // Kanalas, dalyviai.
        let channel = try await alice.createChannel(in: workspace.id, name: "general-\(suffix)", visibility: .public)
        XCTAssertTrue(channel.myAccess.canManage)
        _ = try await bob.addParticipant(bobSession.user.id, to: channel.id)
        let participants = try await alice.participants(of: channel.id)
        XCTAssertEqual(participants.total, 2)
        let channels = try await bob.channels(in: workspace.id, filter: ChannelFilter(joined: true))
        XCTAssertEqual(channels.items.map(\.id), [channel.id])

        // Klaidų forma iš tikro backend'o.
        do {
            _ = try await bob.createChannel(in: workspace.id, name: "nope-\(suffix)", visibility: .private)
            XCTFail("member cannot create channels")
        } catch let error as SynqError {
            XCTAssertEqual(error.status, 403)
            XCTAssertEqual(error.code, ErrorCodes.forbidden)
            XCTAssertNotNil(error.correlationId)
        }
        do {
            _ = try await alice.createWorkspace(name: "x")
            XCTFail("expected 422")
        } catch let error as SynqError {
            XCTAssertEqual(error.fieldErrors.map(\.field), ["name"])
        }
        try await alice.signOut()
    }

    /// Ką tik užsiregistravus Workspace dar gali neturėti profilio projekcijos (503 + Retry-After) – kartojame.
    private func joinWithRetry(_ client: APIClient, _ workspaceId: UUID, _ token: String) async throws -> Member {
        for attempt in 1... {
            do {
                return try await client.join(workspaceId, with: .token(token))
            } catch let error as SynqError where error.status == 503 && attempt < 10 {
                try await Task.sleep(nanoseconds: 500_000_000)
            }
        }
        fatalError("unreachable")
    }
}

/// synq_session cookie: įsimena iš Set-Cookie, siunčia /api keliams, pamiršta atsijungus (Max-Age=0 / expires praeityje).
private final class CookieJarTransport: HTTPTransport, @unchecked Sendable {
    private let inner: HTTPTransport
    private let lock = NSLock()
    private var session: String?

    init(_ inner: HTTPTransport) {
        self.inner = inner
    }

    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        var request = request
        if let session = lock.withLock({ self.session }) {
            request.setValue("synq_session=\(session)", forHTTPHeaderField: "Cookie")
        }
        let (data, response) = try await inner.send(request)
        if let header = response.value(forHTTPHeaderField: "Set-Cookie"), header.hasPrefix("synq_session=") {
            let value = header.dropFirst("synq_session=".count).prefix { $0 != ";" }
            let cleared = value.isEmpty || header.lowercased().contains("expires=thu, 01 jan 1970")
            lock.withLock { self.session = cleared ? nil : String(value) }
        }
        return (data, response)
    }
}
