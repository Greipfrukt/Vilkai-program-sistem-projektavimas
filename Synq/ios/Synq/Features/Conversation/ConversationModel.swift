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
        var parentId: UUID?
        var failed = false
    }

    let conversationId: UUID
    private let api: APIClient

    private(set) var messages: [Message] = []
    private(set) var pending: [Pending] = []
    private(set) var hasMore = false
    private(set) var loaded = false
    var error: String?
    // veiksmų klaidos (redagavimas, trynimas), jas rodom vartotojui
    var notice: String?

    // reakcijos, pasikeitusios po žinutės užkrovimo (Message laukai nekeičiami)
    private var reactionUpdates: [UUID: [Reaction]] = [:]

    // atidaryta gija
    private(set) var threadRootId: UUID?
    private(set) var replies: [Message] = []
    private(set) var repliesLoaded = false
    // atsakymai, atėję po žinutės užkrovimo
    private var replyCounts: [UUID: Int] = [:]
    private var lastReplyAt: [UUID: Date] = [:]

    // didžiausias seq be tarpų, įskaitant gijų atsakymus
    private(set) var lastSeq: Int64 = 0
    private var lastRead: Int64 = 0
    private var loadingOlder = false
    private var catchingUp = false
    private var catchUpAgain = false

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

    var topPending: [Pending] {
        pending.filter { $0.parentId == nil }
    }

    var threadPending: [Pending] {
        pending.filter { $0.parentId != nil && $0.parentId == threadRootId }
    }

    func send(_ text: String, parentId: UUID? = nil) async {
        let item = Pending(id: UUID(), text: text, parentId: parentId)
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
            let message = try await api.send(SendMessageRequest(clientRequestId: id, text: item.text, parentMessageId: item.parentId), to: conversationId)
            apply(message)
        } catch {
            if let index = pending.firstIndex(where: { $0.id == id }) {
                pending[index].failed = true
            }
            self.error = error.userMessage
        }
    }

    func edit(_ message: Message, to text: String) async -> Bool {
        do {
            apply(try await api.editMessage(message.id, text: text, expectedEditVersion: message.editVersion))
            return true
        } catch let error as SynqError where error.code == "EDIT_CONFLICT" {
            await refresh(message.id)
            notice = "This message was changed in the meantime. Check it and try again."
        } catch {
            notice = error.userMessage
        }
        return false
    }

    func delete(_ message: Message) async {
        do {
            try await api.deleteMessage(message.id)
            await refresh(message.id)
        } catch {
            notice = error.userMessage
        }
    }

    func reactions(of message: Message) -> [Reaction] {
        reactionUpdates[message.id] ?? message.reactions.map { Reaction($0) }
    }

    func toggleReaction(_ emoji: String, on message: Message) async {
        let before = reactions(of: message)
        let mine = before.contains { $0.emoji == emoji && $0.mine }
        reactionUpdates[message.id] = Reaction.toggled(before, emoji, add: !mine)
        do {
            if mine {
                try await api.removeReaction(emoji, from: message.id)
            } else {
                try await api.addReaction(emoji, to: message.id)
            }
        } catch {
            reactionUpdates[message.id] = before
            notice = error.userMessage
        }
    }

    func replyCount(of message: Message) -> Int {
        replyCounts[message.id] ?? message.replyCount
    }

    func openThread(_ rootId: UUID) async {
        threadRootId = rootId
        replies = []
        repliesLoaded = false
        var items: [Message] = []
        var afterSeq: Int64?
        do {
            while true {
                let slice = try await api.replies(to: rootId, afterSeq: afterSeq, limit: 100)
                items += slice.items
                guard slice.hasMore, let last = slice.items.last else { break }
                afterSeq = last.seq
            }
        } catch {
            notice = error.userMessage
        }
        guard threadRootId == rootId else { return }
        // kol krovėm, galėjo ateiti nauji per WebSocket
        for reply in replies where !items.contains(where: { $0.id == reply.id }) {
            items.append(reply)
        }
        replies = items.sorted { $0.seq < $1.seq }
        repliesLoaded = true
    }

    func closeThread() {
        threadRootId = nil
        replies = []
        repliesLoaded = false
    }

    private func addReply(_ reply: Message) {
        guard let parentId = reply.parentMessageId else { return }
        if let root = messages.first(where: { $0.id == parentId }) {
            // jau įskaičiuotas į replyCount, jei ne naujesnis už lastReplyAtUtc
            let last = lastReplyAt[parentId] ?? root.lastReplyAtUtc
            if last.map({ reply.createdAtUtc > $0 }) ?? true {
                replyCounts[parentId] = replyCount(of: root) + 1
                lastReplyAt[parentId] = reply.createdAtUtc
            }
        }
        if parentId == threadRootId && !replies.contains(where: { $0.id == reply.id }) {
            replies.append(reply)
            replies.sort { $0.seq < $1.seq }
        }
    }

    func message(_ id: UUID) -> Message? {
        messages.first(where: { $0.id == id }) ?? replies.first(where: { $0.id == id })
    }

    private func forgetUpdates(_ messageId: UUID) {
        reactionUpdates[messageId] = nil
        replyCounts[messageId] = nil
        lastReplyAt[messageId] = nil
    }

    private func refresh(_ messageId: UUID) async {
        guard let message = try? await api.message(messageId) else { return }
        forgetUpdates(messageId)
        if let index = messages.firstIndex(where: { $0.id == messageId }) {
            messages[index] = message
        }
        if let index = replies.firstIndex(where: { $0.id == messageId }) {
            replies[index] = message
        }
    }

    func apply(_ message: Message) {
        guard message.conversationId == conversationId else { return }
        pending.removeAll { $0.id == message.clientRequestId }

        if let index = messages.firstIndex(where: { $0.id == message.id }) {
            if message.editVersion >= messages[index].editVersion {
                forgetUpdates(message.id)
                messages[index] = message
            }
            return
        }
        if let index = replies.firstIndex(where: { $0.id == message.id }) {
            if message.editVersion >= replies[index].editVersion {
                forgetUpdates(message.id)
                replies[index] = message
            }
            return
        }
        if message.seq <= lastSeq {
            return
        }
        if message.seq > lastSeq + 1 && loaded {
            // praleidom žinučių, pasivejam per REST
            Task { await catchUp() }
            return
        }
        lastSeq = message.seq
        if message.parentMessageId == nil {
            messages.append(message)
        } else {
            addReply(message)
        }
    }

    func handle(_ event: RealtimeClient.Event) {
        switch event {
        case .message(let message):
            apply(message)
        case .deleted(let conversationId, let messageId):
            guard conversationId == self.conversationId else { return }
            Task { await refresh(messageId) }
        case .reactions(let conversationId, let messageId, let reactions):
            guard conversationId == self.conversationId else { return }
            reactionUpdates[messageId] = reactions.map { Reaction($0) }
        case .resync:
            Task { await catchUp() }
        default:
            break
        }
    }

    func markRead(upTo latestSeq: Int64) async {
        let seq = max(lastSeq, latestSeq)
        guard seq > lastRead else { return }
        if (try? await api.markRead(conversationId, upTo: seq)) != nil {
            lastRead = seq
        }
    }

    func catchUp() async {
        guard loaded else { return }
        guard !catchingUp else {
            // jau vejamės, bet atėjo naujas tarpas, tad reikės dar vieno praėjimo
            catchUpAgain = true
            return
        }
        catchingUp = true
        defer { catchingUp = false }
        repeat {
            catchUpAgain = false
            do {
                var hasMore = true
                while hasMore {
                    let slice = try await api.history(of: conversationId, .after(seq: lastSeq), limit: 100, thread: .all)
                    for message in slice.items {
                        lastSeq = max(lastSeq, message.seq)
                        pending.removeAll { $0.id == message.clientRequestId }
                        if message.parentMessageId != nil {
                            addReply(message)
                        } else if !messages.contains(where: { $0.id == message.id }) {
                            messages.append(message)
                        }
                    }
                    hasMore = slice.hasMore && !slice.items.isEmpty
                }
                messages.sort { $0.seq < $1.seq }
            } catch {
                self.error = error.userMessage
                return
            }
        } while catchUpAgain
    }
}
