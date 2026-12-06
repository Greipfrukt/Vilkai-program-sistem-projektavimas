import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

/// HTTP sluoksnis atskirai nuo APIClient – testuose pakeičiamas netikru (be tinklo).
public protocol HTTPTransport: Sendable {
    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse)
}

/// Tikras perdavimas per URLSession. Sesijos cookie `synq_session` (HttpOnly, Path=/api)
/// automatiškai saugo ir siunčia `HTTPCookieStorage` – kodui jo tvarkyti nereikia.
public struct URLSessionTransport: HTTPTransport {
    public let session: URLSession

    public init(session: URLSession = .shared) {
        self.session = session
    }

    public func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        let (data, response) = try await session.data(for: request)
        guard let http = response as? HTTPURLResponse else {
            throw SynqError.transport("Not an HTTP response")
        }
        return (data, http)
    }
}
