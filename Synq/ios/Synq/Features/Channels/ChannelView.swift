//
//  ChannelView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct ChannelView: View {
    @Environment(WorkspaceStore.self) private var store
    @Environment(SessionStore.self) private var session
    @Environment(\.dismiss) private var dismiss

    let channel: Channel

    @State private var name: String
    @State private var archived: Bool
    @State private var newName = ""
    @State private var renaming = false
    @State private var confirmArchive = false
    @State private var confirmLeave = false
    @State private var error: String?

    init(channel: Channel) {
        self.channel = channel
        _name = State(initialValue: channel.name)
        _archived = State(initialValue: channel.archived)
    }

    private var readOnlyReason: String? {
        if archived || store.archivedChannelIds.contains(channel.id) {
            return "This channel is archived."
        }
        if !channel.myAccess.canWrite {
            return "You can't post here."
        }
        return nil
    }

    var body: some View {
        ConversationView(
            conversationId: channel.id,
            title: "# \(name)",
            placeholder: "Message #\(name)",
            readOnlyReason: readOnlyReason,
            canModerate: channel.myAccess.canManage && readOnlyReason == nil,
            api: store.api
        )
        .toolbar {
            Menu {
                if channel.myAccess.canManage && readOnlyReason == nil {
                    Button {
                        newName = name
                        renaming = true
                    } label: {
                        Label("Rename", systemImage: "pencil")
                    }
                    Button(role: .destructive) {
                        confirmArchive = true
                    } label: {
                        Label("Archive", systemImage: "archivebox")
                    }
                }
                if channel.myAccess.isParticipant {
                    Button(role: .destructive) {
                        confirmLeave = true
                    } label: {
                        Label("Leave channel", systemImage: "rectangle.portrait.and.arrow.right")
                    }
                }
            } label: {
                Image(systemName: "ellipsis.circle")
            }
        }
        .alert("Rename channel", isPresented: $renaming) {
            TextField("Channel name", text: $newName)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
            Button("Cancel", role: .cancel) {}
            Button("Save") {
                Task { await rename() }
            }
        }
        .confirmationDialog("Archive #\(name)?", isPresented: $confirmArchive, titleVisibility: .visible) {
            Button("Archive", role: .destructive) {
                Task { await archive() }
            }
        } message: {
            Text("Nobody will be able to post here anymore. This can't be undone.")
        }
        .confirmationDialog("Leave #\(name)?", isPresented: $confirmLeave, titleVisibility: .visible) {
            Button("Leave", role: .destructive) {
                Task { await leave() }
            }
        }
        .alert("Something went wrong", isPresented: .constant(error != nil)) {
            Button("OK") { error = nil }
        } message: {
            Text(error ?? "")
        }
    }

    private func rename() async {
        let value = newName.trimmed
        guard (2...50).contains(value.count), value != name else { return }
        do {
            let updated = try await store.api.updateChannel(channel.id, .rename(value))
            name = updated.name
            await store.loadChannels()
        } catch let error as SynqError where error.code == ErrorCodes.channelNameTaken {
            self.error = "A channel with this name already exists."
        } catch {
            self.error = error.userMessage
        }
    }

    private func archive() async {
        do {
            _ = try await store.api.updateChannel(channel.id, .archive)
            archived = true
            await store.loadChannels()
        } catch {
            self.error = error.userMessage
        }
    }

    private func leave() async {
        guard let userId = session.user?.id else { return }
        store.markLeft(channel.id)
        do {
            try await store.api.removeParticipant(userId, from: channel.id)
            await store.loadChannels()
            dismiss()
        } catch {
            self.error = error.userMessage
        }
    }
}
