# Offline-first & Sync

Status: **implemented (S8)** (2026-12-21). Tables: `docs/database/sync.md`.

## Goals
- A branch sells, buys, counts and closes shifts with zero internet, for days.
- When online, data reaches the cloud within ~30 s; owner dashboards and (Phase 3) the storefront see near-real stock.
- No double-applied data, no lost data, no silent overwrites.

## Core rules
1. **Single writer per branch.** Branch-owned and ledger data is written only on that branch's Edge node. Cloud never edits it.
2. **App-generated sequential GUIDs** everywhere → rows created offline never collide; outbox order comes from its `seq` identity column.
3. **Append-only ledgers** (stock movements, supplier/customer ledgers, cash movements, payments). Balances are derived.
4. **Posted documents are immutable.** Fixes = new documents (returns, adjustments).
5. **State-based messages**: a message carries the full aggregate snapshot (e.g., invoice + lines + movements + payments), applied atomically.
6. **Idempotent apply**: every message has a unique `message_id`; receiver records it in `sync.inbox`; duplicates are ignored.

## Sync classes (every table declares one; shown in docs/database)
| Class | Written by | Direction | Conflict handling |
|---|---|---|---|
| `platform` | Cloud (platform admin) | Cloud → Edge | none (read-only on Edge) |
| `shared` | Cloud or any branch of the tenant | both | Last-Writer-Wins on `updated_at`, loser logged in `sync.conflicts` |
| `branch` | that branch's Edge only | Edge → Cloud | none |
| `ledger` | that branch's Edge only, insert-only | Edge → Cloud | none (insert-if-absent) |
| `local` | each node for itself | not synced | derived/recomputable (balances, sequences, tokens) |

MVP: an Edge pulls only `platform` + `shared` for its tenant. It does not pull other branches' data (needed later for inter-branch transfers).

## Flow
```
Local write (one DB transaction):
  business rows  +  sync.outbox row (aggregate snapshot, message_id = GUID, seq = identity)

SyncWorker on Edge (every 15 s when online, immediately after a post if online):
  1. heartbeat → server time (clock offset), licence token, protocol version check
  2. PUSH  outbox in seq order, batches ≤ 200 messages
           cloud applies each in its own transaction, records inbox; row_version advances automatically
           returns per-message result: applied | duplicate | rejected(reason)
  3. PULL  per stream (platform, shared) where row_version > cursor AND < MIN_ACTIVE_ROWVERSION(), page 1000
           apply LWW; skip rows that have a pending outbox message (cloud will arbitrate)
           save cursor after each page
```

## Endpoints (Cloud)
| Method | Path | Purpose |
|---|---|---|
| POST | `/api/sync/activate` | activation code → node_id + node secret |
| POST | `/api/sync/token` | node credentials → short-lived node JWT |
| GET | `/api/sync/heartbeat` | server time, licence token, min supported edge version, commands |
| POST | `/api/sync/push` | batch of outbox messages |
| GET | `/api/sync/pull?stream=&cursor=&limit=` | changed rows for a stream |
| GET | `/api/sync/bootstrap?part=` | full snapshot for a new/restored node (platform, shared, own branch data) |
Header `X-Medix-Sync-Version` on all calls; cloud supports current and previous protocol version.

## Message format
```json
{ "messageId": "guid", "nodeId": "...", "tenantId": "...", "branchId": "...",
  "type": "sales.invoice.posted", "schemaVersion": 1,
  "occurredAt": "2026-12-19T10:00:00Z",
  "payload": { "invoice": {...}, "lines": [...], "movements": [...], "payments": [...] } }
```
Shared-entity edits use type `<module>.<entity>.upserted` with the full row.

## Ordering & dependencies
- Outbox is pushed strictly in `seq` order; cloud stops the batch at the first message failing on a missing FK and retries later (e.g., new customer must land before the invoice that uses it; both are in order anyway).
- `rejected` messages (validation/business) stop the queue and raise an alert in the owner UI; they never get silently dropped.

## Enforcement of the single writer
`IDocumentNumberGenerator` runs for every posted document and refuses: on Cloud, a branch with an active Edge node (`sync.branch_on_edge`); on Edge, any branch but its own (`sync.other_branch`). Both are HTTP 409.

## Payload notes
- `sales.return.posted` carries its refund `payments`, so Cloud reports show the same cash as the branch. Messages from an older Edge without them still apply.
- `purchasing.purchase_order.upserted` carries the order with its lines, resent when its status or received quantity changes.
- `inventory.product_location.upserted` and `inventory.price_change.upserted` (document + new batch prices).
- `sales.delivery_order.upserted` and `customers.customer_refill.upserted` (branch), `customers.loyalty_ledger.inserted` and `identity.activity_log.inserted` (ledger).
- Collecting a delivery changes only `payments`, so the invoice message is sent again and Cloud adds the payment rows it lacks.
- Added optional fields, old messages still apply: user `pinHash`, product `isReturnable` (missing = true), invoice loyalty fields. PIN failures and lockout stay local.
- `sales.held_carts`, `inventory.shortage_notes`, `purchasing.supplier_import_profiles` and `purchasing.supplier_item_matches` are `local`: never sent.

## LWW details (shared class)
- `updated_at` stamped with node clock corrected by the heartbeat offset.
- Cloud compares incoming `updated_at` with stored; newer wins; equal → higher node_id wins (deterministic). Loser stored in `sync.conflicts` for review.
- Recommended UX: editing existing shared master data (prices on products, user roles) shows a warning when offline.

## Offline auth & licence
- Edge pulls users (password hashes, roles, permissions) as `shared` data → staff can log in offline; Edge signs its own JWTs with a node key.
- Heartbeat returns an **ECDSA P-256** signed licence token (`base64url(json).base64url(sig)`) `{tenantId, branchId, nodeId, planCode, features, issuedAt, validUntil = now + 14 days}`. Cloud uses `Sync:LicencePrivateKeyPem` or auto-generates and persists a keypair in `sync.edge_config`; Edge verifies offline using `licence_public_key_pem` with backward clock-rollback protection (`last_seen_utc`). Expired → no new sales/purchases (`ILicenceGuard`); reports, returns lookup and shift close still allowed. UI warns from day 10.

## Document numbering
`{branch_code}-{prefix}{yy}-{seq:000000}`, e.g. `B01-S26-000123` (S=sale, P=purchase, R=sales return, PR=purchase return, PO=purchase order, PC=price change, C=count). Sequence lives on the branch's writer (`identity.document_sequences`, class `local`), so offline numbering never collides.

## Cloud stock for storefront (Phase 3)
Cloud balance = SUM of pushed movements. Storefront shows an item only if the branch heartbeat is < 2 min old; orders go to the Edge over SignalR and are accepted/rejected there (the Edge is the stock authority).

## Failure cases to test (S8)
- Network drops mid-push (some applied) → resend → duplicates ignored.
- Full offline day with 500+ invoices → push in order, cloud balances equal Edge balances.
- Same customer edited offline on two branches → LWW + conflict row.
- Edge disk lost → reinstall → bootstrap restores branch data from cloud; only unsynced outbox lost (mitigated by frequent push + daily local backup).
- Edge clock wrong by hours → offset correction keeps LWW sane; ledger order uses outbox seq.
- Edge on old version → heartbeat forces update before pushing new message schema.
