//
//  LoginView.swift
//  Synq
//
//  Created by Augustinas Punis on 08/12/2026.
//

import SwiftUI

struct LoginView: View {
    @Environment(SessionStore.self) private var session

    @State private var email = ""
    @State private var password = ""
    @State private var error: String?
    @State private var busy = false

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField("Email", text: $email)
                        .textContentType(.username)
                        .keyboardType(.emailAddress)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                    SecureField("Password", text: $password)
                        .textContentType(.password)
                }

                if let error {
                    Text(error)
                        .foregroundStyle(.red)
                } else if session.expired {
                    Text("Your session has expired. Please sign in again.")
                        .foregroundStyle(.secondary)
                }

                Section {
                    Button {
                        Task { await submit() }
                    } label: {
                        if busy {
                            ProgressView()
                        } else {
                            Text("Sign in")
                        }
                    }
                    .frame(maxWidth: .infinity)
                    .disabled(busy)
                }

                Section {
                    NavigationLink("Create an account") {
                        RegisterView()
                    }
                }
            }
            .navigationTitle("Synq")
            .onSubmit { Task { await submit() } }
        }
    }

    private func submit() async {
        guard !busy else { return }
        error = Validation.email(email) ?? (password.isEmpty ? "Enter your password." : nil)
        guard error == nil else { return }

        busy = true
        defer { busy = false }
        do {
            try await session.signIn(email: email.trimmed, password: password)
        } catch {
            self.error = error.userMessage
        }
    }
}
