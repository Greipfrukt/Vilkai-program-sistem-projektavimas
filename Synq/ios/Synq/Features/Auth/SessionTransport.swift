//
//  SessionTransport.swift
//  Synq
//
//  Created by Augustinas Punis on 11/12/2026.
//

import Foundation
import SynqKit

extension Notification.Name {
    nonisolated static let signInRequired = Notification.Name("synq.signInRequired")
}

// bet kuris 401 (išskyrus login'ą) reiškia, kad sesija baigėsi
nonisolated struct SessionTransport: HTTPTransport {
    private let base = URLSessionTransport()

    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        let (data, response) = try await base.send(request)
        if response.statusCode == 401, request.url?.path.hasSuffix("/sessions") == false {
            NotificationCenter.default.post(name: .signInRequired, object: nil)
        }
        return (data, response)
    }
}
