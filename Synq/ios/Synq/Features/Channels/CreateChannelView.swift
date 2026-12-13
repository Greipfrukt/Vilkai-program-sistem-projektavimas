//
//  CreateChannelView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct CreateChannelView: View {
    @Environment(WorkspaceStore.self) private var store
    @Environment(\.dismiss) private var dismiss

    @State private var name = ""
    @State private var visibility = ChannelVisibility.public
    @State private var error: String?
    @State private var saving = false

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField("Channel name", text: $name)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                    Picker("Visibility", selection: $visibility) {
                        Text("Public").tag(ChannelVisibility.public)
                        Text("Private").tag(ChannelVisibility.private)
                    }
                    .pickerStyle(.segmented)
                } footer: {
                    if let error {
                        Text(error).foregroundStyle(.red)
                    }
                }
            }
            .navigationTitle("New channel")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Create") {
                        Task { await save() }
                    }
                    .disabled(saving)
                }
            }
        }
    }

    private func save() async {
        let value = name.trimmed
        guard (2...50).contains(value.count) else {
            error = "Name must be 2–50 characters."
            return
        }
        saving = true
        defer { saving = false }
        do {
            try await store.createChannel(name: value, visibility: visibility)
            dismiss()
        } catch let error as SynqError where error.code == ErrorCodes.channelNameTaken {
            self.error = "A channel with this name already exists."
        } catch {
            self.error = error.userMessage
        }
    }
}
