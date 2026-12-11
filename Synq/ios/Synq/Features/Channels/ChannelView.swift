//
//  ChannelView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct ChannelView: View {
    @Environment(RealtimeClient.self) private var realtime

    let channel: Channel

    @State private var model: ConversationModel
    @State private var draft = ""
    @State private var subscription: UUID?

    init(channel: Channel, api: APIClient) {
        self.channel = channel
        _model = State(initialValue: ConversationModel(conversationId: channel.id, api: api))
    }

    private var canWrite: Bool {
        !channel.archived && channel.myAccess.canWrite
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
            if canWrite {
                Composer(text: $draft, placeholder: "Message #\(channel.name)") {
                    let text = draft.trimmed
                    draft = ""
                    Task { await model.send(text) }
                }
            } else {
                Text(channel.archived ? "This channel is archived." : "You can't post here.")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity)
                    .padding()
                    .background(.bar)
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
        .navigationTitle("# \(channel.name)")
        .navigationBarTitleDisplayMode(.inline)
        .task { await model.loadLatest() }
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
