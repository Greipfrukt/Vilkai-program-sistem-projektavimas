import Foundation
import XCTest
@testable import SynqKit

/// Atsakymai tokia forma, kokią grąžina backend'as: camelCase, datos su milisekundėmis ir Z,
/// enum UPPER_SNAKE_CASE, praleisti neprivalomi laukai (pvz. email ne vadovams).
final class ModelDecodingTests: XCTestCase {
    private let alice = "0193a1b2-0000-7000-8000-000000000001"
    private let workspace = "0193a1b2-0000-7000-8000-0000000000aa"

    private func decode<T: Decodable>(_ type: T.Type, _ json: String) throws -> T {
        try SynqJSON.decoder().decode(T.self, from: Data(json.utf8))
    }

    func testSessionInfoWithMillisecondDatesAndNullAvatar() throws {
        let session = try decode(SessionInfo.self, """
        {"sessionId":"0193a1b2-0000-7000-8000-0000000000ff","expiresAtUtc":"2026-12-07T09:15:30.123Z",
         "user":{"id":"\(alice)","displayName":"Alice","avatarUrl":null,"email":"alice@synq.test","createdAtUtc":"2026-12-06T09:15:30.000Z"}}
        """)
        XCTAssertEqual(session.user.displayName, "Alice")
        XCTAssertNil(session.user.avatarUrl)
        XCTAssertEqual(session.expiresAtUtc.timeIntervalSince1970, 1_796_634_930.123, accuracy: 0.0005)
    }

    func testWorkspacePageAndMembersWithAndWithoutEmail() throws {
        let page = try decode(Page<Workspace>.self, """
        {"items":[{"id":"\(workspace)","name":"Vilkai","ownerUserId":"\(alice)","myRole":"OWNER","memberCount":3,
                   "createdAtUtc":"2026-12-01T18:27:00.817Z"}],"total":1,"offset":0,"limit":50}
        """)
        XCTAssertEqual(page.items.first?.myRole, .owner)
        XCTAssertEqual(page.total, 1)

        let members = try decode(Page<Member>.self, """
        {"items":[{"userId":"\(alice)","displayName":"Alice","avatarUrl":null,"email":"alice@synq.test","role":"OWNER","joinedAtUtc":"2026-12-01T18:27:00.817Z"},
                  {"userId":"0193a1b2-0000-7000-8000-000000000002","displayName":"Bob","avatarUrl":null,"role":"ADMINISTRATOR","joinedAtUtc":"2026-12-01T18:28:00.001Z"}],
         "total":2,"offset":0,"limit":50}
        """)
        XCTAssertEqual(members.items.map(\.role), [.owner, .administrator])
        XCTAssertEqual(members.items.map(\.email), ["alice@synq.test", nil])
        XCTAssertTrue(members.items[1].role.isManager)
    }

    func testCreatedInvitationExposesToken() throws {
        let token = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789_-abcde"
        let invitation = try decode(CreatedInvitation.self, """
        {"id":"0193a1b2-0000-7000-8000-000000000010","workspaceId":"\(workspace)","workspaceName":"Vilkai","email":"bob@synq.test",
         "invitedBy":{"userId":"\(alice)","displayName":"Alice"},"status":"PENDING","createdAtUtc":"2026-12-01T18:27:00.817Z",
         "expiresAtUtc":"2026-12-08T18:27:00.817Z","link":"http://localhost:8080/invite/\(token)"}
        """)
        XCTAssertEqual(invitation.status, .pending)
        XCTAssertEqual(invitation.token, token)
    }

    func testChannelWithAccess() throws {
        let channel = try decode(Channel.self, """
        {"id":"0193a1b2-0000-7000-8000-000000000020","workspaceId":"\(workspace)","name":"general","visibility":"PUBLIC",
         "archived":false,"archivedAtUtc":null,"participantCount":3,"createdAtUtc":"2026-12-01T18:27:00.817Z",
         "myAccess":{"isParticipant":true,"canRead":true,"canWrite":true,"canManage":false}}
        """)
        XCTAssertEqual(channel.visibility, .public)
        XCTAssertTrue(channel.myAccess.canWrite)
        XCTAssertNil(channel.archivedAtUtc)
    }

    func testConversationWithoutOptionalFields() throws {
        let conversation = try decode(Conversation.self, """
        {"id":"0193a1b2-0000-7000-8000-000000000020","workspaceId":"\(workspace)","type":"CHANNEL","name":"general",
         "channelId":"0193a1b2-0000-7000-8000-000000000020","latestSeq":42,"lastReadSeq":40,"unreadCount":2,"mentionCount":1,
         "createdAtUtc":"2026-12-01T18:27:00.817Z"}
        """)
        XCTAssertEqual(conversation.type, .channel)
        XCTAssertNil(conversation.participants)
        XCTAssertNil(conversation.lastMessageAtUtc)
        XCTAssertEqual(conversation.latestSeq - conversation.lastReadSeq, 2)
    }

    func testMessageSliceWithDeletedMessageAndReactions() throws {
        let slice = try decode(MessageSlice.self, """
        {"items":[
          {"id":"0193a1b2-0000-7000-8000-000000000031","conversationId":"0193a1b2-0000-7000-8000-000000000020","seq":1,
           "clientRequestId":"0193a1b2-0000-7000-8000-000000000041","kind":"USER","sender":{"userId":"\(alice)","displayName":"Alice"},
           "text":"Labas <@\(alice)>","mentionedUserIds":["\(alice)"],"attachments":[],"parentMessageId":null,"replyCount":2,
           "lastReplyAtUtc":"2026-12-01T18:30:00.500Z","reactions":[{"emoji":"thumbs_up","count":2,"reactedByMe":true}],
           "documentId":null,"createdAtUtc":"2026-12-01T18:29:00.250Z","editVersion":1,"editedAtUtc":"2026-12-01T18:29:30.000Z",
           "deleted":false,"deletedBy":null},
          {"id":"0193a1b2-0000-7000-8000-000000000032","conversationId":"0193a1b2-0000-7000-8000-000000000020","seq":2,
           "clientRequestId":null,"kind":"USER","sender":{"userId":"\(alice)","displayName":"Alice"},"text":null,
           "attachments":[],"replyCount":0,"reactions":[],"createdAtUtc":"2026-12-01T18:31:00.000Z","editVersion":0,
           "deleted":true,"deletedBy":"MODERATOR"}
        ],"hasMore":false}
        """)
        XCTAssertEqual(slice.items.map(\.seq), [1, 2])
        XCTAssertEqual(slice.items[0].reactions.first, ReactionSummary(emoji: "thumbs_up", count: 2, reactedByMe: true))
        XCTAssertNil(slice.items[1].text)
        XCTAssertEqual(slice.items[1].deletedBy, .moderator)
        XCTAssertFalse(slice.hasMore)
    }

    func testNotificationPageAndSearchHits() throws {
        let page = try decode(NotificationPage.self, """
        {"items":[{"id":"0193a1b2-0000-7000-8000-000000000050","type":"MENTION","workspaceId":"\(workspace)",
          "conversationId":"0193a1b2-0000-7000-8000-000000000020","messageId":"0193a1b2-0000-7000-8000-000000000031",
          "actor":{"userId":"\(alice)","displayName":"Alice"},"preview":"Labas","read":false,"createdAtUtc":"2026-12-01T18:29:00.250Z"}],
         "total":1,"offset":0,"limit":50,"unreadTotal":1}
        """)
        XCTAssertEqual(page.items.first?.type, .mention)
        XCTAssertEqual(page.unreadTotal, 1)

        let hits = try decode(Page<SearchHit>.self, """
        {"items":[{"messageId":"0193a1b2-0000-7000-8000-000000000031","conversationId":"0193a1b2-0000-7000-8000-000000000020",
          "conversationName":"general","conversationType":"CHANNEL","seq":1,"sender":{"userId":"\(alice)","displayName":"Alice"},
          "snippet":"Labas visiems","highlights":[{"start":0,"length":5}],"createdAtUtc":"2026-12-01T18:29:00.250Z"}],
         "total":1,"offset":0,"limit":20}
        """)
        XCTAssertEqual(hits.items.first?.highlights.first?.length, 5)
    }

    func testDatesAreEncodedWithMillisecondsAndZ() throws {
        let date = Date(timeIntervalSince1970: 1_796_634_930.123)
        XCTAssertEqual(SynqJSON.formatDate(date), "2026-12-07T09:15:30.123Z")
        XCTAssertNotNil(SynqJSON.parseDate("2026-12-07T09:15:30Z"))
        XCTAssertNil(SynqJSON.parseDate("not a date"))
    }

    func testUnknownEnumValueFailsLoudly() {
        XCTAssertThrowsError(try decode(Workspace.self, """
        {"id":"\(workspace)","name":"Vilkai","ownerUserId":"\(alice)","myRole":"SUPERUSER","memberCount":1,"createdAtUtc":"2026-12-01T18:27:00.817Z"}
        """))
    }
}

final class DateRoundTripTests: XCTestCase {
    func testDecodedDatesEncodeBackUnchanged() throws {
        for text in ["2026-12-07T09:15:30.123Z", "2026-12-07T09:15:30.001Z", "2026-12-07T09:15:30.999Z", "2026-12-07T09:15:30.000Z", "1969-12-31T23:59:59.500Z"] {
            let date = try XCTUnwrap(SynqJSON.parseDate(text))
            XCTAssertEqual(SynqJSON.formatDate(date), text)
        }
    }
}
