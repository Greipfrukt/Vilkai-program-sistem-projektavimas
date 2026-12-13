//
//  Validation.swift
//  Synq
//
//  Created by Augustinas Punis on 08/12/2026.
//

import Foundation

// tie patys limitai kaip Synq.yaml ir web validation.ts
enum Validation {
    static func email(_ value: String) -> String? {
        let email = value.trimmed
        if email.isEmpty { return "Enter your email." }
        let valid = email.range(of: #"^[^\s@]+@[^\s@]+\.[^\s@]+$"#, options: .regularExpression) != nil
        if email.count > 254 || !valid { return "Enter a valid email address." }
        return nil
    }

    static func displayName(_ value: String) -> String? {
        let name = value.trimmed
        if name.isEmpty { return "Enter your name." }
        if name.count > 50 { return "At most 50 characters." }
        return nil
    }

    static func newPassword(_ value: String) -> String? {
        if value.count < 8 { return "At least 8 characters." }
        if value.count > 128 { return "At most 128 characters." }
        return nil
    }
}
