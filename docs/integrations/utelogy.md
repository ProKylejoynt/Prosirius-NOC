# Utelogy U-Manage (Cloud) REST API — integration evidence

- **Connector type key:** `utelogy`
- **Planned phase:** Phase 2
- **Requirements:** Master §11.2; Q9–Q14, Q76
- **Evidence status: SUFFICIENT TO IMPLEMENT, LIVE VERIFICATION PENDING (2026-12-09).** The guide (UG) and the Swagger definition (SW) establish:
  - authentication, every endpoint and its parameters;
  - complete alert, asset and room models, including alert severity, state, occurred/cleared times and message;
  - the error wrapper, including a `RateLimitExceeded` code.

  Several points conflict or are untyped and are listed under *Discrepancies*. They must be confirmed against a live account before acceptance. Not established: numeric rate limits, a device online/offline field, metric key meanings, and source-link formats. **Connector not implemented yet. Live acceptance: Blocked until an API key for a sanctioned account is configured.**

## Sources

| Ref | Document | Version / date | Where |
|---|---|---|---|
| **UG** | *U-Manage REST API Developers Guide*, Utelogy, marked "Confidential" | 21 June 2023, 9 pages | `docs/integrations/vendor/utelogy/U-Manage REST API Developers Guide.pdf`, supplied by Prosirius on 2026-12-09. **Not committed:** `docs/integrations/vendor/` is git-ignored because vendor documents are confidential. |
| **SW** | Swagger **2.0** definition "Utelogy.Rest.Gateway.Portal", `info.version` `v1`, `host` `portal.utelogy.com`, `schemes` `https`. 14 paths, 15 definitions. | Saved by Prosirius from `https://portal.utelogy.com/swagger/docs/v1` on 2026-12-09 (SHA-256 prefix `6dc4bae40bad2f11`) | `docs/integrations/vendor/utelogy/Swagger-v1.json` (git-ignored) |

Page numbers refer to UG. Screenshots in UG were read directly; some are truncated, so only fields that are visible are recorded below.

## Evidence register

| Item | Kind | Evidence (UG page) | Verified by / date | Notes |
|---|---|---|---|---|
| API key from the U-Manage portal: **Resources → Integrations**. Keys are **specific to the account** they were issued for. | auth | UG §2.1, p.4 (text + screenshot) | Claude (from UG), 2026-12-09 | Key format illustrated as `999-9999-99:<guid-like>`. |
| `Authorization: Basic <Base64("<API key>")>` header. The portal shows the ready-made Base-64 value. | auth | UG §2.1 item 4, p.4; screenshot "Add "Basic " in front of API Key, then do a Base-64 encoding…" | Claude, 2026-12-09 | The connector will use this header. Swagger lists the parameter as header `Authorization`, "access token". |
| Alternative: `?api_key=<key>` query parameter (shown in Swagger's generated request URL) | auth | UG p.6 screenshot (Request URL / Curl) | Claude, 2026-12-09 | **Will not be used**: keys in URLs leak into logs and proxies. |
| No token expiry, refresh or OAuth flow is described. | auth | UG §2 (absence) | Claude, 2026-12-09 | Treat a 401/403 as "credential invalid", with no automatic renewal. |
| Base URL = the U-Manage portal URL, for example `https://demo.utelogy.com`, `http://portal.utelogy.com` (UG examples); endpoints under `/api/…` | base URL | UG §2.2, p.4; p.6 screenshot shows `https://demo.utelogy.com/api/alert/list/active` | Claude, 2026-12-09 | The connector will require **https**. The Prosirius portal URL is not yet supplied. |
| `GET /api/alert/list/active` — active (unacknowledged, open) alerts | endpoint | UG §3 p.8; p.5–6 screenshots | Claude, 2026-12-09 | Returns a JSON **array** (p.6 response body). |
| `GET /api/alert/list?occurredFrom=&occurredTo=` — all alerts; with both empty, *all logged alerts for the account* | endpoint | UG p.6 note; screenshots | Claude, 2026-12-09 | Times **UTC**, as `MM/DD/YYYY h:mm:ss AM/PM` or ISO `YYYY-MM-DDTHH:mm:ss.fffZ`. The connector will use ISO. Candidate source history for alerts. |
| `GET /api/alert/{id}/acknowledge` — acknowledge an alert | **remote action** | UG §3 p.8; p.5 screenshot (**GET**) | Claude, 2026-12-09 | A state-changing GET. Only behind the remote-action permission, with confirmation and audit. The response is not documented. |
| `GET /api/asset/list`, `GET /api/asset/{id}` | endpoint | UG §3 p.8 | Claude, 2026-12-09 | **Response schema not shown.** |
| `GET /api/room/list`, `GET /api/room/{id}`, `GET /api/room/{id}/alerts` | endpoint | UG §3 p.8; p.7 screenshot (`/api/room/{id}`, path `id` string) | Claude, 2026-12-09 | `/api/room/{id}` example begins with an envelope (`MessageType`, `Sequence`, `SessionID`, `UserAuthKey`, `Target`, `TimeStamp`, `Originated`, `ResponseTo`, `ResponseCode`…); the room fields are not visible. |
| `GET /api/gdl/manufacturer/list`, `/devicekind/list`, `/featurekind/list`, `/driver/list`, `/driver/search/{keywords}`, `/driver/{filename}` (Global Driver Library) | endpoint | UG §3 p.8–9 | Claude, 2026-12-09 | Reference data. Not needed for monitoring. |
| IDs for `{id}` parameters are the object's `"_id"` value (the last property of the JSON object) | field | UG p.7 note + screenshot | Claude, 2026-12-09 | Example alert `_id` `645ad733c91318f5f3d633a1` (24 hex characters). |
| Alert fields visible: `AccountKey`; `TargetInfo.{Target ("Asset"/"None"…), TargetID, Description, ClmID, DeviceKindCode, ManufacturerCode, RoomName, RoomKind, RoomID, DeviceKindName, ManufacturerName, AssetID, SerialNumber, Reference, ModelName, Room}`; `Acknowledged`, `AcknowledgeUserID`, `AcknowledgeUser`, `AcknowledgeDate`, `AlertKind` (example `"Condition"`), `_id` | field | UG p.6 (example value + live response), p.7 | Claude, 2026-12-09 | **Severity, message text, occurred/cleared timestamps and state are not visible** in UG. The full model is in SW. |
| `ClmService.{ClmID, StatusTimestamp, IsReporting, CreateTimestamp, HostName, ExecState ("Running")}` inside an alert object | field | UG p.7 screenshot | Claude, 2026-12-09 | Appears to describe the reporting CLM service. Its meaning is not documented. |
| Error response: `404 NotFound` with body `{"Request": {}}` | error | UG p.6 screenshot | Claude, 2026-12-09 | Other status codes are not documented. |
| Responses are JSON (`application/json; charset=utf-8`, gzip) | format | UG p.6 response headers; SW `produces` `application/json`, `text/json` | Claude, 2026-12-09 | |
| Prosirius portal host `portal.utelogy.com`, https only | base URL | SW `host`, `schemes` | Claude, 2026-12-09 | Default base URL; it stays configurable. |
| Every operation takes optional header `Authorization` ("access token"); `securityDefinitions.apiKey` = header named `apiKey` | auth | SW paths, `securityDefinitions` | Claude, 2026-12-09 | See Discrepancy D1. |
| **No paging parameters** on any list operation | paging | SW paths (only `Authorization`, plus `occurredFrom`/`occurredTo` on `/api/alert/list`) | Claude, 2026-12-09 | Lists are fetched whole. Alert history is fetched in bounded time windows. |
| **Alert** (`AlertProtocolDocument` / `AlertDocument`): `AccountKey`, `TargetInfo`, `LocationID`, `LocationName`, `State` ∈ {`None`,`Active`,`History`}, `Feature`, `Subject`, `Severity` ∈ {`Ok`,`Error`,`Warning`,`Critical`}, `Occurred` (date-time), `Cleared` (date-time), `Message`, `Acknowledged`, `AcknowledgeUserID`, `AcknowledgeUser`, `AcknowledgeDate`, `AlertKind` ∈ {`Condition`,`Event`} (AlertDocument only), `_id` | field | SW definitions | Claude, 2026-12-09 | Source identity = `_id`. Original severity is preserved. |
| **TargetInfo**: `Target` (enum incl. `Asset`, `Room`, `Location`, `Server` …), `TargetID`, `Description`, `ClmID`, `DeviceKindCode`, `ManufacturerCode`, `RoomName`, `RoomKind`, `RoomID`, `DeviceKindName`, `ManufacturerName`, `AssetID`, `SerialNumber`, `Reference`, `ModelName`, `Room` (RoomDocument) | field | SW definitions | Claude, 2026-12-09 | Links an alert to an asset and/or room. |
| **Asset** (`AssetDocument`): `AccountKey`, `RoomID`, `RoomName`, `RoomKind`, `DeviceID`, `LocationID`, `LocationName`, `Reference`, `DeviceKindCode`, `DeviceKindName`, `ManufacturerCode`, `ManufacturerName`, `Notes`, `ModelName`, `CreateTimestamp`, `ClmID`, `Metrics[]`, `Alerts[]`, `_id` | field | SW definitions | Claude, 2026-12-09 | Source identity = `_id`. **No serial-number or online/offline field** on the asset itself. |
| **Room** (`RoomDocument`): `AccountKey`, `ClmService`, `ScheduleService`, `Name`, `ClmName`, `IsPool`, `IsManual`, `LocationID`, `LocationName`, `Metrics[]`, `Alerts[]`, `_id` | field | SW definitions | Claude, 2026-12-09 | |
| **ClmService**: `ClmID`, `StatusTimestamp`, `IsReporting` (bool), `CreateTimestamp`, `HostName`, `ExecState` ∈ {`Stop`,`Standby`,`Running`}, `ClusterID`, `ClusterName` | field | SW definitions; UG p.7 example | Claude, 2026-12-09 | Room-level reporting health of the Utelogy control service. |
| **MetricValue**: `MetricKey`, `Value` (untyped object), `Timestamp`, `LastReportedTimestamp`, `IsOverridden` | field | SW definitions | Claude, 2026-12-09 | Metric **keys are not enumerated** in any document. |
| **Packet** wrapper (used by `/api/asset/{id}`, `/api/room/list`, `/api/room/{id}`, `/api/room/{id}/alerts`, `/api/alert/{id}/acknowledge`, GDL driver calls): `MessageType`, `Sequence`, `SessionID`, `UserAuthKey`, `Target`, `TimeStamp`, `Originated`, `ResponseTo`, `ResponseCode` ∈ {`None`,`InvalidRequest`,`BadPacket`,`Ok`,`Error`,`TransportError`,`AuthenticationError`,`ServerError`,`UnknownMessage`,`NotImplemented`,`Queued`,`NotFound`,`NotAvailable`,`RateLimitExceeded`}, `Content` (untyped object), `MAC`, `Errors.Errors[]` (`Context`, `Title`, `Detail`, `ErrorLevel`), `HasErrors` | field / error | SW definitions | Claude, 2026-12-09 | `RateLimitExceeded` shows that rate limiting exists; **the limits are not documented**. `UserAuthKey` and `MAC` are never stored or logged. |

## Discrepancies to confirm against a live account

| # | Conflict | Sources | Connector behaviour until confirmed |
|---|---|---|---|
| D1 | Auth header: UG documents `Authorization: Basic <Base64(key)>`; SW `securityDefinitions` names a header `apiKey` (each operation also lists `Authorization`) | UG p.4; SW | Send `Authorization: Basic …` (explicitly documented, shown in the portal). The connection test reports an authentication failure clearly if it is rejected. 2026-12-09: the U-Manage portal's API key page (screenshot supplied by Prosirius; the key itself is not recorded) shows the same scheme, "Basic " + Base64(raw key), alongside the raw key. The connector therefore stores the raw key and refuses a stored "Basic …" value. **Closed 2026-12-11 (live):** three instances on three customer accounts have polled with `Authorization: Basic Base64(raw key)` since 2026-12-09 13:27Z, about 1,330 polls with no authentication failure (service log). |
| D2 | `/api/alert/list[/active]` and `/api/asset/list`: SW declares a **single object**; UG p.6 live response is a JSON **array** | SW; UG p.6 | Accept an array (observed); accept a single object as a one-item list; anything else is a malformed payload. **Closed 2026-12-11 (live):** the lists parse; no poll failed as malformed and Prosirius saw no `unrecognised-items` or `duplicate-items` warnings on the instance pages. |
| D3 | `Packet.Content` is untyped (`/api/room/list`, `/api/room/{id}`, `/api/asset/{id}`) | SW | Parse `Content` as `RoomDocument`(s) / `AssetDocument` only if it matches those models; otherwise record "unrecognised payload" and do not invent fields. **Closed 2026-12-11 (live):** no `room-list-unrecognised` warning on any instance (Prosirius); asset and room counts match the portal. |
| D4 | `Severity` value `Ok` on an alert | SW | Mapped to Information (see mapping). Confirm whether `Ok` alerts appear as active. **Still open 2026-12-11:** not reported in the live check. Because `Ok` is mapped, it would not raise a warning, so look for original severity `Ok` on the Alarms page. Low impact either way. |

## Not established (blocks implementation)

| Needed for Phase 2 | Status | How to close |
|---|---|---|
| Alert severity, message, occurred/cleared, state; asset and room models | **Closed** by SW (2026-12-09) | — |
| **Asset online/offline** | **No such field** in UG or SW. Assets carry `Metrics` (undocumented keys) and active `Alerts`; rooms carry `ClmService.IsReporting`/`ExecState` | Status must be derived by a documented rule (pending Prosirius decision), or shown from metric keys an administrator selects after live discovery |
| **MSP / multiple customers:** keys are per account | **Answered by Prosirius (2026-12-09):** each customer is a separate U-Manage account with **its own API key**. So one connector credential maps to one NOC customer; "customer discovery" means confirming the `AccountKey` behind each key | — |
| Paging | **Closed:** SW defines no paging parameters | — |
| Numeric rate limits | Not documented (SW only defines `RateLimitExceeded`) | Utelogy to confirm. Until then: polling every 5 minutes or longer, one call at a time per account, and back-off on `RateLimitExceeded` / HTTP 429 |
| Source-portal deep-link format for a room/asset/alert | Not documented | Utelogy to confirm, or omit links |
| Device history beyond alert history | Not documented | Fallback history (90 days) is kept locally where needed |
| Prosirius portal base URL and an API key for a sanctioned (test or production) account | Not supplied | Enter through the secure configuration, never in chat or the repo |

## Current behaviour

- The integration type is registered, and its manifest declares every capability **Unverified** (`ConnectorManifest.AwaitingDocumentation`).
- Administrators can create an instance record, but **cannot enable it**. The server rejects enabling a type with no implementation.
- The UI shows **Not configured**. No data is collected and no values are displayed.

## Prosirius decisions (2026-12-09)

| Topic | Decision |
|---|---|
| Customers | One U-Manage account, and one API key, per customer. One connector credential maps to exactly one NOC customer. |
| Severity mapping | `Critical` → Critical; `Error` → **Critical**; `Warning` → Warning; `Ok` → Information. The original Utelogy severity is always stored and shown. |
| Device (asset) status | Derived, and labelled "derived from Utelogy alerts". It is the worst mapped severity of the asset's **active** alerts (none → OK). If the asset's room reports `ClmService.IsReporting = false`, the device shows **Unknown** instead of OK. Room status uses the same rule over room-targeted alerts. Metric-based fields may be added once live keys are discovered and selected by an administrator. |
| Remote action | **Acknowledge alert** (`GET /api/alert/{id}/acknowledge`) is offered. It is gated by the remote-action permission (not granted by default), confirmed in the UI, and audited. |
| Alerts not tied to a discovered asset or room (2026-12-11) | **Every active alert is shown.** Live, a tether-connection Error (the on-premises server's messages to the cloud failing or delayed) targeted neither a discovered asset nor a room and was skipped; Prosirius confirmed NOC engineers must see these. Rule: the alert goes on its asset (`TargetInfo.AssetID`, or `TargetID` when `Target` = `Asset`) if that asset was discovered; else on its room (`RoomID`, or `TargetID` when `Target` = `Room`) if discovered; else on a NOC **account record**, one per mapped account (`account:{AccountKey}`), proposed by discovery like any record. When an alert is not on its own asset or room, Utelogy's `TargetInfo.Target` and `Description` are appended to the alarm text. The account record is a NOC construct, not a Utelogy object, and carries no source attributes. |
| Vendor documents | Kept out of git (`docs/integrations/vendor/` is ignored) and cited here by name, version and page. |
