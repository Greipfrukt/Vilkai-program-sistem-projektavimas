//
//  Helpers.swift
//  Synq
//
//  Created by Augustinas Punis on 08/12/2026.
//

import Foundation
import SynqKit

extension String {
    var trimmed: String { trimmingCharacters(in: .whitespacesAndNewlines) }
}

extension Error {
    var userMessage: String { (self as? SynqError)?.message ?? localizedDescription }
}
