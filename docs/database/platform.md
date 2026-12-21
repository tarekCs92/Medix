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

## platform.master_drugs · implemented: AddMasterDrugs
Central Egyptian drug catalog, shared by all tenants (read-only for them).
| column | type | notes |
|---|---|---|
| id | uuid | PK |
| code | text(64) | unique internal code (normalized upper) |
| trade_name_en / trade_name_ar | text(200) | |
| generic_name | text(300) | active ingredient(s) |
| therapeutic_class | text(120) null | optional class for therapeutic alternatives (`AddMasterDrugTherapeuticClass`) |
| strength | text(100) null | e.g. `500mg` |
| dosage_form | text(100) null | tablet, syrup, cream... |
| manufacturer | text(200) null | |
| pack_description | text(200) null | e.g. `3 strips x 10 tabs` |
| units_template | json | e.g. `[{"name":"علبة","factor":30},{"name":"شريط","factor":10},{"name":"قرص","factor":1}]` |
| official_price | numeric(18,2) | price of the largest unit (pack) |
| product_type | text(16) | `drug` `cosmetic` `supplement` `device` `other` |
| requires_prescription | bool | |
| eda_reg_no | text(64) null | Egyptian Drug Authority registration |
| is_active | bool | |
| search_text | text(400) | normalized Arabic+English+generic+strength+manufacturer+eda_reg_no |
| created_at, updated_at, created_by, updated_by, origin_node_id, row_version | | |

## platform.master_drug_barcodes · implemented: AddMasterDrugs
| column | type | notes |
|---|---|---|
| id | uuid | PK |
| master_drug_id | uuid | FK |
| barcode | text(64) | unique |
| unit_factor | int | which unit this barcode identifies (usually pack), >= 1 |

## Later
`master_drug_price_history` (old/new price, effective_at) for automatic price updates.
