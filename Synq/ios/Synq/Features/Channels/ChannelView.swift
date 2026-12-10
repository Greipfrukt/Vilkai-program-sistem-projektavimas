//
//  ChannelView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct ChannelView: View {
    let channel: Channel

    @State private var model: ConversationModel
    @State private var draft = ""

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
        .navigationTitle("# \(channel.name)")
        .navigationBarTitleDisplayMode(.inline)
        .task { await model.loadLatest() }
    }
}
