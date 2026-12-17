//
//  MessageList.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct MessageRights {
    var me: UUID?
    var canWrite = true
    var canModerate = false

    func canEdit(_ message: Message) -> Bool {
        canWrite && isMine(message) && message.kind == .user && !message.deleted
    }

    func canReact(_ message: Message) -> Bool {
        canWrite && message.kind == .user && !message.deleted
    }

    // savo žinutes trina autorius, kitų kanaluose – owner/admin
    func canDelete(_ message: Message) -> Bool {
        guard message.kind == .user && !message.deleted else { return false }
        return isMine(message) ? canWrite : canModerate
    }

    private func isMine(_ message: Message) -> Bool {
        message.sender.userId == me
    }
}

struct MessageList: View {
    let model: ConversationModel
    let rights: MessageRights
    let onEdit: (Message) -> Void
    let onOpenThread: (Message) -> Void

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
                        MessageRow(
                            message: message,
                            model: model,
                            rights: rights,
                            onEdit: { onEdit(message) },
                            onOpenThread: { onOpenThread(message) }
                        )
                    }
                    ForEach(model.topPending) { item in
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
            .onChange(of: model.topPending.count) {
                withAnimation { proxy.scrollTo("bottom") }
            }
        }
    }
}

struct MessageRow: View {
    let message: Message
    let model: ConversationModel
    let rights: MessageRights
    let onEdit: () -> Void
    // nil gijos viduje
    var onOpenThread: (() -> Void)?

    @State private var confirmDelete = false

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
                let reactions = model.reactions(of: message)
                if !reactions.isEmpty {
                    ReactionBar(reactions: reactions, enabled: rights.canReact(message), toggle: react)
                        .padding(.top, 4)
                }
            }
            let count = model.replyCount(of: message)
            if count > 0, let onOpenThread {
                Button(action: onOpenThread) {
                    Label(count == 1 ? "1 reply" : "\(count) replies", systemImage: "arrowshape.turn.up.left")
                        .font(.footnote.weight(.semibold))
                }
                .buttonStyle(.borderless)
                .padding(.top, 2)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .contentShape(Rectangle())
        .contextMenu { menu }
        .confirmationDialog("Delete this message?", isPresented: $confirmDelete, titleVisibility: .visible) {
            Button("Delete", role: .destructive) {
                Task { await model.delete(message) }
            }
        } message: {
            Text("Everyone will see that a message was deleted.")
        }
    }

    private func react(_ emoji: String) {
        Task { await model.toggleReaction(emoji, on: message) }
    }

    @ViewBuilder
    private var menu: some View {
        if rights.canReact(message) {
            ControlGroup {
                ForEach(Emoji.quick, id: \.self) { code in
                    Button(Emoji.glyph(code)) {
                        react(code)
                    }
                }
            }
            Menu {
                ForEach(Emoji.all, id: \.code) { item in
                    Button("\(item.glyph)  \(Emoji.name(item.code))") {
                        react(item.code)
                    }
                }
            } label: {
                Label("Add reaction", systemImage: "face.smiling")
            }
        }
        if let onOpenThread, rights.canReact(message), message.parentMessageId == nil {
            Button(action: onOpenThread) {
                Label("Reply in thread", systemImage: "arrowshape.turn.up.left")
            }
        }
        if let text = message.text, !message.deleted {
            Button {
                UIPasteboard.general.string = text
            } label: {
                Label("Copy", systemImage: "doc.on.doc")
            }
        }
        if rights.canEdit(message) {
            Button(action: onEdit) {
                Label("Edit", systemImage: "pencil")
            }
        }
        if rights.canDelete(message) {
            Button(role: .destructive) {
                confirmDelete = true
            } label: {
                Label("Delete", systemImage: "trash")
            }
        }
    }
}

struct PendingRow: View {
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
