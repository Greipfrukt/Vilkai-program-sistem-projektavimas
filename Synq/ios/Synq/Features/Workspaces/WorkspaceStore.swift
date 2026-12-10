//
//  WorkspaceStore.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import Foundation
import Observation
import SynqKit

@Observable
final class WorkspaceStore {
    let api: APIClient

    private(set) var workspaces: [Workspace] = []
    private(set) var channels: [Channel] = []
    private(set) var loaded = false
    var error: String?

    private(set) var selectedId: UUID?

    var selected: Workspace? {
        workspaces.first { $0.id == selectedId }
    }

    init(api: APIClient) {
        self.api = api
        selectedId = UserDefaults.standard.string(forKey: "lastWorkspace").flatMap(UUID.init(uuidString:))
    }

    func load() async {
        do {
            let page = try await api.workspaces(page: .init(limit: 100))
            workspaces = page.items.sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
            error = nil
        } catch {
            self.error = error.userMessage
        }
        if selected == nil {
            remember(workspaces.first?.id)
        }
        loaded = true
        await loadChannels()
    }

    func select(_ id: UUID) async {
        guard id != selectedId else { return }
        remember(id)
        channels = []
        await loadChannels()
    }

    func loadChannels() async {
        guard let id = selectedId else {
            channels = []
            return
        }
        do {
            let filter = ChannelFilter(archived: false, joined: true, sort: "name")
            channels = try await api.channels(in: id, filter: filter, page: .init(limit: 100)).items
        } catch {
            self.error = error.userMessage
        }
    }

    func createWorkspace(name: String) async throws {
        let workspace = try await api.createWorkspace(name: name)
        workspaces.append(workspace)
        await select(workspace.id)
    }

    func createChannel(name: String, visibility: ChannelVisibility) async throws {
        guard let id = selectedId else { return }
        _ = try await api.createChannel(in: id, name: name, visibility: visibility)
        await loadChannels()
    }

    func join(_ channel: Channel, as userId: UUID) async throws {
        _ = try await api.addParticipant(userId, to: channel.id)
        await loadChannels()
    }

    private func remember(_ id: UUID?) {
        selectedId = id
        UserDefaults.standard.set(id?.uuidString, forKey: "lastWorkspace")
    }
}
