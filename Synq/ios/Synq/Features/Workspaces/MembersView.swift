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
    @Environment(SessionStore.self) private var session

    let workspace: Workspace

    @State private var members: [Member] = []
    @State private var search = ""
    @State private var loaded = false
    @State private var error: String?
    @State private var transferTo: Member?
    @State private var removing: Member?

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
                    if hasActions(member) {
                        Menu {
                            actions(for: member)
                        } label: {
                            Image(systemName: "ellipsis.circle")
                                .padding(.leading, 8)
                        }
                    }
                }
                .swipeActions {
                    if canRemove(member) {
                        Button("Remove", role: .destructive) {
                            removing = member
                        }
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
        .confirmationDialog(
            "Remove \(removing?.displayName ?? "") from the workspace?",
            isPresented: Binding(get: { removing != nil }, set: { if !$0 { removing = nil } }),
            titleVisibility: .visible
        ) {
            Button("Remove", role: .destructive) {
                if let member = removing {
                    Task { await remove(member) }
                }
            }
        } message: {
            Text("They will lose access to all channels and messages here.")
        }
        .confirmationDialog(
            "Make \(transferTo?.displayName ?? "") the owner?",
            isPresented: Binding(get: { transferTo != nil }, set: { if !$0 { transferTo = nil } }),
            titleVisibility: .visible
        ) {
            Button("Transfer ownership", role: .destructive) {
                if let member = transferTo {
                    Task { await transfer(to: member) }
                }
            }
        } message: {
            Text("You will become an admin.")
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

    private var myRole: WorkspaceRole {
        store.workspaces.first { $0.id == workspace.id }?.myRole ?? workspace.myRole
    }

    private func hasActions(_ member: Member) -> Bool {
        (myRole == .owner && member.userId != session.user?.id) || canRemove(member)
    }

    private func canRemove(_ member: Member) -> Bool {
        guard member.userId != session.user?.id, member.role != .owner else { return false }
        return myRole == .owner || (myRole == .administrator && member.role == .member)
    }

    @ViewBuilder
    private func actions(for member: Member) -> some View {
        if myRole == .owner && member.userId != session.user?.id {
            if member.role == .member {
                Button("Make admin") {
                    Task { await setRole(of: member, to: .administrator) }
                }
            } else if member.role == .administrator {
                Button("Make member") {
                    Task { await setRole(of: member, to: .member) }
                }
            }
            Button("Transfer ownership") {
                transferTo = member
            }
        }
        if canRemove(member) {
            Button("Remove from workspace", role: .destructive) {
                removing = member
            }
        }
    }

    private func setRole(of member: Member, to role: WorkspaceRole) async {
        do {
            _ = try await store.api.changeRole(of: member.userId, in: workspace.id, to: role)
            await load()
        } catch {
            self.error = error.userMessage
        }
    }

    private func remove(_ member: Member) async {
        do {
            try await store.api.removeMember(member.userId, from: workspace.id)
            await load()
            await store.load()
        } catch {
            self.error = error.userMessage
        }
    }

    private func transfer(to member: Member) async {
        do {
            _ = try await store.api.transferOwnership(of: workspace.id, to: member.userId)
            await store.load()
            await load()
        } catch {
            self.error = error.userMessage
        }
    }
}
