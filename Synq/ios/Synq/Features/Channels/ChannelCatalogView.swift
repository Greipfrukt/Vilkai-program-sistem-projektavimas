//
//  ChannelCatalogView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct ChannelCatalogView: View {
    @Environment(WorkspaceStore.self) private var store
    @Environment(SessionStore.self) private var session

    let workspaceId: UUID

    @State private var channels: [Channel] = []
    @State private var search = ""
    @State private var loaded = false
    @State private var joining: UUID?
    @State private var error: String?

    var body: some View {
        List {
            if let error {
                Text(error).foregroundStyle(.red)
            }
            ForEach(channels) { channel in
                HStack {
                    VStack(alignment: .leading) {
                        Text("# \(channel.name)")
                        Text("\(channel.participantCount) members")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                    Spacer()
                    if joining == channel.id {
                        ProgressView()
                    } else {
                        Button("Join") {
                            Task { await join(channel) }
                        }
                        .buttonStyle(.bordered)
                        .disabled(joining != nil)
                    }
                }
            }
        }
        .overlay {
            if loaded && channels.isEmpty && error == nil {
                ContentUnavailableView("No channels to join", systemImage: "number")
            }
        }
        .navigationTitle("Browse channels")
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
        let filter = ChannelFilter(visibility: .public, archived: false, joined: false, q: search.trimmed.isEmpty ? nil : search.trimmed, sort: "name")
        do {
            channels = try await store.api.channels(in: workspaceId, filter: filter, page: .init(limit: 100)).items
            error = nil
        } catch {
            self.error = error.userMessage
        }
        loaded = true
    }

    private func join(_ channel: Channel) async {
        guard let userId = session.user?.id else { return }
        joining = channel.id
        defer { joining = nil }
        do {
            try await store.join(channel, as: userId)
            channels.removeAll { $0.id == channel.id }
        } catch {
            self.error = error.userMessage
        }
    }
}
