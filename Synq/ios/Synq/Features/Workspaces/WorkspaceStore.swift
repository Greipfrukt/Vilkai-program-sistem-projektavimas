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
    private(set) var conversations: [Conversation] = []
    private(set) var archivedChannelIds: Set<UUID> = []
    private(set) var online: Set<UUID> = []
    var openConversationId: UUID?
    // iš kur išėjom patys, kad access.revoked nerodytų pranešimo
    private var leftIds: Set<UUID> = []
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
            if selected == nil {
                remember(workspaces.first?.id)
            }
        } catch {
            self.error = error.userMessage
        }
        loaded = true
        await loadChannels()
        await loadConversations()
        await loadPresence()
    }

    func select(_ id: UUID) async {
        guard id != selectedId else { return }
        remember(id)
        channels = []
        conversations = []
        online = []
        await loadChannels()
        await loadConversations()
        await loadPresence()
    }

    func loadChannels() async {
        guard let id = selectedId else {
            channels = []
            return
        }
        do {
            let filter = ChannelFilter(archived: false, joined: true, sort: "name")
            let items = try await api.channels(in: id, filter: filter, page: .init(limit: 100)).items
            // kol laukėm, galėjo persijungti į kitą workspace
            guard id == selectedId else { return }
            channels = items
        } catch {
            guard id == selectedId else { return }
            self.error = error.userMessage
        }
    }

    func loadConversations() async {
        guard let id = selectedId else {
            conversations = []
            return
        }
        if let page = try? await api.conversations(in: id, page: .init(limit: 100)), id == selectedId {
            conversations = page.items
        }
    }

    func loadPresence() async {
        guard let id = selectedId, let list = try? await api.presence(in: id), id == selectedId else { return }
        online = Set(list.filter { $0.status == .online }.map(\.userId))
    }

    func markLeft(_ id: UUID) {
        leftIds.insert(id)
    }

    func revokeAffectsScreen(scope: String, id: UUID) -> Bool {
        guard !leftIds.contains(id) else { return false }
        return scope == "WORKSPACE" ? id == selectedId : id == openConversationId
    }

    func conversation(_ id: UUID) -> Conversation? {
        conversations.first { $0.id == id }
    }

    func handle(_ event: RealtimeClient.Event) {
        switch event {
        case .message, .readCursor:
            refresh(channels: false)
        case .conversationCreated, .resync:
            refresh(channels: true)
        case .accessRevoked:
            Task { await load() }
        case .channelUpdated(let channelId, let archived):
            if archived { archivedChannelIds.insert(channelId) }
            refresh(channels: true)
        case .presence(let presence):
            if presence.status == .online {
                online.insert(presence.userId)
            } else {
                online.remove(presence.userId)
            }
        default:
            break
        }
    }

    private var refreshTask: Task<Void, Never>?
    private var refreshChannels = false

    // keli įvykiai iš eilės -> viena užklausa
    private func refresh(channels: Bool) {
        refreshChannels = refreshChannels || channels
        refreshTask?.cancel()
        refreshTask = Task {
            try? await Task.sleep(for: .milliseconds(300))
            guard !Task.isCancelled else { return }
            if refreshChannels {
                refreshChannels = false
                await loadChannels()
            }
            await loadConversations()
        }
    }

    func joined(_ workspaceId: UUID) async {
        await load()
        await select(workspaceId)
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
