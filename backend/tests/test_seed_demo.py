from io import StringIO

import pytest
from django.core.management import call_command
from django.core.management.base import CommandError


def test_seed_demo_creates_usable_teams_and_rejects_duplicate_team(client):
    out = StringIO()
    call_command("seed_demo", stdout=out)
    assert "aiste@example.com" in out.getvalue()

    login = client.post("/auth/login", json={"email": "aiste@example.com", "password": "Demo-pass-2026"})
    assert login.status_code == 200, login.text
    headers = {"Authorization": "Bearer " + login.json()["accessToken"]}
    teams = client.get("/teams", headers=headers).json()["items"]
    team = next(team for team in teams if team["name"] == "BEAM Studio")
    assert team["memberCount"] == 6
    assert any(team["name"] == "Thesis Group" for team in teams)

    channels = [c["name"] for c in client.get(f"/teams/{team['id']}/channels", headers=headers).json()["items"]]
    assert set(channels) == {"general", "backend", "frontend", "leadership", "design-review", "random"}
    tasks = client.get(f"/teams/{team['id']}/tasks", headers=headers).json()["items"]
    assert len(tasks) >= 10
    assert {task["status"] for task in tasks} >= {"OPEN", "IN_PROGRESS", "PENDING_REVIEW"}

    with pytest.raises(CommandError, match="already owns a team"):
        call_command("seed_demo", stdout=StringIO())
