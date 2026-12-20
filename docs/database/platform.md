# Schema `platform`
Owned by the platform admin (us). No `tenant_id` except where noted. Sync class `platform` (Cloud → Edge, read-only on Edge).

## platform.plans · implemented: AddPlansSubscriptionsAndAdmins
| column | type | notes |
|---|---|---|
| id | uuid | PK |
| code | text | unique: `basic`, `pro`, `chain` |
| name_ar / name_en | text | |
| max_branches | int null | null = unlimited |
| features | json | feature flags, e.g. `{"customerCredit":true,"storefrontOrders":false}` |
| monthly_price_per_branch | numeric(18,2) | |
| is_active | bool | |
| created_at, updated_at, created_by, updated_by, origin_node_id, row_version | | |

## platform.tenants · implemented: InitialPlatform, AddPlansSubscriptionsAndAdmins
| column | type | notes |
|---|---|---|
| id | uuid | PK (this is the tenant_id everywhere) |
| slug | text | unique, URL `medix.app/p/<slug>` |
| name_ar / name_en | text | |
| legal_name, tax_reg_no, commercial_reg_no | text null | for invoices / future e-receipt |
| phone, email | text null | |
| logo_url | text null | |
| status | text | `trial` `active` `suspended` `cancelled` |
| created_at, updated_at, row_version | | |
Edge receives only its own tenant row.

## platform.subscriptions · implemented: AddPlansSubscriptionsAndAdmins
| column | type | notes |
|---|---|---|
| id | uuid | PK |
| tenant_id | uuid | FK |
| plan_id | uuid | FK plans |
| status | text | `trial` `active` `past_due` `cancelled` |
| trial_ends_at | datetimeoffset null | |
| current_period_start / end | datetimeoffset | |
| branches_count | int | billed branches |
| created_at, updated_at, created_by, updated_by | | |
Not synced to Edge; Edge gets the signed licence token instead (SYNC.md).

## platform.platform_admins · implemented: AddPlansSubscriptionsAndAdmins
Cloud-only platform operator accounts (separate from pharmacy `identity.users`).
| column | type | notes |
|---|---|---|
| id | uuid | PK |
| user_name | text(64) | unique, normalized lower |
| full_name | text(200) | |
| email | text(256) null | |
| password_hash | text(500) | ASP.NET Identity `PasswordHasher` format |
| security_stamp | text(64) | invalidated on change |
| is_active | bool | |
| failed_logins, lockout_end | int, datetimeoffset null | |
| created_at, updated_at, created_by, updated_by | | |

## platform.master_drugs · planned
Central Egyptian drug catalog, shared by all tenants (read-only for them).
| column | type | notes |
|---|---|---|
| id | uuid | PK |
| code | text | unique internal code |
| trade_name_en / trade_name_ar | text | |
| generic_name | text | active ingredient(s) |
| strength | text null | e.g. `500mg` |
| dosage_form | text null | tablet, syrup, cream... |
| manufacturer | text null | |
| pack_description | text null | e.g. `3 strips x 10 tabs` |
| units_template | json | e.g. `[{"name":"علبة","factor":30},{"name":"شريط","factor":10},{"name":"قرص","factor":1}]` |
| official_price | numeric(18,2) | price of the largest unit (pack) |
| product_type | text | `drug` `cosmetic` `supplement` `device` `other` |
| requires_prescription | bool | |
| eda_reg_no | text null | Egyptian Drug Authority registration |
| is_active | bool | |
| updated_at, row_version | | |
Search: `search_text` normalized column (README "Arabic search"); Full-Text Search later if needed.

## platform.master_drug_barcodes · planned
| column | type | notes |
|---|---|---|
| id | uuid | PK |
| master_drug_id | uuid | FK |
| barcode | text | unique |
| unit_factor | int | which unit this barcode identifies (usually pack) |

## Later
`master_drug_price_history` (old/new price, effective_at) for automatic price updates.
