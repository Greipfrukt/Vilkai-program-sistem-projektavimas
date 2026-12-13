//
//  SynqApp.swift
//  Synq
//
//  Created by Augustinas Punis on 08/12/2026.
//

import SwiftUI
import SynqKit

@main
struct SynqApp: App {
    @State private var session = SessionStore(api: APIClient(baseURL: Config.apiBaseURL, transport: SessionTransport()))

    var body: some Scene {
        WindowGroup {
            RootView()
                .environment(session)
                .task { await session.restore() }
        }
    }
}
