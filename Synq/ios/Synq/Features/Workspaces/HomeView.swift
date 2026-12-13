//
//  HomeView.swift
//  Synq
//
//  Created by Augustinas Punis on 08/12/2026.
//

import SwiftUI
import SynqKit

// laikinas, kol nėra workspace'ų (I-04)
struct HomeView: View {
    @Environment(SessionStore.self) private var session
    @State private var showAccount = false

    var body: some View {
        NavigationStack {
            ContentUnavailableView(
                "Hi, \(session.user?.displayName ?? "")",
                systemImage: "person.3",
                description: Text("Workspaces are coming soon.")
            )
            .navigationTitle("Synq")
            .toolbar {
                Button {
                    showAccount = true
                } label: {
                    Image(systemName: "person.crop.circle")
                }
            }
            .sheet(isPresented: $showAccount) {
                AccountView()
            }
        }
    }
}
