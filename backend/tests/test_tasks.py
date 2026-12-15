import threading

import pytest


@pytest.fixture
def board(api):
    owner, admin, member, other = api.user("pijus"), api.user("rokas"), api.user("lina"), api.user("ema")
    team = api.team(owner)
    for user in (admin, member, other):
        api.join(team, owner, user)
    api.promote(team, owner, admin)
    return {"owner": owner, "admin": admin, "member": member, "other": other, "team": team}


def create(api, who, team, **body):
    return api.call("POST", f"/teams/{team['id']}/tasks", who, json={"title": "Task", **body})


def status(api, who, task, value, comment=None):
    return api.call("POST", f"/tasks/{task['id']}/status", who, json={"status": value, "comment": comment})


def test_full_workflow_with_review(api, board):
    owner, member, team = board["owner"], board["member"], board["team"]
    assert create(api, member, team).status_code == 403
    task = create(api, owner, team, assigneeId=member["id"], dueDate="2026-12-20").json()
    assert task["status"] == "OPEN" and task["assignee"]["id"] == member["id"]
    assert status(api, board["other"], task, "IN_PROGRESS").status_code == 403
    assert status(api, member, task, "IN_PROGRESS").json()["status"] == "IN_PROGRESS"
    assert status(api, member, task, "PENDING_REVIEW").json()["status"] == "PENDING_REVIEW"
    assert status(api, member, task, "DONE").status_code == 403
    assert status(api, owner, task, "IN_PROGRESS").status_code == 400
    returned = status(api, owner, task, "IN_PROGRESS", "Add sources").json()
    assert returned["reviewComment"] == "Add sources"
    status(api, member, task, "PENDING_REVIEW")
    done = status(api, owner, task, "DONE").json()
    assert done["status"] == "DONE" and done["completedAt"] and done["reviewComment"] is None
    stale = status(api, owner, task, "IN_PROGRESS", "again")
    assert stale.status_code == 409 and stale.json()["error"]["task"]["status"] == "DONE"
    assert api.call("PATCH", f"/tasks/{task['id']}", owner, json={"title": "x"}).json()["error"]["code"] == "TASK_ALREADY_DONE"
    assert api.call("PATCH", f"/tasks/{task['id']}/assignee", owner, json={"assigneeId": None}).status_code == 409

    notifications = api.call("GET", f"/teams/{team['id']}/notifications", member).json()
    kinds = {n["type"] for n in notifications["items"]}
    assert kinds == {"TASK_ASSIGNED", "TASK_STATUS_CHANGED"}


def test_transition_table_rejects_skips(api, board):
    owner, team = board["owner"], board["team"]
    task = create(api, owner, team).json()
    assert status(api, owner, task, "IN_PROGRESS").json()["error"]["code"] == "INVALID_STATUS_TRANSITION"
    assert status(api, owner, task, "DONE").status_code == 409
    assert status(api, owner, task, "OPEN").status_code == 409


def test_admin_assignment_rules(api, board):
    owner, admin, member, team = board["owner"], board["admin"], board["member"], board["team"]
    own = create(api, admin, team).json()
    owners = create(api, owner, team).json()
    assert api.call("PATCH", f"/tasks/{own['id']}/assignee", admin, json={"assigneeId": member["id"]}).status_code == 200
    assert api.call("PATCH", f"/tasks/{own['id']}/assignee", admin, json={"assigneeId": owner["id"]}).status_code == 403
    assert api.call("PATCH", f"/tasks/{owners['id']}/assignee", admin, json={"assigneeId": member["id"]}).status_code == 403
    assert api.call("PATCH", f"/tasks/{owners['id']}/assignee", owner, json={"assigneeId": 999}).status_code == 404
    unassigned = api.call("PATCH", f"/tasks/{own['id']}/assignee", admin, json={"assigneeId": None}).json()
    assert unassigned["assignee"] is None and unassigned["status"] == "OPEN"
    assert api.call("DELETE", f"/tasks/{owners['id']}", admin).status_code == 403
    assert api.call("DELETE", f"/tasks/{own['id']}", admin).status_code == 204
    assert api.call("GET", f"/tasks/{own['id']}", admin).json()["error"]["code"] == "TASK_NOT_FOUND"


def test_concurrent_take_gives_one_winner(api, board):
    task = create(api, board["owner"], board["team"]).json()
    results = []

    def take(user):
        results.append(api.call("POST", f"/tasks/{task['id']}/take", user).status_code)

    threads = [threading.Thread(target=take, args=(board[name],)) for name in ("member", "other")]
    for thread in threads:
        thread.start()
    for thread in threads:
        thread.join()
    assert sorted(results) == [200, 409]


def test_list_pagination_and_calendar(api, board):
    owner, member, team = board["owner"], board["member"], board["team"]
    for day in range(1, 6):
        create(api, owner, team, assigneeId=member["id"], dueDate=f"2026-12-0{day}")
    first = api.call("GET", f"/teams/{team['id']}/tasks", owner, params={"limit": 3}).json()
    assert len(first["items"]) == 3 and first["nextCursor"]
    second = api.call("GET", f"/teams/{team['id']}/tasks", owner, params={"limit": 3, "cursor": first["nextCursor"]}).json()
    assert len(second["items"]) == 2 and second["nextCursor"] is None
    assert api.call("GET", f"/teams/{team['id']}/tasks", owner, params={"cursor": "garbage"}).json()["error"]["code"] == "INVALID_CURSOR"
    calendar = api.call("GET", "/users/me/tasks", member, params={"from": "2026-12-02", "to": "2026-12-04"}).json()
    assert [t["dueDate"] for t in calendar["items"]] == ["2026-12-02", "2026-12-03", "2026-12-04"]
    assert api.call("GET", "/users/me/tasks", member, params={"from": "2026-01-01", "to": "2026-12-31"}).status_code == 400


def test_assignee_cannot_unassign_themselves_even_as_owner(api, board):
    """Spec 5.2 "Abandon": the assignee cannot unassign themselves; they ask an Owner or Admin."""
    owner, admin, team = board["owner"], board["admin"], board["team"]
    task = create(api, owner, team, assigneeId=owner["id"]).json()
    assert api.call("PATCH", f"/tasks/{task['id']}/assignee", owner, json={"assigneeId": None}).status_code == 403
    assert status(api, owner, task, "IN_PROGRESS").status_code == 200
    assert status(api, owner, task, "OPEN").status_code == 403
    own = create(api, admin, team).json()
    assert api.call("POST", f"/tasks/{own['id']}/take", admin).status_code == 200
    assert api.call("PATCH", f"/tasks/{own['id']}/assignee", admin, json={"assigneeId": None}).status_code == 403
    released = api.call("PATCH", f"/tasks/{own['id']}/assignee", owner, json={"assigneeId": None}).json()
    assert released["assignee"] is None and released["status"] == "OPEN"
