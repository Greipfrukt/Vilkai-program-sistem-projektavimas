//
//  Reactions.swift
//  Synq
//
//  Created by Augustinas Punis on 17/12/2026.
//

import SwiftUI
import SynqKit

struct EmojiItem: Hashable {
    let code: String
    let glyph: String
}

enum Emoji {
    // tas pats sąrašas kaip backend'o EmojiCatalog
    static let all: [EmojiItem] = [
        EmojiItem(code: "thumbs_up", glyph: "👍"),
        EmojiItem(code: "thumbs_down", glyph: "👎"),
        EmojiItem(code: "heart", glyph: "❤️"),
        EmojiItem(code: "joy", glyph: "😂"),
        EmojiItem(code: "smile", glyph: "😄"),
        EmojiItem(code: "wink", glyph: "😉"),
        EmojiItem(code: "thinking", glyph: "🤔"),
        EmojiItem(code: "open_mouth", glyph: "😮"),
        EmojiItem(code: "cry", glyph: "😢"),
        EmojiItem(code: "angry", glyph: "😠"),
        EmojiItem(code: "clap", glyph: "👏"),
        EmojiItem(code: "pray", glyph: "🙏"),
        EmojiItem(code: "fire", glyph: "🔥"),
        EmojiItem(code: "tada", glyph: "🎉"),
        EmojiItem(code: "rocket", glyph: "🚀"),
        EmojiItem(code: "eyes", glyph: "👀"),
        EmojiItem(code: "white_check_mark", glyph: "✅"),
        EmojiItem(code: "x", glyph: "❌"),
        EmojiItem(code: "100", glyph: "💯"),
        EmojiItem(code: "ok_hand", glyph: "👌"),
    ]

    static let quick = ["thumbs_up", "heart", "joy", "tada"]

    static func glyph(_ code: String) -> String {
        all.first { $0.code == code }?.glyph ?? ":\(code):"
    }

    static func name(_ code: String) -> String {
        code.replacingOccurrences(of: "_", with: " ")
    }
}

struct Reaction: Hashable {
    let emoji: String
    var count: Int
    var mine: Bool
}

extension Reaction {
    init(_ summary: ReactionSummary) {
        self.init(emoji: summary.emoji, count: summary.count, mine: summary.reactedByMe)
    }

    static func toggled(_ reactions: [Reaction], _ emoji: String, add: Bool) -> [Reaction] {
        var result = reactions
        guard let index = result.firstIndex(where: { $0.emoji == emoji }) else {
            return add ? result + [Reaction(emoji: emoji, count: 1, mine: true)] : result
        }
        guard result[index].mine != add else { return result }
        result[index].count += add ? 1 : -1
        result[index].mine = add
        if result[index].count <= 0 {
            result.remove(at: index)
        }
        return result
    }
}

struct ReactionBar: View {
    let reactions: [Reaction]
    let enabled: Bool
    let toggle: (String) -> Void

    var body: some View {
        FlowLayout(spacing: 6) {
            ForEach(reactions, id: \.emoji) { reaction in
                Button {
                    toggle(reaction.emoji)
                } label: {
                    Text("\(Emoji.glyph(reaction.emoji)) \(reaction.count)")
                        .font(.footnote)
                        .padding(.horizontal, 8)
                        .padding(.vertical, 3)
                        .background(
                            reaction.mine ? Color.accentColor.opacity(0.18) : Color.secondary.opacity(0.12),
                            in: Capsule()
                        )
                        .overlay {
                            if reaction.mine {
                                Capsule().stroke(Color.accentColor, lineWidth: 1)
                            }
                        }
                }
                .buttonStyle(.plain)
                .disabled(!enabled)
                .accessibilityLabel("\(Emoji.name(reaction.emoji)), \(reaction.count)")
            }
        }
    }
}

struct FlowLayout: Layout {
    var spacing: CGFloat = 6

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let maxWidth = proposal.width ?? .infinity
        var x: CGFloat = 0
        var y: CGFloat = 0
        var rowHeight: CGFloat = 0
        var width: CGFloat = 0
        for view in subviews {
            let size = view.sizeThatFits(.unspecified)
            if x > 0 && x + size.width > maxWidth {
                x = 0
                y += rowHeight + spacing
                rowHeight = 0
            }
            x += size.width + spacing
            width = max(width, x - spacing)
            rowHeight = max(rowHeight, size.height)
        }
        return CGSize(width: width, height: y + rowHeight)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var x = bounds.minX
        var y = bounds.minY
        var rowHeight: CGFloat = 0
        for view in subviews {
            let size = view.sizeThatFits(.unspecified)
            if x > bounds.minX && x + size.width > bounds.maxX {
                x = bounds.minX
                y += rowHeight + spacing
                rowHeight = 0
            }
            view.place(at: CGPoint(x: x, y: y), proposal: .unspecified)
            x += size.width + spacing
            rowHeight = max(rowHeight, size.height)
        }
    }
}
