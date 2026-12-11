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
        // serveris nepasiekiamas, cookie gal dar galioja
        case unreachable(String)
    }

    private(set) var state: State = .loading
    private(set) var expired = false
    let api: APIClient

    init(api: APIClient) {
        self.api = api
        Task { [weak self] in
            for await _ in NotificationCenter.default.notifications(named: .signInRequired) {
                self?.sessionExpired()
            }
        }
    }

    var user: OwnUser? {
        if case .signedIn(let user) = state { return user }
        return nil
    }

    func restore() async {
        state = .loading
        do {
            state = .signedIn(try await api.currentSession().user)
        } catch let error as SynqError where error.status == 401 {
            state = .signedOut
        } catch {
            state = .unreachable(error.userMessage)
        }
    }

    func signIn(email: String, password: String) async throws {
        expired = false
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

    private func sessionExpired() {
        guard case .signedIn = state else { return }
        expired = true
        state = .signedOut
    }
}
