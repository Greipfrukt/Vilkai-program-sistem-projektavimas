//
//  Composer.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct Composer: View {
    @Binding var text: String
    let placeholder: String
    var icon = "arrow.up.circle.fill"
    let send: () -> Void

    @FocusState private var focused: Bool
    private let limit = 4000

    private var canSend: Bool {
        !text.trimmed.isEmpty && text.count <= limit
    }

    var body: some View {
        VStack(alignment: .trailing, spacing: 4) {
            HStack(alignment: .bottom, spacing: 8) {
                TextField(placeholder, text: $text, axis: .vertical)
                    .lineLimit(1...5)
                    .textFieldStyle(.roundedBorder)
                    .autocorrectionDisabled()
                    .focused($focused)
                    .onSubmit {
                        // Enter tik nuima fokusą, tai nauja eilutė rankiniu būdu
                        text += "\n"
                        focused = true
                    }
                Button(action: send) {
                    Image(systemName: icon)
                        .font(.title)
                }
                .disabled(!canSend)
            }
            if text.count > limit - 200 {
                Text("\(text.count)/\(limit)")
                    .font(.caption)
                    .foregroundStyle(text.count > limit ? Color.red : Color.secondary)
            }
        }
        .padding(.horizontal)
        .padding(.vertical, 8)
        .background(.bar)
    }
}

// rašymo laukas su redagavimo režimu
struct MessageComposer: View {
    let model: ConversationModel
    let placeholder: String
    @Binding var editing: Message?
    var parentId: UUID?

    @State private var draft = ""

    var body: some View {
        VStack(spacing: 0) {
            if editing != nil {
                HStack {
                    Label("Editing message", systemImage: "pencil")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                    Spacer()
                    Button("Cancel") {
                        editing = nil
                    }
                    .font(.footnote)
                }
                .padding(.horizontal)
                .padding(.top, 8)
                .background(.bar)
            }
            Composer(
                text: $draft,
                placeholder: placeholder,
                icon: editing == nil ? "arrow.up.circle.fill" : "checkmark.circle.fill",
                send: submit
            )
        }
        .onChange(of: editing?.id) {
            draft = editing?.text ?? ""
        }
    }

    private func submit() {
        let text = draft.trimmed
        guard let message = editing else {
            draft = ""
            Task { await model.send(text, parentId: parentId) }
            return
        }
        Task {
            if await model.edit(message, to: text) {
                editing = nil
            } else if let latest = model.message(message.id) {
                // po EDIT_CONFLICT redaguojam naujausią versiją, juodraštis lieka
                editing = latest.deleted ? nil : latest
            }
        }
    }
}
