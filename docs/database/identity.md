# Schema `identity`
Branches, edge nodes, users, permissions, numbering.

## identity.branches · implemented: AddBranchesRolesAndRefreshTokens · sync `shared`
BASE +
| column | type | notes |
|---|---|---|
| code | text | unique per tenant, e.g. `B01`; prefix of document numbers |
| name | text | |
| address, city, area | text null | |
| phone | text null | |
| lat, lng | numeric(9,6) null | Phase 3 nearby search |
| operation_mode | text | `edge` (default) / `cloud` (future) |
| is_main | bool | |
| is_active | bool | |
| settings | json | `nearExpiryDays` (60), `priceRounding` (0.25), `allowNegativeStock` (false), `maxCashierDiscountPercent` (10), receipt header/footer, VAT display, `returnDays` (0 = no limit), `loyaltyEarnPer` (pounds per point, 0 = off), `loyaltyPointValue`, `loyaltyMinRedeem`, `deliveryFee` (suggested). Saving keeps unknown keys |

## identity.nodes · implemented: AddEdgeNodes · Cloud only
An activated (or pending activation) Edge installation.
| column | type | notes |
|---|---|---|
| id | uuid | PK |
| tenant_id, branch_id | uuid | FK `identity.branches` (Restrict); one active node per branch (MVP) |
| name | text(100) | e.g. "Branch PC" |
| activation_code_hash | text(128) null | unique filtered NOT NULL; SHA-256 of one-time 12-char code |
| activation_expires_at | datetimeoffset null | 24 h TTL |
| secret_hash | text(128) null | SHA-256 of node credential |
| status | text(16) | CHECK `pending` `active` `revoked` |
| app_version | text(32) null | |
| clock_offset_ms | int | last measured |
| last_seen_at, last_push_at, last_pull_at | datetimeoffset null | shown in owner dashboard / Sync UI |
| pending_outbox_count | int | reported by heartbeat |
| created_at, updated_at | datetimeoffset | |
| created_by, revoked_at | uuid null, datetimeoffset null | |

## identity.users · implemented: InitialIdentity · sync `shared`
BASE +
| column | type | notes |
|---|---|---|
| user_name | text | unique per tenant (normalized lower) |
| full_name | text | |
| phone | text null | |
| password_hash | text | ASP.NET Identity `PasswordHasher` format |
| security_stamp | text | changes on password/role change → invalidates tokens |
| is_owner | bool | tenant owner, all permissions |
| is_active | bool | |
| default_branch_id | uuid null | |
| failed_logins, lockout_end | int, datetimeoffset null | `local` counters, not synced |
| pin_hash | text(500) null | `ManagerPinAndActivityLog`; approval PIN, same hasher as the password; synced |
| pin_failures, pin_lockout_end | int, datetimeoffset null | `ManagerPinAndActivityLog`; `local`: 5 wrong PINs → 5 minutes |
Platform admins live in `platform.platform_admins` (cloud only, implemented: AddPlansSubscriptionsAndAdmins).

## identity.roles · implemented: AddBranchesRolesAndRefreshTokens · sync `shared`
BASE (`tenant_id` null = system template) + `name`, `description`, `is_system bool`.
Default templates: Owner, Manager, Pharmacist, Cashier.

## identity.role_permissions · implemented: AddBranchesRolesAndRefreshTokens · sync `shared` (inside role message)
`role_id uuid`, `permission text`. PK (role_id, permission).
Permission codes are constants in `Medix.SharedKernel/Permissions.cs`, e.g.:
`catalog.view` `catalog.manage` `purchasing.view` `purchasing.post` `purchasing.return` `inventory.view` `inventory.adjust` `inventory.count` `sales.sell` `sales.discount` `sales.price_override` `sales.return` `sales.return_no_invoice` `customers.manage` `customers.credit` `treasury.shift` `treasury.view_all_shifts` `reports.view` `reports.profit` `users.manage` `settings.manage`.

## identity.user_roles · implemented: AddBranchesRolesAndRefreshTokens · sync `shared`
`user_id`, `role_id`. PK both.

## identity.user_branches · implemented: AddBranchesRolesAndRefreshTokens · sync `shared`
`user_id`, `branch_id`. PK both. Which branches a user may work in.

## identity.activity_log · implemented: ManagerPinAndActivityLog · sync `ledger`
LEDGER + `action text(48)` (`ActivityActions`: `sale.discount` `sale.price_override` `sale.return` `sale.return_no_invoice` `sale.return_outside_policy` `cart.cleared` `cart.restored` `cart.held_deleted` `drawer.opened` `stock.adjusted` `stock.counted` `price.changed` `loyalty.adjusted` `approval.pin_failed`), `occurred_at`, `user_id null`, `approved_by null` (manager whose PIN allowed it), `amount null`, `doc_type`, `doc_id`, `doc_number`, `details text(500)` null.
Written in the same transaction as the action. Index (tenant_id, occurred_at), (user_id, occurred_at).

## identity.refresh_tokens · implemented: AddBranchesRolesAndRefreshTokens · `local`
`id`, `user_id`, `tenant_id`, `token_hash`, `expires_at`, `revoked_at null`, `replaced_by_token_hash null`, `created_at`, `device_info`.

## identity.document_sequences · implemented: AddDocumentSequences · `local` (on the branch writer)
| column | type | notes |
|---|---|---|
| branch_id | uuid | PK part |
| doc_type | text | PK part: `sale` `sale_return` `purchase` `purchase_return` `count` `adjustment` `shift` `supplier_payment` `customer_payment` |
| year | int | PK part |
| next_value | int | incremented with `UPDATE ... WITH (UPDLOCK, ROWLOCK) ... OUTPUT` |
Number format: `{branch_code}-{prefix}{yy}-{seq:000000}`. On bootstrap/restore, rebuilt from the max existing numbers.
