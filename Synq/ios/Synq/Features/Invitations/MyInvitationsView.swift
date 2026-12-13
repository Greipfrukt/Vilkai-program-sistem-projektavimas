//
//  MyInvitationsView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct MyInvitationsView: View {
    @Environment(WorkspaceStore.self) private var store
    @Environment(\.dismiss) private var dismiss

    @State private var invitations: [Invitation] = []
    @State private var link = ""
    @State private var loaded = false
    @State private var busy = false
    @State private var error: String?

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField("Paste invitation link", text: $link)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                        .keyboardType(.URL)
                    Button("Join") {
                        Task { await joinWithLink() }
                    }
                    .disabled(link.trimmed.isEmpty || busy)
                } header: {
                    Text("Invitation link")
                }

                Section("Pending invitations") {
                    if loaded && invitations.isEmpty {
                        Text("No pending invitations")
                            .foregroundStyle(.secondary)
                    }
                    ForEach(invitations) { invitation in
                        HStack {
                            VStack(alignment: .leading) {
                                Text(invitation.workspaceName)
                                Text("From \(invitation.invitedBy.displayName)")
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                            }
                            Spacer()
                            Button("Accept") {
                                Task { await join(invitation.workspaceId, with: .id(invitation.id)) }
                            }
                            .buttonStyle(.borderedProminent)
                            .disabled(busy)
                        }
                    }
                }

                if let error {
                    Text(error).foregroundStyle(.red)
                }
            }
            .navigationTitle("Invitations")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Close") { dismiss() }
                }
            }
            .task { await load() }
        }
    }

    private func load() async {
        do {
            invitations = try await store.api.myInvitations().items.filter { $0.status == .pending }
        } catch {
            self.error = error.userMessage
        }
        loaded = true
    }

    private func joinWithLink() async {
        // tinka ir visa nuoroda, ir vien tokenas
        let token = String(link.trimmed.split(separator: "/").last ?? "")
        guard !token.isEmpty else { return }
        busy = true
        defer { busy = false }
        do {
            let preview = try await store.api.previewInvitation(token: token)
            await join(preview.workspaceId, with: .token(token))
        } catch {
            self.error = error.userMessage
        }
    }

    private func join(_ workspaceId: UUID, with request: JoinWorkspaceRequest) async {
        busy = true
        defer { busy = false }
        error = nil
        for attempt in 1...3 {
            do {
                _ = try await store.api.join(workspaceId, with: request)
                await store.joined(workspaceId)
                dismiss()
                return
            } catch let error as SynqError where error.code == ErrorCodes.alreadyMember {
                await store.joined(workspaceId)
                dismiss()
                return
            } catch let error as SynqError where error.status == 503 && attempt < 3 {
                // ką tik užsiregistravus workspace servisas dar gali nežinoti vartotojo
                try? await Task.sleep(for: .seconds(1))
            } catch {
                self.error = error.userMessage
                return
            }
        }
    }
}
