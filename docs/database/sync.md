# Schema `sync`
Protocol: `docs/SYNC.md`.

## sync.outbox · implemented: InitialSync · Edge, `local`
| column | type | notes |
|---|---|---|
| seq | bigint identity | PK; push order |
| message_id | uuid | unique; idempotency key sent to cloud |
| type | text(100) | e.g. `sales.invoice.posted`, `catalog.product.upserted` |
| aggregate_id | uuid | |
| schema_version | int | |
| payload | json | full aggregate snapshot |
| created_at | datetimeoffset | |
| status | text(16) | CHECK `pending` `sent` `rejected` |
| attempts | int | |
| last_error | text(1000) null | |
| sent_at | datetimeoffset null | |
Written by `OutboxInterceptor` in the same transaction as the business change. Sent rows purged after 30 days.

## sync.inbox · implemented: InitialSync · Cloud, `local`
`message_id uuid PK`, `node_id`, `tenant_id`, `type(100)`, `received_at`, `result(16)` (CHECK `applied` `duplicate` `rejected`), `error(1000) null`.

## sync.state · implemented: InitialSync · Edge, `local`
`stream text(32) PK` (`platform`, `shared`), `cursor bigint`, `last_pull_at datetimeoffset null`.

## sync.conflicts · implemented: InitialSync · Cloud (+ copy on Edge), `local`
`id uuid PK`, `tenant_id`, `entity(100)`, `entity_id`, `winner_payload json`, `loser_payload json`, `winner_node_id null`, `loser_node_id null`, `detected_at`, `reviewed_by null`, `reviewed_at null`.

## sync.edge_config · implemented: InitialSync · Single-row (`id = 1`), `local`
Stores Edge activation state (`node_id`, `tenant_id`, `tenant_slug`, `tenant_name_ar`, `branch_id`, `branch_code`, `branch_name`, `cloud_url`, `node_secret`), offline licence verification (`licence_public_key_pem`, `licence_token`, `licence_valid_until`, `last_seen_utc`), sync telemetry (`clock_offset_ms`, `is_online`, `min_supported_version`, `update_required`, `last_heartbeat_at`, `last_push_at`, `last_pull_at`, `last_error`), and on Cloud optionally persists the auto-generated ECDSA P-256 signing key (`server_signing_private_key_pem`).

## Change tracking (Cloud)
Every syncable table has `row_version rowversion` (SQL Server, auto-incremented per database on insert/update). Pull = `WHERE row_version > @cursor AND row_version < MIN_ACTIVE_ROWVERSION()` ordered by row_version, so rows from still-open transactions are never skipped. Cursor stored on Edge as `bigint` (`sync.state.cursor`).
