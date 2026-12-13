//
//  SessionStore.swift
//  Synq
//
//  Created by Augustinas Punis on 08/12/2026.
//

import Foundation
import Observation
import SynqKit

@Observable
final class SessionStore {
    enum State {
        case loading
        case signedOut
        case signedIn(OwnUser)
    }

    private(set) var state: State = .loading
    let api: APIClient

    init(api: APIClient) {
        self.api = api
    }

    var user: OwnUser? {
        if case .signedIn(let user) = state { return user }
        return nil
    }

    func restore() async {
        do {
            state = .signedIn(try await api.currentSession().user)
        } catch {
            state = .signedOut
        }
    }

    func signIn(email: String, password: String) async throws {
        state = .signedIn(try await api.signIn(email: email, password: password).user)
    }

    func register(email: String, displayName: String, password: String) async throws {
        let request = RegisterRequest(email: email, displayName: displayName, password: password)
        state = .signedIn(try await api.register(request).user)
    }

    func updateName(_ displayName: String) async throws {
        state = .signedIn(try await api.updateMe(displayName: displayName))
    }

    func signOut() async {
        try? await api.signOut()
        // jei serveris nepasiekiamas, cookie vis tiek išmetam
        let storage = HTTPCookieStorage.shared
        storage.cookies(for: api.baseURL.appending(path: "api"))?.forEach(storage.deleteCookie)
        state = .signedOut
    }
}
