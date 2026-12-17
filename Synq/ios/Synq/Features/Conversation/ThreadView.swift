//
//  ThreadView.swift
//  Synq
//
//  Created by Augustinas Punis on 17/12/2026.
//

import SwiftUI
import SynqKit

struct ThreadView: View {
    @Environment(\.dismiss) private var dismiss

    let model: ConversationModel
    let rootId: UUID
    let rights: MessageRights
    let readOnlyReason: String?

    @State private var editing: Message?

    private var root: Message? {
        model.messages.first { $0.id == rootId }
    }

    var body: some View {
        NavigationStack {
            ScrollViewReader { proxy in
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 12) {
                        if let root {
                            MessageRow(message: root, model: model, rights: rights, onEdit: { editing = root })
                            let count = model.replyCount(of: root)
                            HStack {
                                Text(count == 1 ? "1 reply" : "\(count) replies")
                                    .font(.footnote)
                                    .foregroundStyle(.secondary)
                                VStack { Divider() }
                            }
                        }
                        if !model.repliesLoaded {
                            ProgressView()
                                .frame(maxWidth: .infinity)
                        }
                        ForEach(model.replies) { reply in
                            MessageRow(message: reply, model: model, rights: rights, onEdit: { editing = reply })
                        }
                        ForEach(model.threadPending) { item in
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
                .onChange(of: model.replies.count) {
                    withAnimation { proxy.scrollTo("bottom") }
                }
                .onChange(of: model.threadPending.count) {
                    withAnimation { proxy.scrollTo("bottom") }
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
                } else if root?.deleted == false {
                    MessageComposer(model: model, placeholder: "Reply…", editing: $editing, parentId: rootId)
                }
            }
            .alert(
                "Something went wrong",
                isPresented: Binding(get: { model.notice != nil }, set: { if !$0 { model.notice = nil } })
            ) {
                Button("OK") {}
            } message: {
                Text(model.notice ?? "")
            }
            .navigationTitle("Thread")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("Done") { dismiss() }
                }
            }
        }
        .task { await model.openThread(rootId) }
        .onDisappear { model.closeThread() }
    }
}
