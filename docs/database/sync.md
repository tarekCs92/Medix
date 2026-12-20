# Schema `sync`
Protocol: `docs/SYNC.md`.

## sync.outbox · planned · Edge, `local`
| column | type | notes |
|---|---|---|
| seq | bigint identity | PK; push order |
| message_id | uuid | unique; idempotency key sent to cloud |
| type | text | e.g. `sales.invoice.posted`, `catalog.product.upserted` |
| aggregate_id | uuid | |
| schema_version | int | |
| payload | json | full aggregate snapshot |
| created_at | datetimeoffset | |
| status | text | `pending` `sent` `rejected` |
| attempts | int | |
| last_error | text null | |
| sent_at | datetimeoffset null | |
Written by the outbox interceptor in the same transaction as the business change. Sent rows purged after 30 days.

## sync.inbox · planned · Cloud, `local`
`message_id uuid PK`, `node_id`, `tenant_id`, `type`, `received_at`, `result` (`applied` `duplicate` `rejected`), `error null`.

## sync.state · planned · Edge, `local`
`stream text PK` (`platform`, `shared`), `cursor bigint`, `last_pull_at datetimeoffset`.

## sync.conflicts · planned · Cloud (+ copy on Edge), `local`
`id`, `tenant_id`, `entity`, `entity_id`, `winner_payload json`, `loser_payload json`, `winner_node_id`, `loser_node_id`, `detected_at`, `reviewed_by null`, `reviewed_at null`.

## Change tracking (Cloud)
Every syncable table has `row_version rowversion` (SQL Server, auto-incremented per database on insert/update). Pull = `WHERE row_version > @cursor AND row_version < MIN_ACTIVE_ROWVERSION()` ordered by row_version, so rows from still-open transactions are never skipped. Cursor stored on Edge as `bigint` (`sync.state.cursor`).
