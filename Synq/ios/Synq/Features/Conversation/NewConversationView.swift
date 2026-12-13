//
//  NewConversationView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct NewConversationView: View {
    @Environment(WorkspaceStore.self) private var store
    @Environment(SessionStore.self) private var session
    @Environment(\.dismiss) private var dismiss

    let created: (Conversation) -> Void

    @State private var members: [Member] = []
    @State private var selected: Set<UUID> = []
    @State private var search = ""
    @State private var error: String?
    @State private var saving = false

    private var filtered: [Member] {
        let query = search.trimmed
        return members.filter {
            $0.userId != session.user?.id && (query.isEmpty || $0.displayName.localizedCaseInsensitiveContains(query))
        }
    }

    var body: some View {
        NavigationStack {
            List {
                if let error {
                    Text(error).foregroundStyle(.red)
                }
                ForEach(filtered) { member in
                    Button {
                        toggle(member.userId)
                    } label: {
                        HStack {
                            Text(member.displayName)
                                .foregroundStyle(.primary)
                            Spacer()
                            if selected.contains(member.userId) {
                                Image(systemName: "checkmark")
                            }
                        }
                    }
                }
            }
            .overlay {
                if members.count == 1 {
                    ContentUnavailableView("Nobody else here yet", systemImage: "person.2", description: Text("Invite people to the workspace first."))
                }
            }
            .searchable(text: $search)
            .navigationTitle(selected.count > 1 ? "New group" : "New message")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Start") {
                        Task { await start() }
                    }
                    .disabled(selected.isEmpty || saving)
                }
            }
            .task { await load() }
        }
    }

    private func toggle(_ userId: UUID) {
        if selected.contains(userId) {
            selected.remove(userId)
        } else if selected.count < 19 {
            selected.insert(userId)
        }
    }

    private func load() async {
        guard let workspaceId = store.selectedId else { return }
        do {
            members = try await store.api.members(of: workspaceId, page: .init(limit: 100)).items
        } catch {
            self.error = error.userMessage
        }
    }

    private func start() async {
        guard let workspaceId = store.selectedId else { return }
        saving = true
        defer { saving = false }
        do {
            let conversation = try await store.api.createConversation(in: workspaceId, with: Array(selected))
            await store.loadConversations()
            dismiss()
            created(conversation)
        } catch {
            self.error = error.userMessage
        }
    }
}
