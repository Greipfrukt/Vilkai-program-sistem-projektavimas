from io import StringIO

import pytest
from django.core.management import call_command
from django.core.management.base import CommandError


def test_seed_demo_creates_usable_teams_and_rejects_duplicate_team(client):
    out = StringIO()
    call_command("seed_demo", stdout=out)
    assert "Demo team 'BEAM Studio' created, owned by @aiste." in out.getvalue()

    login = client.post("/auth/login", json={"email": "aiste@example.com", "password": "Demo-pass-2026"})
    assert login.status_code == 200, login.text
    headers = {"Authorization": f"Bearer {login.json()['accessToken']}"}
    teams = client.get("/teams", headers=headers).json()["items"]
    team = next(team for team in teams if team["name"] == "BEAM Studio")
    assert team["memberCount"] == 6
    assert any(team["name"] == "Thesis Group" for team in teams)

    channels = [c["name"] for c in client.get(f"/teams/{team['id']}/channels", headers=headers).json()["items"]]
    assert set(channels) == {"general", "backend", "frontend", "leadership", "design-review", "random"}
    statuses = sorted(t["status"] for t in client.get(f"/teams/{team['id']}/tasks", headers=headers).json()["items"])
    assert set(statuses) == {"DONE", "IN_PROGRESS", "OPEN", "PENDING_REVIEW"}

    with pytest.raises(CommandError, match="already owns a team"):
        call_command("seed_demo", stdout=StringIO())
