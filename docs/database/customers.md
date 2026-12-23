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

## customers.loyalty_ledger · implemented: LoyaltyAndRefills · sync `ledger`
LEDGER + `customer_id`, `entry_type` (`earn` `redeem` `return_reverse` `redeem_refund` `adjust`), `points int` (+ adds, − takes), `amount numeric(18,2)`, `doc_type`, `doc_id`, `occurred_at`, `note`.
Balance = SUM(points) **per branch** (ADR-023). Redeeming takes the `loyalty` app lock of the customer.

## customers.customer_refills · implemented: LoyaltyAndRefills · sync `branch`
BRANCH + `customer_id`, `product_id`, `unit_id`, `unit_factor`, `qty numeric(18,3)`, `qty_base`, `interval_days`, `next_due_on date`, `last_dispensed_at null`, `last_reminded_at null`, `note null`.
Unique (branch_id, customer_id, product_id) when not deleted; index (branch_id, next_due_on). A sale to the customer moves `next_due_on` by the quantity sold and clears the reminder.
