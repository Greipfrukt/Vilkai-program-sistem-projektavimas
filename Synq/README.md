# Synq

Realaus laiko komandinių pokalbių sistema (Synq V1). Kontraktas – [`Synq.yaml`](Synq.yaml), darbų planas – [`docs/Synq_darbu_planas.pdf`](docs/Synq_darbu_planas.pdf), repozitorijos medis – [`docs/Synq_repo_medis.md`](docs/Synq_repo_medis.md).

Komanda: **Pijus** (infra, Auth, Workspace), **Rokas** (Messaging, Presence), **Artūras** (web, Search, Notification), **Augustinas** (iOS).

## Paleidimas (≈10 min)

Reikia: Docker Desktop, .NET 10 SDK (backend kūrimui), Node 22 (web).

```sh
cp .env.example .env
docker compose up --build -d
docker compose ps          # visi servisai turi būti „healthy“
```

Gateway: <http://localhost:8080> (vienintelis portas, kurį naudoja web ir iOS). RabbitMQ UI: <http://localhost:15672>.

Demo duomenys (per REST API, kartoti saugu):

```sh
./tests/seed/seed.sh          # alice@synq.test (OWNER), bob@, carol@ – slaptažodis Synq-demo-1
```

### Live endpoint'ai (veikia prieš tikrą backend'ą)

Atnaujinti kiekvieno merge metu. Formos – tiksliai pagal `Synq.yaml`.

| Sritis | Endpoint'ai | Užduotis |
|---|---|---|
| Auth | `POST /users`, `POST /sessions`, `GET/DELETE /sessions/current`, `GET/PATCH /users/me`, `GET /users/{id}` | P-05 |
| Workspace'ai | `POST/GET /workspaces`, `GET /workspaces/{id}` | P-06 |
| Nariai | `GET /workspaces/{id}/members`, `POST /workspaces/{id}/members` (kvietimo priėmimas) | P-06 |
| Kvietimai | `POST/GET /workspaces/{id}/invitations`, `DELETE …/invitations/{id}`, `GET /invitations`, `GET /invitations/{token}` | P-06 |
| Kanalai | `POST/GET /workspaces/{id}/channels`, `GET/PATCH /channels/{id}`, `GET/POST /channels/{id}/participants`, `DELETE …/participants/{userId}` | P-08 |
| Pokalbiai | `GET/POST /workspaces/{id}/conversations`, `GET /conversations/{id}` | R-04 |
| Žinutės | `POST/GET /conversations/{id}/messages`, `GET/PATCH/DELETE /messages/{id}`, `GET /messages/{id}/replies` | R-02, R-03, R-06, R-07 |
| Reakcijos | `PUT/DELETE /messages/{id}/reactions/{emoji}` (shortcode'ai – `Synq.Common/Contracts/EmojiCatalog.cs`) | R-07 |
| Realus laikas | `GET /ws` (WebSocket: `workspace.select`, `heartbeat`, push kadrai) | R-05 |
| Skaitymo žymeklis | `PUT /conversations/{id}/read-cursor` | R-08 |
| Būsena | `GET /workspaces/{id}/presence`; vidiniai `PUT /internal/v1/sessions/{id}/heartbeat`, `DELETE /internal/v1/sessions/{id}` | R-09 |
| Paieška | `GET /workspaces/{id}/search/messages` (tik skaitomi pokalbiai) | A-07 |
| Pranešimai | `GET/PATCH /notifications`, `PATCH /notifications/{id}`; WS `notification.created` | A-08 |
| Vidiniai | `POST /internal/v1/sessions/validate`, `GET /internal/v1/access`, `GET /internal/v1/workspaces/{id}/users/{userId}/channel-ids` | P-05, P-09 |
| Vidiniai (Messaging) | `GET /internal/v1/conversations/{id}/access`, `GET /internal/v1/workspaces/{id}/users/{userId}/conversation-ids` | R-04 |
| Dar nėra | rolių keitimas, narių šalinimas, `ownership-transfers` (P-07); gateway limitai 429/413/504 (P-04, 2 sav.) | |

### Web

```sh
cd web
npm install
npm run mock     # 1 savaitė: Prism mock iš Synq.yaml (:4010)
npm run dev      # http://localhost:5173
```

`web/.env.development`: `VITE_API_TARGET=mock` (Prism) arba `backend` (gateway :8080).
Pasikeitus `Synq.yaml`: `npm run gen:api && npm run build`.

### Backend

```sh
cd backend
dotnet build Synq.slnx
dotnet test Synq.slnx      # integraciniams testams reikia veikiančio Docker
```

Naujas servisas prijungia bendrą biblioteką dviem eilutėmis – `builder.AddSynqDefaults("vardas")` ir
`app.UseSynqDefaults()` (klaidos, correlation id, JSON logai, health). Pilnas pavyzdys su DB, outbox ir
įvykių vartotoju – `src/Synq.Workspace/Program.cs`.

EF Core migracijos (taikomos automatiškai servisui startuojant):

```sh
dotnet tool restore
dotnet ef migrations add <Pavadinimas> --project src/Synq.Workspace --output-dir Data/Migrations
```

### iOS

Žr. [`ios/README.md`](ios/README.md). `SynqKit` testuojamas be Mac: `cd ios/SynqKit && swift test`.

## Architektūra

| Servisas | Kas | Užduotys | DB schema |
|---|---|---|---|
| `gateway` | YARP, sesijų tikrinimas, limitai | P-04 | – |
| `auth` | registracija, sesijos, profiliai | P-05 | `auth` |
| `workspace` | workspace'ai, nariai, kvietimai, kanalai, teisės | P-06 – P-09 | `workspace` |
| `messaging-1`, `messaging-2` | žinutės, WS, gijos, reakcijos | R-01 – R-08 | `messaging` |
| `presence` | online būsena (Redis) | R-09 | – |
| `search` | paieška (SHOULD) | A-07 | `search` |
| `notification` | pranešimai (SHOULD) | A-08 | `notification` |

Infrastruktūra: PostgreSQL (`:5432`), RabbitMQ (`:5672`, UI `:15672`), Redis (`:6379`).
Sprendimai – [`docs/adr/`](docs/adr).

## Taisyklės

- **`Synq.yaml` keičiamas tik PR'e kartu su kodu**; po to abu klientai iš naujo sugeneruoja tipus / modelius.
- **`AccessRules.cs` (Workspace) – vienintelė vieta teisių taisyklėms.** Kiti servisai klausia `/internal/v1/access`.
- Kiekvienas servisas rašo tik į savo DB schemą.
- Šakos: `feature/<ID>-trumpas-aprasas` (pvz. `feature/R-02-send-message`); PR su bent viena peržiūra.
- Ketvirtadienį – integracija: visi paleidžia `main` per `docker compose up`.

## Demo scenarijus

Žr. [`tests/demo/`](tests/demo) (I-09).
