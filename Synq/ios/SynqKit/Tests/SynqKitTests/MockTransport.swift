import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif
@testable import SynqKit

/// Netikras HTTP: įrašo užklausas ir grąžina paruoštą atsakymą.
final class MockTransport: HTTPTransport, @unchecked Sendable {
    struct Reply {
        var status: Int
        var body: String
        var headers: [String: String] = [:]
    }

    private let lock = NSLock()
    private var replies: [Reply]
    private(set) var requests: [URLRequest] = []
    var failure: Error?

    init(_ replies: Reply...) {
        self.replies = replies
    }

    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        let reply: Reply = try lock.withLock {
            requests.append(request)
            if let failure { throw failure }
            return replies.isEmpty ? Reply(status: 204, body: "") : replies.removeFirst()
        }
        let response = HTTPURLResponse(url: request.url!, statusCode: reply.status, httpVersion: "HTTP/1.1", headerFields: reply.headers)!
        return (Data(reply.body.utf8), response)
    }

    var last: URLRequest { lock.withLock { requests.last! } }

    func lastBody() throws -> [String: Any] {
        let data = try XCTUnwrapBody(last)
        return try JSONSerialization.jsonObject(with: data) as! [String: Any]
    }

    private func XCTUnwrapBody(_ request: URLRequest) throws -> Data {
        guard let body = request.httpBody else { throw NSError(domain: "MockTransport", code: 1) }
        return body
    }
}

extension MockTransport.Reply {
    static func json(_ body: String, status: Int = 200) -> Self { .init(status: status, body: body) }
}
