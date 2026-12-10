//
//  ConversationView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct ConversationView: View {
    @Environment(RealtimeClient.self) private var realtime
    @Environment(WorkspaceStore.self) private var store

    let title: String
    let placeholder: String
    // nil, jei rašyti galima
    let readOnlyReason: String?

    @State private var model: ConversationModel
    @State private var draft = ""
    @State private var subscription: UUID?

    init(conversationId: UUID, title: String, placeholder: String, readOnlyReason: String? = nil, api: APIClient) {
        self.title = title
        self.placeholder = placeholder
        self.readOnlyReason = readOnlyReason
        _model = State(initialValue: ConversationModel(conversationId: conversationId, api: api))
    }

    var body: some View {
        Group {
            if model.loaded {
                MessageList(model: model)
            } else {
                ProgressView()
            }
        }
        .overlay {
            if model.loaded && model.messages.isEmpty && model.pending.isEmpty {
                ContentUnavailableView("No messages yet", systemImage: "bubble.left.and.bubble.right")
            }
        }
        .safeAreaInset(edge: .bottom) {
            if let readOnlyReason {
                Text(readOnlyReason)
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity)
                    .padding()
                    .background(.bar)
            } else {
                Composer(text: $draft, placeholder: placeholder) {
                    let text = draft.trimmed
                    draft = ""
                    Task { await model.send(text) }
                }
            }
        }
        .safeAreaInset(edge: .top) {
            if realtime.status != .online {
                Text("Connecting…")
                    .font(.caption)
                    .frame(maxWidth: .infinity)
                    .padding(4)
                    .background(.yellow.opacity(0.3))
            }
        }
        .navigationTitle(title)
        .navigationBarTitleDisplayMode(.inline)
        .task { await model.loadLatest() }
        .task(id: model.lastSeq) {
            guard model.loaded else { return }
            try? await Task.sleep(for: .milliseconds(500))
            guard !Task.isCancelled else { return }
            await model.markRead(upTo: store.conversation(model.conversationId)?.latestSeq ?? 0)
            await store.loadConversations()
        }
        .onAppear {
            subscription = realtime.subscribe { [model] event in
                model.handle(event)
            }
        }
        .onDisappear {
            if let subscription {
                realtime.unsubscribe(subscription)
            }
        }
    }
}
