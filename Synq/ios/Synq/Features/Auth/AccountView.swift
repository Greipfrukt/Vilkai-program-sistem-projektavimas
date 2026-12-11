//
//  AccountView.swift
//  Synq
//
//  Created by Augustinas Punis on 08/12/2026.
//

import SwiftUI
import SynqKit

struct AccountView: View {
    @Environment(SessionStore.self) private var session
    @Environment(\.dismiss) private var dismiss

    @State private var name = ""
    @State private var error: String?
    @State private var saving = false

    var body: some View {
        NavigationStack {
            Form {
                Section("Name") {
                    TextField("Display name", text: $name)
                        .textContentType(.nickname)
                    if let error {
                        Text(error)
                            .font(.footnote)
                            .foregroundStyle(.red)
                    }
                }

                Section {
                    LabeledContent("Email", value: session.user?.email ?? "")
                }

                Section {
                    Button("Sign out", role: .destructive) {
                        Task { await session.signOut() }
                    }
                }
            }
            .navigationTitle("Account")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Close") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Save") {
                        Task { await save() }
                    }
                    .disabled(saving || name.trimmed == session.user?.displayName)
                }
            }
            .onAppear {
                name = session.user?.displayName ?? ""
            }
        }
    }

    private func save() async {
        error = Validation.displayName(name)
        guard error == nil else { return }

        saving = true
        defer { saving = false }
        do {
            try await session.updateName(name.trimmed)
            dismiss()
        } catch {
            self.error = error.userMessage
        }
    }
}
