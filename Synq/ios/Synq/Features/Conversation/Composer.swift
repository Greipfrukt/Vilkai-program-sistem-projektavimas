//
//  Composer.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI

struct Composer: View {
    @Binding var text: String
    let placeholder: String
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
                    Image(systemName: "arrow.up.circle.fill")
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
