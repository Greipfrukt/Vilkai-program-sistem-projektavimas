//
//  RootView.swift
//  Synq
//
//  Created by Augustinas Punis on 08/12/2026.
//

import SwiftUI

struct RootView: View {
    @Environment(SessionStore.self) private var session

    var body: some View {
        switch session.state {
        case .loading:
            ProgressView()
        case .signedOut:
            LoginView()
        case .signedIn:
            WorkspaceView(api: session.api)
        case .unreachable(let message):
            ContentUnavailableView {
                Label("Can't reach Synq", systemImage: "wifi.slash")
            } description: {
                Text(message)
            } actions: {
                Button("Try again") {
                    Task { await session.restore() }
                }
                .buttonStyle(.borderedProminent)
            }
        }
    }
}
