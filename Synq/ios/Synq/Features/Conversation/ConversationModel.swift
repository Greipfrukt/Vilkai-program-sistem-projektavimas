//
//  ConversationModel.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import Foundation
import Observation
import SynqKit

@Observable
final class ConversationModel {
    struct Pending: Identifiable {
        let id: UUID
        let text: String
        var failed = false
    }

    let conversationId: UUID
    private let api: APIClient

    private(set) var messages: [Message] = []
    private(set) var pending: [Pending] = []
    private(set) var hasMore = false
    private(set) var loaded = false
    var error: String?

    // didžiausias seq be tarpų, įskaitant gijų atsakymus
    private var lastSeq: Int64 = 0
    private var loadingOlder = false

    init(conversationId: UUID, api: APIClient) {
        self.conversationId = conversationId
        self.api = api
    }

    func loadLatest() async {
        do {
            let slice = try await api.history(of: conversationId)
            messages = slice.items
            hasMore = slice.hasMore
            lastSeq = max(lastSeq, slice.items.last?.seq ?? 0)
            error = nil
        } catch {
            self.error = error.userMessage
        }
        loaded = true
    }

    func loadOlder() async {
        guard hasMore, !loadingOlder, let first = messages.first else { return }
        loadingOlder = true
        defer { loadingOlder = false }
        do {
            let slice = try await api.history(of: conversationId, .before(seq: first.seq))
            messages.insert(contentsOf: slice.items, at: 0)
            hasMore = slice.hasMore
        } catch {
            self.error = error.userMessage
        }
    }

    func send(_ text: String) async {
        let item = Pending(id: UUID(), text: text)
        pending.append(item)
        await deliver(item.id)
    }

    func retry(_ id: UUID) async {
        guard let index = pending.firstIndex(where: { $0.id == id }) else { return }
        pending[index].failed = false
        await deliver(id)
    }

    private func deliver(_ id: UUID) async {
        guard let item = pending.first(where: { $0.id == id }) else { return }
        do {
            // tas pats clientRequestId kartojant, serveris dublio nesukurs
            let message = try await api.send(SendMessageRequest(clientRequestId: id, text: item.text), to: conversationId)
            apply(message)
        } catch {
            if let index = pending.firstIndex(where: { $0.id == id }) {
                pending[index].failed = true
            }
            self.error = error.userMessage
        }
    }

    func apply(_ message: Message) {
        guard message.conversationId == conversationId else { return }
        pending.removeAll { $0.id == message.clientRequestId }

        if let index = messages.firstIndex(where: { $0.id == message.id }) {
            if message.editVersion >= messages[index].editVersion {
                messages[index] = message
            }
            return
        }
        if message.seq <= lastSeq {
            return
        }
        lastSeq = message.seq
        if message.parentMessageId == nil {
            messages.append(message)
        }
    }
}
