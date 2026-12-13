//
//  ChannelView.swift
//  Synq
//
//  Created by Augustinas Punis on 10/12/2026.
//

import SwiftUI
import SynqKit

// žinutės bus I-05
struct ChannelView: View {
    let channel: Channel

    var body: some View {
        ContentUnavailableView("No messages yet", systemImage: "bubble.left.and.bubble.right")
            .navigationTitle("# \(channel.name)")
            .navigationBarTitleDisplayMode(.inline)
    }
}
