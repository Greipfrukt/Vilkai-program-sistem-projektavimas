from io import StringIO

from django.core.management import call_command


def test_seed_demo_creates_a_usable_team_and_is_idempotent(client):
    out = StringIO()
    call_command("seed_demo", stdout=out)
    assert "pijus@demo.teamspace.test" in out.getvalue()

    login = client.post("/auth/login", json={"email": "rokas@demo.teamspace.test", "password": "demo-password"})
    assert login.status_code == 200, login.text
    headers = {"Authorization": f"Bearer {login.json()['accessToken']}"}
    [team] = client.get("/teams", headers=headers).json()["items"]
    assert team["name"] == "Vilkai (demo)" and team["memberCount"] == 4
    channels = [c["name"] for c in client.get(f"/teams/{team['id']}/channels", headers=headers).json()["items"]]
    assert channels[0] == "general" and sorted(channels) == ["backend", "frontend", "general"]
    statuses = sorted(t["status"] for t in client.get(f"/teams/{team['id']}/tasks", headers=headers).json()["items"])
    assert statuses == ["DONE", "IN_PROGRESS", "OPEN", "PENDING_REVIEW"]

    again = StringIO()
    call_command("seed_demo", stdout=again)
    assert "nothing to do" in again.getvalue()
