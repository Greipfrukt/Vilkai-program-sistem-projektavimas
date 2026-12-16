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
    @Environment(SessionStore.self) private var session

    let title: String
    let placeholder: String
    // nil, jei rašyti galima
    let readOnlyReason: String?
    let canModerate: Bool

    @State private var model: ConversationModel
    @State private var editing: Message?
    @State private var thread: Message?
    @State private var subscription: UUID?

    init(
        conversationId: UUID, title: String, placeholder: String,
        readOnlyReason: String? = nil, canModerate: Bool = false, api: APIClient
    ) {
        self.title = title
        self.placeholder = placeholder
        self.readOnlyReason = readOnlyReason
        self.canModerate = canModerate
        _model = State(initialValue: ConversationModel(conversationId: conversationId, api: api))
    }

    private var rights: MessageRights {
        MessageRights(me: session.user?.id, canWrite: readOnlyReason == nil, canModerate: canModerate)
    }

    var body: some View {
        Group {
            if model.loaded {
                MessageList(
                    model: model,
                    rights: rights,
                    onEdit: { editing = $0 },
                    onOpenThread: { thread = $0 }
                )
            } else {
                ProgressView()
            }
        }
        .overlay {
            if model.loaded && model.messages.isEmpty && model.topPending.isEmpty {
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
                MessageComposer(model: model, placeholder: placeholder, editing: $editing)
            }
        }
        .sheet(item: $thread) { root in
            ThreadView(model: model, rootId: root.id, rights: rights, readOnlyReason: readOnlyReason)
        }
        .alert(
            "Something went wrong",
            isPresented: Binding(get: { model.notice != nil }, set: { if !$0 { model.notice = nil } })
        ) {
            Button("OK") {}
        } message: {
            Text(model.notice ?? "")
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
            store.openConversationId = model.conversationId
            subscription = realtime.subscribe { [model] event in
                model.handle(event)
            }
        }
        .onDisappear {
            if store.openConversationId == model.conversationId {
                store.openConversationId = nil
            }
            if let subscription {
                realtime.unsubscribe(subscription)
            }
        }
    }
}
