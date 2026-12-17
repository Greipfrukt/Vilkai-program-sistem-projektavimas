//
//  RealtimeClient.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import Foundation
import Observation
import SynqKit

@Observable
final class RealtimeClient {
    enum Status {
        case offline
        case connecting
        case online
    }

    enum Event {
        case message(Message)
        case deleted(conversationId: UUID, messageId: UUID)
        case reactions(conversationId: UUID, messageId: UUID, reactions: [ReactionSummary])
        case readCursor
        case conversationCreated
        case channelUpdated(channelId: UUID, archived: Bool)
        case presence(Presence)
        case accessRevoked(scope: String, id: UUID)
        // po prisijungimo ar resync.required reikia pasivyti per REST
        case resync
    }

    private(set) var status: Status = .offline
    var onSignInRequired: (() -> Void)?

    private let baseURL: URL
    private var socket: URLSessionWebSocketTask?
    private var workspaceId: UUID?
    private var paused = false
    private var attempt = 0
    private var heartbeat: Task<Void, Never>?
    private var listeners: [UUID: (Event) -> Void] = [:]

    init(baseURL: URL) {
        self.baseURL = baseURL
    }

    func start(workspaceId: UUID) {
        self.workspaceId = workspaceId
        if socket == nil {
            open()
        } else {
            select()
        }
    }

    func stop() {
        workspaceId = nil
        close()
    }

    // programėlė fone
    func pause() {
        paused = true
        close()
    }

    func resume() {
        paused = false
        if socket == nil { open() }
    }

    func subscribe(_ handler: @escaping (Event) -> Void) -> UUID {
        let id = UUID()
        listeners[id] = handler
        return id
    }

    func unsubscribe(_ id: UUID) {
        listeners[id] = nil
    }

    private func open() {
        guard workspaceId != nil, !paused else { return }

        var components = URLComponents(url: baseURL, resolvingAgainstBaseURL: false)!
        components.scheme = baseURL.scheme == "https" ? "wss" : "ws"
        components.path = "/api/v1/ws"

        var request = URLRequest(url: components.url!)
        // native app Origin nesiunčia, gateway be jo atmeta
        request.setValue(baseURL.absoluteString.trimmingCharacters(in: CharacterSet(charactersIn: "/")), forHTTPHeaderField: "Origin")
        let cookies = HTTPCookieStorage.shared.cookies(for: baseURL.appending(path: "api/v1/ws")) ?? []
        for (name, value) in HTTPCookie.requestHeaderFields(with: cookies) {
            request.setValue(value, forHTTPHeaderField: name)
        }

        let socket = URLSession.shared.webSocketTask(with: request)
        self.socket = socket
        status = .connecting
        socket.resume()
        Task { await receive(socket) }
    }

    private func close() {
        heartbeat?.cancel()
        heartbeat = nil
        socket?.cancel(with: .normalClosure, reason: nil)
        socket = nil
        status = .offline
    }

    private func receive(_ socket: URLSessionWebSocketTask) async {
        while true {
            do {
                let message = try await socket.receive()
                guard socket === self.socket else { return }
                if case .string(let text) = message {
                    handle(text)
                }
            } catch {
                guard socket === self.socket else { return }
                // pasibaigusi sesija: gateway atmeta upgrade su HTTP 401, close kodo nėra
                let status = (socket.response as? HTTPURLResponse)?.statusCode
                closed(code: status == 401 ? 4001 : socket.closeCode.rawValue)
                return
            }
        }
    }

    private func closed(code: Int) {
        heartbeat?.cancel()
        heartbeat = nil
        socket = nil
        status = .offline
        guard workspaceId != nil, !paused else { return }

        switch code {
        case 1000:
            return
        case 4001:
            workspaceId = nil
            onSignInRequired?()
        case 4003:
            if let workspaceId {
                emit(.accessRevoked(scope: "WORKSPACE", id: workspaceId))
            }
            workspaceId = nil
        case 1001, 1012:
            reconnect(after: 0)
        case 4029:
            reconnect(after: 10)
        default:
            let delays = [0.5, 1, 2, 4, 8]
            let delay = delays[min(attempt, delays.count - 1)] * Double.random(in: 0.8...1.2)
            attempt += 1
            reconnect(after: delay)
        }
    }

    private func reconnect(after seconds: Double) {
        Task {
            try? await Task.sleep(for: .seconds(seconds))
            if socket == nil { open() }
        }
    }

    private func handle(_ text: String) {
        let data = Data(text.utf8)
        let decoder = SynqJSON.decoder()
        guard let type = try? decoder.decode(FrameType.self, from: data).type else { return }

        switch type {
        case "session.ready":
            attempt = 0
            select()
            startHeartbeat()
        case "workspace.selected":
            status = .online
            emit(.resync)
        case "message.created", "message.updated":
            if let frame = try? decoder.decode(Frame<Message>.self, from: data) {
                emit(.message(frame.payload))
            }
        case "message.deleted":
            if let frame = try? decoder.decode(Frame<Deleted>.self, from: data) {
                emit(.deleted(conversationId: frame.payload.conversationId, messageId: frame.payload.messageId))
            }
        case "reaction.changed":
            if let frame = try? decoder.decode(Frame<ReactionChanged>.self, from: data) {
                let payload = frame.payload
                emit(.reactions(conversationId: payload.conversationId, messageId: payload.messageId, reactions: payload.reactions))
            }
        case "read-cursor.updated":
            emit(.readCursor)
        case "conversation.created":
            emit(.conversationCreated)
        case "channel.updated":
            if let frame = try? decoder.decode(Frame<ChannelUpdated>.self, from: data) {
                emit(.channelUpdated(channelId: frame.payload.channelId, archived: frame.payload.archived))
            }
        case "presence.changed":
            if let frame = try? decoder.decode(Frame<Presence>.self, from: data) {
                emit(.presence(frame.payload))
            }
        case "access.revoked":
            if let frame = try? decoder.decode(Frame<Revoked>.self, from: data) {
                emit(.accessRevoked(scope: frame.payload.scope, id: frame.payload.id))
            }
        case "resync.required":
            emit(.resync)
        default:
            break
        }
    }

    private func emit(_ event: Event) {
        for listener in listeners.values {
            listener(event)
        }
    }

    private func select() {
        guard let workspaceId else { return }
        send(#"{"type":"workspace.select","payload":{"workspaceId":"\#(workspaceId.uuidString.lowercased())"}}"#)
    }

    private func startHeartbeat() {
        heartbeat?.cancel()
        heartbeat = Task {
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(10))
                guard !Task.isCancelled else { return }
                send(#"{"type":"heartbeat","payload":{}}"#)
            }
        }
    }

    private func send(_ text: String) {
        socket?.send(.string(text)) { _ in }
    }
}

private struct FrameType: Decodable {
    let type: String
}

private struct Frame<Payload: Decodable>: Decodable {
    let payload: Payload
}

private struct Deleted: Decodable {
    let conversationId: UUID
    let messageId: UUID
}

private struct ReactionChanged: Decodable {
    let conversationId: UUID
    let messageId: UUID
    let reactions: [ReactionSummary]
}

private struct Revoked: Decodable {
    let scope: String
    let id: UUID
}

private struct ChannelUpdated: Decodable {
    let channelId: UUID
    let archived: Bool
}
