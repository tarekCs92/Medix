# Schema `customers`

## customers.customers · implemented: InitialCustomers · sync `shared`
BASE + `code`, `name`, `phone null`, `phone2 null`, `address null`, `allow_credit bool`, `credit_limit numeric(18,2) null`, `notes null`, `is_active`.
Index on phone. Can be created offline on any branch (UUID → no collision).

## customers.customer_payments · implemented: InitialCustomers · sync `branch`
BRANCH + `number`, `customer_id`, `amount`, `method` (`cash` `card` `wallet`), `received_at`, `shift_id`, `notes`.
Writes customer_ledger (−amount) + cash movement.

## customers.customer_ledger · implemented: InitialCustomers · sync `ledger`
LEDGER + `customer_id`, `entry_type` (`opening` `sale` `return` `payment` `adjustment`), `amount numeric(18,2)` (+ = customer owes more), `doc_type`, `doc_id`, `occurred_at`.
Balance = SUM(amount). Offline, a branch only sees its own ledger rows plus the last cloud-computed balance → credit limit may be exceeded across branches; accepted and flagged.
