# Utelogy connector runbook

How to connect, operate and troubleshoot the Utelogy (U-Manage) connector. The evidence behind every call, field and mapping is recorded in `docs/integrations/utelogy.md`. The connector passed its live acceptance check on 2026-12-11, after one finding was fixed, and is marked live-verified (results in `docs/phase-2-report.md` section 8). Run the check below again whenever a new account is connected or Utelogy changes its API.

Alarm text is Utelogy's own alert `Subject — Message`, shown word for word. Utelogy `Error` and `Critical` alerts appear as **Critical**.

**Alerts not tied to an asset or room** (for example a failed or delayed tether connection between the on-premises server and the cloud) appear on the instance's **account record**, named "Utelogy account … – alerts not tied to an asset or room". Their alarm text ends with Utelogy's target, for example `(Utelogy target: Server · …)`. An alert on an asset that is missing from Utelogy's asset list goes on its room instead, with `(Utelogy target not in the asset list: …)`. Since 2026-12-11 no active alert is skipped. Until then such alerts were only counted as `alerts-without-known-asset-or-room`.

## What it does

| Data | Source (see evidence register) | Shown as |
|---|---|---|
| Assets and rooms | `GET /api/asset/list`, `GET /api/room/list` | Monitoring records (`asset:{_id}`, `room:{_id}`) after reviewed discovery |
| Device status | Derived. Utelogy publishes no online/offline field | Room service not reporting → **Unknown**. Otherwise the worst active alert: none → Online, Warning → Warning, Critical/Error → **Critical** |
| Alarms | `GET /api/alert/list/active`; cleared alerts resolved through `GET /api/alert/list` (180-day window at most) | Alarms with the original Utelogy severity kept next to the mapped one |
| Alarm history | `GET /api/alert/list` read live, at most 31 days per request | Device page → "Alarm history from the platform". Nothing is stored |
| Acknowledge | `GET /api/alert/{id}/acknowledge` | Alarm **Acknowledge** button. Needs `RemoteActionsExecute` and is audited. It is never retried |

Not provided: performance metrics (metric keys are undocumented), links into the Utelogy portal (no documented URL format), rate limits (none published; the minimum polling interval is 300 s).

## First-time setup (System Administrator)

1. **Grant permissions deliberately.** Go to Access → Permission matrix and grant `IntegrationsManage` and `SecretsManage` to the role that will configure connectors. Grant `RemoteActionsExecute` only if operators should acknowledge alerts in Utelogy. Each grant is audited.
2. **Store the key.** Go to Secrets → Add a secret, for example name `utelogy-<customer code>` with purpose "Utelogy API key, <customer>". Paste the **raw API key** into **Value**: the value the U-Manage portal shows after "You will need this API Key for auth". Do **not** paste the `Basic …` Base64 version the portal also shows. The connector adds `Basic ` and the Base64 encoding itself, and refuses a stored value that starts with `Basic `. The value is encrypted with Data Protection/DPAPI and never shown again. Do not send keys by chat or email or put them in files.
3. **Create the instance.** Go to Integrations → Add instance (it is created disabled) → open it. Select the stored secret, leave Base URL empty (the documented default is `https://portal.utelogy.com`) unless Utelogy gave you another host, and Save.
4. **Test connection.** This reads the asset list once and reports the HTTP status or the number of assets. A 401 or 403 means the key is wrong or revoked.
5. **Map the account.** Use Find accounts → choose the customer → Map, then **Verify**. One Utelogy key or account maps to one customer (Prosirius decision). Items whose `AccountKey` belongs to another account are dropped and counted.
6. **Discovery review.** Use Discovery → Run discovery → review the proposed additions → Apply approved. Nothing becomes a monitoring record without approval. Records are never merged with records from other platforms. **Approve the account record** ("Utelogy account … – alerts not tied to an asset or room"): without it, alerts on servers, tether connections and other non-asset targets are held as "awaiting discovery review" and not shown.
7. **Enable.** Tick Enabled and Save. The first poll is scheduled immediately; after that it runs at the instance interval (default 300 s; device and customer overrides can shorten it, never below 300 s).

## Live acceptance check (first real key)

Record the results in `docs/phase-2-report.md`. Confirm the open discrepancies D1–D4 from the evidence register:

- [ ] D1: the `Authorization: Basic Base64(key)` header is accepted (Test connection succeeds).
- [ ] D2/D3: asset, room and alert lists are parsed. Check the poll summary on the instance page for `unrecognised-items`, `room-list-unrecognised` or `duplicate-items` warnings.
- [ ] D4: note whether any alert carries severity `Ok`.
- [ ] Counts match what the Utelogy portal shows for the same account (assets, rooms, active alerts).
- [ ] A cleared alert in Utelogy clears here on the next poll.
- [ ] Optional, only with permission from the customer: acknowledge one test alert and confirm it in the portal.

The connector status (`UtelogyManifest`) was changed to live-verified on 2026-12-11, after this check passed with no open findings.

## Operating

- **Instance page:** health, last success, next poll, recent polls (`JobExecution`) with counts and warnings.
- **System page:** per-instance poll duration, counts and failures since the last restart; polls currently running.
- **Failures:** a failed poll marks the instance **Disconnected**. Its records show **Unknown** and are excluded from status totals until the next successful poll. Retries back off: interval × 2^(n−1), at most 30 min. Rate limiting (HTTP 429 or `RateLimitExceeded`) is retried within a poll, honouring `Retry-After` up to 60 s.
- **Removed devices:** a removal shows up as a proposed change in the next discovery run. Approving it retires the record and clears its alarms.
- **Key rotation:** Secrets → Rotate. The next poll uses the new version; no restart is needed.
- **Disable:** untick Enabled. Polling stops and records show Unknown.

## Troubleshooting

| Symptom | Likely cause | Action |
|---|---|---|
| "Authentication failed (HTTP 401)" | Wrong, expired or revoked key | Rotate the secret with a new key from Utelogy |
| "No Utelogy API key is configured" | No secret selected, or the secret was deleted | Select or re-create the secret |
| "The stored secret is the 'Basic …' Authorization header" | The `Basic …` Base64 value was stored instead of the key | Secrets → Rotate, and paste the raw API key |
| "No verified customer mapping" | The mapping exists but is not verified | Verify the mapping |
| Poll succeeds but nothing is shown | Discovery not applied | Run discovery and apply |
| `items-for-other-account` warnings | The key can see more than one account | Expected with partner keys. Only the mapped account is used |
| "1 awaiting discovery review" after the 2026-12-11 update | The account record has not been approved yet | Run discovery and approve the account record |
| `alerts-without-known-asset-or-room` warnings | Builds before 2026-12-11 skipped these alerts | Update, then run discovery and approve the account record |
| `duplicate-items` warnings | Utelogy returned the same asset, room or alert ID more than once | The first copy is used and the rest are skipped. Report it to Utelogy if it persists |
| Timeout or HTTP 5xx | Utelogy or network outage | Automatic backoff. Check outbound HTTPS from the host to the base URL |
