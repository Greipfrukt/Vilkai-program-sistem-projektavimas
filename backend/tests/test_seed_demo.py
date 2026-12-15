from io import StringIO

from django.core.management import call_command


def test_seed_demo_creates_populated_teams_and_a_usable_account(client):
    out = StringIO()
    call_command("seed_demo", stdout=out)
    assert "aiste@example.com" in out.getvalue()

    login = client.post("/auth/login", json={"email": "aiste@example.com", "password": "Demo-pass-2026"})
    assert login.status_code == 200, login.text
    headers = {"Authorization": "Bearer " + login.json()["accessToken"]}
    teams = client.get("/teams", headers=headers).json()["items"]
    studio = next(team for team in teams if team["name"] == "BEAM Studio")
    assert studio["memberCount"] == 6
    tasks = client.get(f"/teams/{studio['id']}/tasks", headers=headers).json()["items"]
    assert len(tasks) >= 10
    assert {task["status"] for task in tasks} >= {"OPEN", "IN_PROGRESS", "PENDING_REVIEW"}
