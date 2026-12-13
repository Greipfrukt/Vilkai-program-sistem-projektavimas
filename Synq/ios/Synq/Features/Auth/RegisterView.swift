//
//  RegisterView.swift
//  Synq
//
//  Created by Augustinas Punis on 08/12/2026.
//

import SwiftUI
import SynqKit

struct RegisterView: View {
    @Environment(SessionStore.self) private var session

    @State private var email = ""
    @State private var name = ""
    @State private var password = ""
    @State private var errors: [String: String] = [:]
    @State private var formError: String?
    @State private var busy = false

    var body: some View {
        Form {
            Section {
                TextField("Email", text: $email)
                    .textContentType(.username)
                    .keyboardType(.emailAddress)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                fieldError("email")

                TextField("Name", text: $name)
                    .textContentType(.nickname)
                fieldError("displayName")

                SecureField("Password", text: $password)
                    .textContentType(.newPassword)
                fieldError("password")
            } footer: {
                Text("Password must be at least 8 characters.")
            }

            if let formError {
                Text(formError)
                    .foregroundStyle(.red)
            }

            Section {
                Button {
                    Task { await submit() }
                } label: {
                    if busy {
                        ProgressView()
                    } else {
                        Text("Create account")
                    }
                }
                .frame(maxWidth: .infinity)
                .disabled(busy)
            }
        }
        .navigationTitle("Create account")
        .onSubmit { Task { await submit() } }
    }

    @ViewBuilder
    private func fieldError(_ field: String) -> some View {
        if let message = errors[field] {
            Text(message)
                .font(.footnote)
                .foregroundStyle(.red)
        }
    }

    private func submit() async {
        guard !busy else { return }
        formError = nil
        errors = [:]
        errors["email"] = Validation.email(email)
        errors["displayName"] = Validation.displayName(name)
        errors["password"] = Validation.newPassword(password)
        guard errors.isEmpty else { return }

        busy = true
        defer { busy = false }
        do {
            try await session.register(email: email.trimmed, displayName: name.trimmed, password: password)
        } catch let error as SynqError {
            if error.code == ErrorCodes.emailTaken {
                errors["email"] = error.message
            } else if !error.fieldErrors.isEmpty {
                for field in error.fieldErrors {
                    errors[field.field] = field.message
                }
            } else {
                formError = error.message
            }
        } catch {
            formError = error.userMessage
        }
    }
}
