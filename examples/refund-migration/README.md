# When two successful refund responses hide a duplicate posting

[Pouria Jamali](https://github.com/pouriajamali) · [MIT](../../LICENSE) · ASP.NET Core 10

Replay ten synthetic refund cases across three isolated in-memory ledgers. This standalone example uses synthetic data and a temporary IPv4 loopback port. Use an isolated development environment. It needs no account, third-party packages or external service.

## Run independently

Install the .NET 10 SDK with ASP.NET Core. Start in the repository root. The main project pins SDK 11 and shared build properties. Copy just the two source files into a fresh directory outside the checkout to run with SDK 10. The commands below use PowerShell and were tested with SDK 10.0.303.

```powershell
$work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N')))
Copy-Item ./examples/refund-migration/Program.cs, ./examples/refund-migration/Payments.csproj -Destination $work.FullName
Set-Location $work.FullName
dotnet --version
dotnet run --project Payments.csproj -c Release
```

Use an SDK 10.x environment for this run. The command creates a local JSON report and replaces it on rerun. An unexpected result raises an exception and exits with an error.

## Reading the result

Send a €35 request twice with the same key. The current handler and a deliberately faulty candidate both return HTTP 200 twice, with identical successful receipt bodies. Compare postings to see why that is insufficient.

| Input | Current | Candidate | Fixed |
| --- | ---: | ---: | ---: |
| One request | €35 | €35 | €35 |
| Retry with the same key | €35 | €70 | €35 |
| Second €35 refund with a new key | €70 | €70 | €70 |
| Reuse the original key for €40 | €35 | €75 | €35 |

ASP.NET Core 10 `AddValidation()` rejects zero and negative amounts before the handler. A valid retry still needs an idempotency check. Each case starts with three isolated copies of a €100 payment. The candidate skips the key check. The fixed handler reuses a receipt or rejects a conflicting amount with HTTP 409.

The program compares statuses, successful receipt bodies, posting sequences and totals in cents. Expect `PASS 10/10` with three intentional candidate mismatches and ten matches after the fix. Inspect `payments.json` for the retry, changed amount and replay at the limit. Only the retry hides a different total behind matching statuses.

The actor is a fixture. This single-process, sequential exercise covers neither authentication nor persistence, crash recovery, concurrent writers or production traffic routing.
