# Synq iOS (Augustinas, I-01 – I-09)

- `Synq.xcodeproj` ir `Synq/` (SynqApp.swift, Info.plist su `NSAllowsLocalNetworking = YES`, Config.swift)
  kuriami Xcode'e ant Mac (I-01) – šiame skelete jų dar nėra.
- `SynqKit/` – Swift Package, kurį galima kurti ir testuoti be Xcode projekto: `cd SynqKit && swift test`.
- Modeliai (`Models/`) – Codable pagal `../Synq.yaml`.
- `Realtime/SeqTracker.swift` – tie patys principai kaip `web/src/realtime/seqTracker.ts`.

## SynqKit (I-02) – kas jau yra

- `Models/` – visi kliento modeliai pagal `Synq.yaml` (auth, workspace'ai, nariai, kvietimai, kanalai, pokalbiai,
  žinutės, reakcijos, read cursor, presence, paieška, pranešimai). Datos – ISO-8601 su milisekundėmis (`SynqJSON`).
- `API/APIClient.swift` – async/await REST klientas per gateway (`APIClient(baseURL: URL(string: "http://localhost:8080")!)`).
  Visos klaidos – `SynqError`: `message` rodyti vartotojui, `code` – logikai, `correlationId` – loguose,
  `requiresSignIn` – grįžti į prisijungimą. Sesijos cookie tvarko URLSession automatiškai.
- WebSocket klientas (`Realtime/`) – dar nepadarytas.

Testai be Mac (Windows/Linux): `swift test` – modelių dekodavimas ir užklausų forma be tinklo.
Prieš tikrą backend'ą (`docker compose up`): `SYNQ_LIVE_URL=http://localhost:8080 swift test --filter LiveAPITests`.

