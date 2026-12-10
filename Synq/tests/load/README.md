# Apkrovos testas (A-09)

`messaging.js` – k6 scenarijus realaus laiko žinutėms per gateway: REST siuntimas ir pristatymas per WebSocket.

## Ką daro

1. `setup()` per REST API sukuria savininką, workspace `Load <RUN_ID>`, viešą kanalą `#load` ir `VUS` vartotojų,
   kurie prisijungia per kvietimus ir įstoja į kanalą.
2. Kiekvienas virtualus vartotojas atidaro `/api/v1/ws` su savo `synq_session`, siunčia `workspace.select`,
   `heartbeat` kas 10 s ir `DURATION_S` sekundžių kas `SEND_EVERY_S` siunčia žinutę į `#load`.
3. Gavęs kito vartotojo `message.created`, matuoja pristatymo laiką nuo išsiuntimo (laikas įrašytas tekste,
   todėl k6 turi veikti viename kompiuteryje), tikrina dublikatus ir `seq` tvarką.

## Paleidimas

Reikia veikiančio `docker compose up` (gateway `:8080`).

```sh
k6 run tests/load/messaging.js
```

Be įdiegto k6 – per Docker (Windows / macOS):

```sh
docker run --rm -i -e BASE_URL=http://host.docker.internal:8080 grafana/k6 run - < tests/load/messaging.js
```

## Parametrai

| Kintamasis | Numatyta | Kas |
|---|---|---|
| `BASE_URL` | `http://localhost:8080` | Gateway adresas |
| `VUS` | `20` | Vartotojų (ir WS jungčių) skaičius |
| `DURATION_S` | `120` | Kiek sekundžių kiekvienas siunčia |
| `SEND_EVERY_S` | `2` | Tarpas tarp vieno vartotojo žinučių (limitas – 20 žinučių per 10 s) |
| `DELIVERY_P95_MS` | `1000` | Riba: p95 pristatymo laikas |
| `SEND_P95_MS` | `500` | Riba: p95 `POST /conversations/{id}/messages` atsakymo laikas |
| `RUN_ID` | laiko žyma | Vartotojų ir workspace pavadinimų priesaga |

## Ribos (thresholds)

Testas nepavyksta, jei:

- `message_delivery_ms` p95 ≥ `DELIVERY_P95_MS`;
- `http_req_duration{name:send}` p95 ≥ `SEND_P95_MS`;
- priimtų žinučių mažiau nei 99 % (`message_send_ok`) arba WS `session.ready` gauta mažiau nei 99 % jungčių;
- yra bent vienas dublikatas (`messages_duplicate`) arba žinutė atėjo ne `seq` tvarka (`messages_out_of_order`).

Dvi Messaging instancijos aptarnauja jungtis be „sticky“ sesijų, todėl tas pats testas tikrina ir pristatymą tarp
instancijų.
