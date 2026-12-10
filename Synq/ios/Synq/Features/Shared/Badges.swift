//
//  Badges.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct UnreadBadge: View {
    let conversation: Conversation?

    var body: some View {
        if let conversation, conversation.unreadCount > 0 {
            Text(conversation.mentionCount > 0 ? "@\(conversation.unreadCount)" : "\(conversation.unreadCount)")
                .font(.caption.bold())
                .foregroundStyle(.white)
                .padding(.horizontal, 7)
                .padding(.vertical, 2)
                .background(conversation.mentionCount > 0 ? Color.red : Color.blue, in: Capsule())
        }
    }
}

struct OnlineDot: View {
    let online: Bool

    var body: some View {
        Circle()
            .fill(online ? Color.green : Color.gray.opacity(0.4))
            .frame(width: 8, height: 8)
    }
}
