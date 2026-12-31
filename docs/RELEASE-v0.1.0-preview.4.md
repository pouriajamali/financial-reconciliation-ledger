# Financial Reconciliation Ledger v0.1.0-preview.4

Two accounts can disagree even when the same-currency total matches. The new
`reconcile-balances` command shows both discrepancies with signed minor-unit
deltas, a reason and pointers to the input records. The included replay produces
a zero currency delta and account deltas of +100 and −100, with exit code 2.

[Quickstart, report fields and upgrade guide](ACCOUNT-BALANCES.md) ·
[Synthetic fixture](../examples/account-netting/offsets.json) ·
[Verification instructions](../PROVENANCE.md) ·
[Pouria Jamali](https://github.com/pouriajamali)

This preview distributes the exact tagged source and a signed SHA-256 list.
Build with SDK 11.0.100 in locked mode. The earlier preview.3 native bundles
remain available from their versioned release. The LAB journal, saved receipts,
statement commands and refund-migration example carry forward. There is no
database migration. Different currency labels are evaluated independently and
amounts are never converted. The project uses synthetic local records under MIT.
