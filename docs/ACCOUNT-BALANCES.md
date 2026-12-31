# Account-balance reconciliation

Financial Reconciliation Ledger compares synthetic account records offline. Use
`reconcile-balances` when expected and observed records have account identifiers.
See the [original ledger contract](CONTRACT.md) for SQLite journal and statement
reconciliation.

## Run the replay

From the repository root, use the SDK pinned in [global.json](../global.json).

```sh
dotnet restore src/Ledger --locked-mode
dotnet build src/Ledger -c Release --no-restore
dotnet src/Ledger/bin/Release/net11.0/ledger.dll reconcile-balances examples/account-netting/offsets.json > balances.json
```

The intentional mismatch exits **2** and still writes a complete JSON report to
stdout. The XTS total is 3,000 minor units on both sides. Cash is 100 high and
clearing is 100 low. The report shows both account deltas, both
`AMOUNT_MISMATCH` reasons and links to the four input records. XTS is a test label
here and the records are fabricated.

## Input and output

The input is a strict JSON object with `schema` set to
`synthetic-account-balance-input-v1` and two arrays named `expected` and
`observed`. Each array contains up to 1,000 records and the input is at most
1 MiB. A record has these fields.

| Field | Meaning |
| --- | --- |
| `currency` | Three uppercase ASCII letters, treated as an opaque currency label |
| `scale` | Integer from 0 to 9, consistent for the currency across both sides |
| `account` | Case-sensitive account identifier, using the ledger's bounded ASCII ID format |
| `recordId` | Case-sensitive record identifier, unique within its side, currency and account |
| `amountMinor` | Signed integer minor units in the range ±10¹² |

The report schema is `synthetic-account-balance-report-v1`. It includes the
SHA-256 of the input bytes, per-currency and per-account totals, and every
record discrepancy. All deltas are **observed minus expected**.
`nettingMasksAccountDifferences` is true when the currency delta is zero
and at least one account delta is nonzero. Opposite deltas within one account
can still leave record discrepancies. There is no total across currencies and
no FX conversion.

A discrepancy reason is `AMOUNT_MISMATCH`, `MISSING_RECORD` or
`UNEXPECTED_RECORD`. Each present side includes its amount and JSON Pointer
to the exact input record. `/observed/1` refers to index 1 in the observed
array. A missing side is null and contributes zero to the delta. Missing and
unexpected records still count at zero amounts.

| Exit | Result |
| --- | --- |
| 0 | Both sides agree at every record |
| 2 | Complete comparison with one or more discrepancies |
| 1 | Incomplete comparison, such as malformed input, duplicate record ID, conflicting currency scales or an I/O error |

An ID may appear in both input arrays and in different accounts or currencies.
A repeated ID within the same side, currency and account makes the comparison
incomplete. Keep the source file alongside its report so record pointers can be
resolved. The command reads the input and writes the report to stdout.

## Upgrade from preview.3

Build the tagged preview.4 source using the same .NET 11 SDK and locked
dependencies. The new command has its own input and output schemas. Existing
`init`, `post`, `reconcile` and `demo` commands, saved receipts and SQLite
books need no migration. Keep using `reconcile` for the LAB statement format.
Use the JSON output directly for balance comparisons. The separately versioned
offline viewer opens the original summary/discrepancies pair.

These comparisons are local synthetic exercises. They establish which supplied
records differ. They cannot establish source authenticity, real account balances,
external completeness, certified accounting or production readiness.
