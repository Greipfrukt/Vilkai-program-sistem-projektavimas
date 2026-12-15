from collections.abc import Iterator

import pytest
from django.conf import settings
from fastapi.testclient import TestClient

from teamspace.main import create_app


def test_health_check_reports_ok_without_authentication(client):
    response = client.get("/health")
    assert response.status_code == 200
    assert response.json() == {"status": "ok", "database": "ok"}


def test_health_check_reports_database_failure(client, monkeypatch):
    class BrokenConnection:
        def cursor(self):
            raise RuntimeError("database is down")

    monkeypatch.setattr("teamspace.api.routers.health.connection", BrokenConnection())
    response = client.get("/health")
    assert response.status_code == 503
    assert response.json() == {"status": "error", "database": "error"}


def test_cors_is_off_by_default(client):
    response = client.options("/teams", headers={"Origin": "http://localhost:5173", "Access-Control-Request-Method": "GET"})
    assert "access-control-allow-origin" not in response.headers


@pytest.fixture
def cors_client(container, monkeypatch) -> Iterator[TestClient]:
    monkeypatch.setitem(settings.TEAMSPACE, "CORS_ORIGINS", ["https://app.example.com"])
    with TestClient(create_app(container, background_jobs=False), base_url="http://testserver/api/v1") as test_client:
        yield test_client


def test_cors_allows_configured_origin_with_credentials(cors_client, api):
    preflight = cors_client.options("/teams", headers={
        "Origin": "https://app.example.com", "Access-Control-Request-Method": "POST",
        "Access-Control-Request-Headers": "authorization,content-type"})
    assert preflight.status_code == 200
    assert preflight.headers["access-control-allow-origin"] == "https://app.example.com"
    assert preflight.headers["access-control-allow-credentials"] == "true"

    user = api.user("pijus")
    response = cors_client.get("/teams", headers={**user["headers"], "Origin": "https://app.example.com"})
    assert response.status_code == 200
    assert response.headers["access-control-allow-origin"] == "https://app.example.com"
    assert "retry-after" in response.headers["access-control-expose-headers"].lower()


def test_cors_rejects_other_origins(cors_client):
    preflight = cors_client.options("/teams", headers={"Origin": "https://evil.example", "Access-Control-Request-Method": "GET"})
    assert "access-control-allow-origin" not in preflight.headers
