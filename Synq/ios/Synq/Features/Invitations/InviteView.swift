//
//  InviteView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit
import UIKit

struct InviteView: View {
    @Environment(WorkspaceStore.self) private var store
    @Environment(\.dismiss) private var dismiss

    let workspace: Workspace

    @State private var email = ""
    @State private var created: CreatedInvitation?
    @State private var pending: [Invitation] = []
    @State private var busy = false
    @State private var copied = false
    @State private var error: String?

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField("Email", text: $email)
                        .keyboardType(.emailAddress)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                    Button("Create invitation") {
                        Task { await invite() }
                    }
                    .disabled(busy)
                } footer: {
                    if let error {
                        Text(error).foregroundStyle(.red)
                    } else {
                        Text("The link works only for this email and expires in 7 days.")
                    }
                }

                if let created {
                    Section("Link for \(created.email)") {
                        Text(created.link)
                            .font(.footnote)
                            .textSelection(.enabled)
                        ShareLink(item: created.link) {
                            Label("Share link", systemImage: "square.and.arrow.up")
                        }
                        Button {
                            UIPasteboard.general.string = created.link
                            copied = true
                        } label: {
                            Label(copied ? "Copied" : "Copy link", systemImage: copied ? "checkmark" : "doc.on.doc")
                        }
                        .task(id: copied) {
                            guard copied else { return }
                            try? await Task.sleep(for: .seconds(2))
                            copied = false
                        }
                    }
                }

                if !pending.isEmpty {
                    Section("Pending") {
                        ForEach(pending) { invitation in
                            VStack(alignment: .leading) {
                                Text(invitation.email)
                                Text("Expires \(invitation.expiresAtUtc.formatted(date: .abbreviated, time: .omitted))")
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                            }
                            .swipeActions {
                                Button("Revoke", role: .destructive) {
                                    Task { await revoke(invitation) }
                                }
                            }
                        }
                    }
                }
            }
            .navigationTitle("Invite people")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("Done") { dismiss() }
                }
            }
            .task { await loadPending() }
        }
    }

    private func invite() async {
        if let message = Validation.email(email) {
            error = message
            return
        }
        busy = true
        defer { busy = false }
        error = nil
        do {
            created = try await store.api.invite(email: email.trimmed, to: workspace.id)
            email = ""
            await loadPending()
        } catch {
            self.error = error.userMessage
        }
    }

    private func loadPending() async {
        if let page = try? await store.api.invitations(of: workspace.id) {
            pending = page.items.filter { $0.status == .pending }
        }
    }

    private func revoke(_ invitation: Invitation) async {
        do {
            try await store.api.revokeInvitation(invitation.id, in: workspace.id)
            pending.removeAll { $0.id == invitation.id }
            if created?.id == invitation.id { created = nil }
        } catch {
            self.error = error.userMessage
        }
    }
}
