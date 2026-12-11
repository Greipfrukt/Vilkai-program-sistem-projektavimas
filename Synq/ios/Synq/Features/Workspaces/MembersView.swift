//
//  MembersView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct MembersView: View {
    @Environment(WorkspaceStore.self) private var store

    let workspace: Workspace

    @State private var members: [Member] = []
    @State private var search = ""
    @State private var loaded = false
    @State private var error: String?

    var body: some View {
        List {
            if let error {
                Text(error).foregroundStyle(.red)
            }
            ForEach(members) { member in
                HStack {
                    OnlineDot(online: store.online.contains(member.userId))
                    VStack(alignment: .leading) {
                        Text(member.displayName)
                        if let email = member.email {
                            Text(email)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                    }
                    Spacer()
                    if member.role != .member {
                        Text(member.role == .owner ? "Owner" : "Admin")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }
            }
        }
        .overlay {
            if !loaded {
                ProgressView()
            } else if members.isEmpty && !search.isEmpty {
                ContentUnavailableView.search(text: search)
            }
        }
        .navigationTitle("Members")
        .searchable(text: $search)
        .task(id: search) {
            if !search.isEmpty {
                try? await Task.sleep(for: .milliseconds(300))
            }
            guard !Task.isCancelled else { return }
            await load()
        }
    }

    private func load() async {
        let query = search.trimmed
        do {
            members = try await store.api.members(of: workspace.id, search: query.isEmpty ? nil : query, page: .init(limit: 100)).items
            error = nil
        } catch {
            self.error = error.userMessage
        }
        loaded = true
    }
}
