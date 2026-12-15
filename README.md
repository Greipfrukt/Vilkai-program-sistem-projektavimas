# TeamSpace

Team workspace with channels, real-time messaging, task boards and a calendar. Web client only; mobile features (devices, push) are out of scope.

- `backend/` FastAPI app using the Django ORM, migrations and admin, PostgreSQL, Redis pub/sub
- `frontend/` React 19 + Vite + TypeScript + Tailwind, TanStack Query, typed client generated from `openapi.yaml`
- `openapi.yaml` the API contract (`/api/v1`)

## Run everything with Docker

```bash
cp .env.example .env        # set SECRET_KEY, JWT_SECRET, POSTGRES_PASSWORD
docker compose up --build
```

Open http://localhost:8080. `GET /api/v1/health` returns `{"status": "ok", "database": "ok"}` (503 if the database is down) and is used by the container health check. Nginx serves the frontend and proxies `/api/v1` and the WebSocket `/api/v1/ws` to the backend, so everything runs on one origin.

With `EMAIL_BACKEND=console` verification emails are printed in the backend log. To send real mail through Gmail, set `EMAIL_BACKEND=smtp`, `SMTP_USER=beamteamspace@gmail.com` and `SMTP_PASSWORD=<Gmail app password>` in `.env`. Never commit `.env`.

## Local development

Requirements: Python 3.13+, Node 22+, Docker (for PostgreSQL 16). Redis is optional.

You need three things running: the database, the backend (port 8000) and the frontend (port 5173). Use a separate terminal for each long-running process.

### 1. Start PostgreSQL

First time only, create the container:

```bash
docker run -d --name teamspace-pg --restart unless-stopped \
  -e POSTGRES_DB=teamspace -e POSTGRES_USER=teamspace -e POSTGRES_PASSWORD=teamspace \
  -p 5432:5432 postgres:16-alpine
```

With `--restart unless-stopped` it comes back whenever Docker starts. If it is stopped anyway (for example after `docker stop`), start it again:

```bash
docker start teamspace-pg
```

A container created earlier without that flag can get it with `docker update --restart unless-stopped teamspace-pg`.

Check it is ready with `docker exec teamspace-pg pg_isready -U teamspace`. It should print `accepting connections`.

If `docker` says `permission denied`, add yourself to the docker group with `sudo usermod -aG docker $USER`, then log out and back in.

### 2. Start the backend

First time only:

```bash
cd backend
python -m venv .venv
. .venv/bin/activate
pip install -r requirements-dev.txt
```

Every time:

```bash
cd backend
. .venv/bin/activate
python manage.py migrate
uvicorn teamspace.asgi:app --reload --ws-ping-interval 15 --ws-ping-timeout 15
```

On Windows, the activate script is in `.venv/Scripts/` instead of `.venv/bin/`, so use these commands instead.

Git Bash, first time only:

```bash
cd backend
python -m venv .venv
. .venv/Scripts/activate
pip install -r requirements-dev.txt
```

Git Bash, every time:

```bash
cd backend
. .venv/Scripts/activate
python manage.py migrate
uvicorn teamspace.asgi:app --reload --ws-ping-interval 15 --ws-ping-timeout 15
```

PowerShell, first time only:

```powershell
cd backend
python -m venv .venv
.venv\Scripts\Activate.ps1
pip install -r requirements-dev.txt
```

PowerShell, every time:

```powershell
cd backend
.venv\Scripts\Activate.ps1
python manage.py migrate
uvicorn teamspace.asgi:app --reload --ws-ping-interval 15 --ws-ping-timeout 15
```

`migrate` is safe to run every time. It prints `No migrations to apply` when the database is already up to date.

### 3. Start the frontend

```bash
cd frontend
npm install
npm run dev
```

Open http://localhost:5173. Vite proxies the API and WebSocket to the backend on port 8000.

### Configuration

Local development does not read `.env`. The backend uses environment variables with defaults that match the database container above:

| Variable | Default |
| --- | --- |
| `POSTGRES_DB` / `POSTGRES_USER` / `POSTGRES_PASSWORD` | `teamspace` |
| `POSTGRES_HOST` / `POSTGRES_PORT` | `localhost` / `5432` |
| `DEBUG` | `true` (the Django admin is at `/admin` only when this is on) |
| `REDIS_URL` | empty, which uses an in-process event broker (fine for one process) |
| `EMAIL_BACKEND` | `console`, so verification emails are printed in the backend terminal |
| `CORS_ORIGINS` | empty: CORS is off, because nginx and the Vite proxy serve the client and the API from one origin. Set a comma-separated list (e.g. `https://app.example.com`) only when the client runs on another origin of the same site; the refresh cookie is `SameSite=Strict`, so a different site cannot refresh sessions |

To change one, export it before running the backend, for example `export POSTGRES_PORT=5433`.

The web client reads two optional settings:

| Variable | Default | Used for |
| --- | --- | --- |
| `VITE_API_BASE_URL` (build time) | `/api/v1` on the same origin | Point the client at an API on another origin, e.g. `https://api.example.com/api/v1`. The WebSocket URL is derived from it. That origin must list the client's origin in the backend's `CORS_ORIGINS`. In Docker pass it as a build argument: `docker compose build --build-arg VITE_API_BASE_URL=...` |
| `BACKEND_URL` (dev server) | `http://localhost:8000` | Where the Vite proxy forwards `/api` during `npm run dev` |

### Troubleshooting

- `connection to server at "127.0.0.1", port 5432 failed: Connection refused`: the database is not running. Run `docker start teamspace-pg`.
- `password authentication failed for user "teamspace"`: the container was created with a different password. Export the matching `POSTGRES_PASSWORD` before running the backend.
- `port is already allocated` when creating the container: another PostgreSQL is using 5432. Stop it, or map another port (`-p 5433:5432`) and `export POSTGRES_PORT=5433`.
- The frontend loads but API calls fail: the backend is not running on port 8000.
- No verification email arrives: with the default `EMAIL_BACKEND=console` the email, including its link, is printed in the backend terminal.

## Checks

```bash
cd backend
ruff check .
pytest
python scripts/check_contract.py ../openapi.yaml

cd ../frontend
npm run typecheck
npm run build
```

After changing `openapi.yaml`, regenerate the client types with `npm run generate:api`.

### End-to-end tests

Browser tests in `frontend/e2e` run against the real stack: PostgreSQL, the backend on port 8000 and the frontend on port 5173. Servers that are already running are reused; otherwise Playwright starts them with `backend/.venv` (set `E2E_PYTHON` to use another Python).

```bash
cd frontend
npx playwright install chromium   # first time only
npm run test:e2e
```

Tests for known bugs or unfinished work are marked `test.fail()` (and `xfail(strict=True)` in pytest). They pass while the problem exists and fail once it is fixed, so remove the marker in the same change as the fix.

## Demo data

```bash
cd backend
python manage.py seed_demo
```

Creates eight verified accounts (`aiste`, `tomas`, `greta`, `lukas`, `ieva`, `mantas`, `rokas`, `simona` at `@example.com`, password `Demo-pass-2026`) and two populated teams, "BEAM Studio" and "Thesis Group". Use `--owner TAG`, `--team NAME` or `--include TAG` to customize the demo. Team names must be unique for their owner. Use it only on development databases.

## Backend layout

- `teamspace/domain` entities, enums, errors, rules and repository/service ports (Protocols)
- `teamspace/services` business logic, depending only on the ports
- `teamspace/infrastructure` Django models and repositories, adapters (JWT, Argon2, email, rate limiter), real-time broker and hub
- `teamspace/api` thin FastAPI routers, request/response contracts and the WebSocket endpoint
- `teamspace/container.py` wires implementations into services

## Notes

- Presence and rate limiting are kept in memory per backend process. Run one backend process, or move them to Redis before scaling out.
- Tags and display names are checked against the published word list of the `better-profanity` package (`ProfanityNameFilter` in `teamspace/infrastructure/adapters.py`).
- The refresh token is returned in the body and also set as an httpOnly `SameSite=Strict` cookie scoped to `/api/v1/auth`. Set `COOKIE_SECURE=true` behind HTTPS.
