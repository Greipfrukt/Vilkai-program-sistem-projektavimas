//
//  ChannelView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

struct ChannelView: View {
    @Environment(WorkspaceStore.self) private var store

    let channel: Channel

    private var readOnlyReason: String? {
        if channel.archived || store.archivedChannelIds.contains(channel.id) {
            return "This channel is archived."
        }
        if !channel.myAccess.canWrite {
            return "You can't post here."
        }
        return nil
    }

    var body: some View {
        ConversationView(
            conversationId: channel.id,
            title: "# \(channel.name)",
            placeholder: "Message #\(channel.name)",
            readOnlyReason: readOnlyReason,
            api: store.api
        )
    }
}
