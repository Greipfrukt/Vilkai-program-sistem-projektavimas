//
//  MessageList.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct MessageList: View {
    let model: ConversationModel

    var body: some View {
        ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 12) {
                    if model.hasMore {
                        ProgressView()
                            .frame(maxWidth: .infinity)
                            .onAppear {
                                Task { await model.loadOlder() }
                            }
                    }
                    ForEach(model.messages) { message in
                        MessageRow(message: message)
                    }
                    ForEach(model.pending) { item in
                        PendingRow(item: item) {
                            Task { await model.retry(item.id) }
                        }
                    }
                    Color.clear
                        .frame(height: 1)
                        .id("bottom")
                }
                .padding()
            }
            .defaultScrollAnchor(.bottom)
            .onChange(of: model.messages.last?.id) {
                withAnimation { proxy.scrollTo("bottom") }
            }
            .onChange(of: model.pending.count) {
                withAnimation { proxy.scrollTo("bottom") }
            }
        }
    }
}

private struct MessageRow: View {
    let message: Message

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack(alignment: .firstTextBaseline, spacing: 6) {
                Text(message.sender.displayName)
                    .font(.subheadline.bold())
                Text(message.createdAtUtc, style: .time)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                if message.editedAtUtc != nil && !message.deleted {
                    Text("(edited)")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            }
            if message.deleted {
                Text("Message deleted")
                    .italic()
                    .foregroundStyle(.secondary)
            } else {
                Text(message.text ?? "")
                    .textSelection(.enabled)
            }
        }
    }
}

private struct PendingRow: View {
    let item: ConversationModel.Pending
    let retry: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(item.text)
                .foregroundStyle(.secondary)
            if item.failed {
                Button("Not sent. Tap to retry", action: retry)
                    .font(.caption)
                    .foregroundStyle(.red)
            } else {
                Text("Sending…")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
        }
    }
}
