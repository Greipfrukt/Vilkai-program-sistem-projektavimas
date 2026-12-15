"""Cross-feature acceptance tests (Trello card E06).

Each test follows one rule of the technical specification end to end through the REST API.
They were written after testing the running app by hand and all pass today; they exist so
that later changes cannot silently break private-channel isolation, notification rules,
unread counting or the message limits.
"""

import uuid

import pytest


@pytest.fixture
def squad(api):
    owner, admin, member, outsider = api.user("pijus"), api.user("rokas"), api.user("lina"), api.user("ema")
    team = api.team(owner)
    for user in (admin, member, outsider):
        api.join(team, owner, user)
    api.promote(team, owner, admin)
    secret = api.call("POST", f"/teams/{team['id']}/channels", owner,
                      json={"name": "secret", "type": "PRIVATE", "memberIds": [member["id"]]}).json()
    return {"owner": owner, "admin": admin, "member": member, "outsider": outsider, "team": team,
            "general": team["generalChannelId"], "secret": secret["id"]}


def send(api, who, channel_id, content, **extra):
    response = api.call("POST", f"/channels/{channel_id}/messages", who,
                        json={"content": content, "clientMessageId": str(uuid.uuid4()), **extra})
    assert response.status_code == 201, response.text
    return response.json()


def notifications(api, who, team):
    return api.call("GET", f"/teams/{team['id']}/notifications", who).json()["items"]


def unread(api, who, team, channel_id):
    channels = api.call("GET", f"/teams/{team['id']}/unread", who).json()["channels"]
    return next((c["unreadCount"] for c in channels if c["channelId"] == channel_id), None)


# --- Private channel isolation (spec 2.5, 2.11, 2.12; card B06) ---------------------------------

def test_private_channel_content_never_reaches_non_members(api, squad):
    owner, outsider, admin, team = squad["owner"], squad["outsider"], squad["admin"], squad["team"]
    message = send(api, owner, squad["secret"], "classified roadmap @ema @rokas")

    assert api.call("GET", f"/channels/{squad['secret']}/messages", outsider).status_code == 404
    assert api.call("GET", f"/messages/{message['id']}", outsider).status_code == 404
    found = api.call("GET", f"/teams/{team['id']}/messages/search", outsider, params={"q": "classified"}).json()
    assert found["items"] == []
    # Mentioning people who cannot view the channel creates no Mention row and no notification (spec 2.11).
    assert message["mentions"] == []
    assert notifications(api, outsider, team) == []
    assert notifications(api, admin, team) == []
    # Owner/Admin may manage a private channel they are not in, but not read it (spec 6.1).
    assert api.call("GET", f"/channels/{squad['secret']}/messages", admin).status_code == 404
    assert api.call("GET", f"/channels/{squad['secret']}/mention-suggestions", outsider,
                    params={"q": "pij"}).status_code == 404
    reaction = api.call("POST", f"/messages/{message['id']}/reactions", outsider, json={"emoji": "👍"})
    assert reaction.status_code == 404
    assert unread(api, outsider, team, squad["secret"]) is None


def test_channel_member_finds_private_messages_in_search(api, squad):
    send(api, squad["owner"], squad["secret"], "classified roadmap")
    found = api.call("GET", f"/teams/{squad['team']['id']}/messages/search", squad["member"],
                     params={"q": "CLASSIFIED"}).json()["items"]
    assert [item["channel"]["id"] for item in found] == [squad["secret"]]


# --- Notifications (spec 2.9, 2.11) -------------------------------------------------------------

def test_one_notification_per_message_with_mention_priority(api, squad):
    owner, member, team = squad["owner"], squad["member"], squad["team"]
    original = send(api, member, squad["general"], "draft is ready")
    send(api, owner, squad["general"], "@lina @lina thanks", parentId=original["id"])
    items = notifications(api, member, team)
    assert [n["type"] for n in items] == ["MENTION"]


def test_actor_is_never_notified_and_member_channel_mention_stays_plain(api, squad):
    member, owner, team = squad["member"], squad["owner"], squad["team"]
    own = send(api, member, squad["general"], "note to self @lina")
    send(api, member, squad["general"], "replying to myself", parentId=own["id"])
    plain = send(api, member, squad["general"], "hey @channel")
    assert [m["type"] for m in plain["mentions"]] == []
    assert notifications(api, member, team) == []
    assert notifications(api, owner, team) == []


def test_notification_disappears_when_access_is_lost(api, squad):
    owner, member, team = squad["owner"], squad["member"], squad["team"]
    send(api, owner, squad["secret"], "ping @lina")
    [item] = notifications(api, member, team)
    assert api.call("DELETE", f"/channels/{squad['secret']}/members/{member['id']}", owner).status_code == 204
    assert notifications(api, member, team) == []
    patch = api.call("PATCH", f"/notifications/{item['id']}", member, json={"isRead": True})
    assert patch.status_code == 404


# --- Replies and system messages (spec 2.8, 2.9) ------------------------------------------------

def test_reply_quote_reports_deleted_original(api, squad):
    member, general = squad["member"], squad["general"]
    original = send(api, member, general, "to be removed")
    reply = send(api, squad["owner"], general, "answer", parentId=original["id"])
    assert api.call("DELETE", f"/messages/{original['id']}", member).status_code == 200
    fetched = api.call("GET", f"/messages/{reply['id']}", member).json()
    assert fetched["parent"]["isDeleted"] is True
    assert fetched["parent"]["preview"] is None
    again = api.call("POST", f"/channels/{general}/messages", member,
                     json={"content": "x", "clientMessageId": "r2", "parentId": original["id"]})
    assert again.status_code in (400, 404, 409)


def test_system_messages_cannot_be_edited_or_deleted_even_by_owner(api, squad):
    owner, general = squad["owner"], squad["general"]
    items = api.call("GET", f"/channels/{general}/messages", owner).json()["items"]
    system = next(m for m in items if m["type"] == "SYSTEM")
    assert api.call("PATCH", f"/messages/{system['id']}", owner, json={"content": "x"}).status_code == 403
    assert api.call("DELETE", f"/messages/{system['id']}", owner).status_code == 403
    reply = api.call("POST", f"/channels/{general}/messages", squad["member"],
                     json={"content": "welcome!", "clientMessageId": "w1", "parentId": system["id"]})
    assert reply.status_code == 201


def test_search_skips_system_and_deleted_messages(api, squad):
    owner, team, general = squad["owner"], squad["team"], squad["general"]
    gone = send(api, owner, general, "joined the fun")
    api.call("DELETE", f"/messages/{gone['id']}", owner)
    found = api.call("GET", f"/teams/{team['id']}/messages/search", owner, params={"q": "joined"}).json()["items"]
    assert found == []


# --- Unread state (spec 2.12; card E04) ---------------------------------------------------------

def test_unread_counts_follow_the_spec(api, squad):
    owner, member, team, general = squad["owner"], squad["member"], squad["team"], squad["general"]
    newest = api.call("GET", f"/channels/{general}/messages", member).json()["items"][-1]
    api.call("PATCH", f"/channels/{general}/read-state", member, json={"lastReadMessageId": newest["id"]})
    assert unread(api, member, team, general) == 0
    send(api, member, general, "own messages never count")
    assert unread(api, member, team, general) == 0
    first = send(api, owner, general, "one")
    send(api, owner, general, "two")
    assert unread(api, member, team, general) == 2
    # The read position never moves backwards.
    api.call("PATCH", f"/channels/{general}/read-state", member, json={"lastReadMessageId": first["id"]})
    assert unread(api, member, team, general) == 1
    api.call("PATCH", f"/channels/{general}/read-state", member, json={"lastReadMessageId": newest["id"]})
    assert unread(api, member, team, general) == 1


def test_new_member_has_no_historical_unread(api, squad):
    owner, team, general = squad["owner"], squad["team"], squad["general"]
    for i in range(3):
        send(api, owner, general, f"history {i}")
    newcomer = api.user("jonas")
    api.join(team, owner, newcomer)
    # Only the "@jonas joined the team" system message, posted after the join, may count.
    assert unread(api, newcomer, team, general) in (0, 1)


# --- Limits (spec 2.6, 2.10) --------------------------------------------------------------------

EMOJI = ["😀", "😁", "😂", "🤣", "😃", "😄", "😅", "😆", "😉", "😊", "😋", "😎", "😍", "😘", "🥰", "😗",
         "😙", "😚", "🙂", "🤗", "🤩"]


def test_reaction_limit_is_twenty_distinct_emoji(api, squad):
    message = send(api, squad["owner"], squad["general"], "react away")
    for emoji in EMOJI[:20]:
        response = api.call("POST", f"/messages/{message['id']}/reactions", squad["member"], json={"emoji": emoji})
        assert response.status_code == 201, response.text
    extra = api.call("POST", f"/messages/{message['id']}/reactions", squad["member"], json={"emoji": EMOJI[20]})
    assert extra.json()["error"]["code"] == "REACTION_LIMIT_REACHED"
    # An emoji that is already there can still be added by someone else.
    again = api.call("POST", f"/messages/{message['id']}/reactions", squad["owner"], json={"emoji": EMOJI[0]})
    assert again.status_code == 201


def test_reaction_rejects_text_that_is_not_one_emoji(api, squad):
    message = send(api, squad["owner"], squad["general"], "react")
    for bad in ("ok", "👍👍", "", "a👍"):
        response = api.call("POST", f"/messages/{message['id']}/reactions", squad["member"], json={"emoji": bad})
        assert response.status_code == 400, bad


def test_unchanged_edit_does_not_use_up_the_edit_limit(api, squad):
    message = send(api, squad["member"], squad["general"], "same text")
    same = api.call("PATCH", f"/messages/{message['id']}", squad["member"], json={"content": "same text"})
    assert same.status_code == 200 and same.json()["editCount"] == 0


# --- Removed members (spec 2.3; card B03) -------------------------------------------------------

def test_removed_member_loses_all_rest_access(api, squad):
    owner, member, team = squad["owner"], squad["member"], squad["team"]
    assert api.call("DELETE", f"/teams/{team['id']}/members/{member['id']}", owner).status_code == 204
    for method, url in (("GET", f"/teams/{team['id']}"), ("GET", f"/channels/{squad['general']}/messages"),
                        ("GET", f"/teams/{team['id']}/tasks"), ("GET", f"/teams/{team['id']}/notifications")):
        assert api.call(method, url, member).status_code in (403, 404), url
    blocked = api.call("POST", f"/channels/{squad['general']}/messages", member,
                       json={"content": "still here?", "clientMessageId": "late"})
    assert blocked.status_code == 404
