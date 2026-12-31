using System.Text.Json;

namespace ReconciliationLedger;

internal static class AccountBalances
{
    private const string InputSchema = "synthetic-account-balance-input-v1";

    private sealed record BalanceRecord(string Currency, int Scale, string Account, string RecordId, long AmountMinor, string Pointer);
    private sealed record RecordDifference(string RecordId, string Reason, long DeltaMinor, BalanceRecord? Expected, BalanceRecord? Observed);
    private sealed record AccountResult(string Account, long ExpectedMinor, long ObservedMinor, long DeltaMinor, RecordDifference[] Discrepancies);

    public static (object Report, bool Agrees) Compare(byte[] bytes)
    {
        using var document = Contract.Document(bytes);
        var input = document.RootElement;
        Contract.Fields(input, "schema", "expected", "observed");
        if (Contract.Text(input, "schema") != InputSchema)
            throw new Problem("BALANCE_SCHEMA_UNSUPPORTED");

        Dictionary<string, int> scales = new(StringComparer.Ordinal);
        var expected = ReadRecords(input.GetProperty("expected"), "expected", scales);
        var observed = ReadRecords(input.GetProperty("observed"), "observed", scales);
        var currencies = scales.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(currency =>
        {
            var accounts = expected.Keys.Concat(observed.Keys)
                .Where(key => key.Currency == currency.Key)
                .Select(key => key.Account)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Select(account => CompareAccount(account,
                    expected.GetValueOrDefault((currency.Key, account)),
                    observed.GetValueOrDefault((currency.Key, account))))
                .ToArray();
            long delta = accounts.Sum(account => account.DeltaMinor);
            return new
            {
                currency = currency.Key,
                scale = currency.Value,
                expectedMinor = accounts.Sum(account => account.ExpectedMinor),
                observedMinor = accounts.Sum(account => account.ObservedMinor),
                deltaMinor = delta,
                nettingMasksAccountDifferences = delta == 0 && accounts.Any(account => account.DeltaMinor != 0),
                accounts
            };
        }).ToArray();

        bool agrees = currencies.All(currency => currency.accounts.All(account => account.Discrepancies.Length == 0));
        return (new
        {
            schema = "synthetic-account-balance-report-v1",
            version = Contract.Version,
            complete = true,
            outcome = agrees ? "pass" : "fail",
            exitCode = agrees ? 0 : 2,
            inputSha256 = Contract.Hash(bytes),
            currencies,
            limits = "Synthetic local records only. No source authentication, FX conversion, settlement or live account access."
        }, agrees);
    }

    private static Dictionary<(string Currency, string Account), Dictionary<string, BalanceRecord>> ReadRecords(
        JsonElement rows, string side, Dictionary<string, int> scales)
    {
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > Contract.Capacity)
            throw new Problem("BALANCE_RECORD_LIMIT");

        Dictionary<(string, string), Dictionary<string, BalanceRecord>> groups = [];
        int index = 0;
        foreach (var row in rows.EnumerateArray())
        {
            Contract.Fields(row, "currency", "scale", "account", "recordId", "amountMinor");
            string currency = Contract.Text(row, "currency");
            if (currency.Length != 3 || currency.Any(c => c is < 'A' or > 'Z'))
                throw new Problem("BALANCE_CURRENCY_INVALID");
            long scale = Contract.Integer(row, "scale");
            if (scale > 9 || (scales.TryGetValue(currency, out int previous) && previous != scale))
                throw new Problem("BALANCE_CURRENCY_SCALE_MISMATCH");
            scales[currency] = (int)scale;
            string account = Contract.Id(Contract.Text(row, "account"));
            string id = Contract.Id(Contract.Text(row, "recordId"));
            var amount = row.GetProperty("amountMinor");
            if (amount.ValueKind != JsonValueKind.Number || !amount.TryGetInt64(out long minor)
                || minor < -Contract.AmountLimit || minor > Contract.AmountLimit
                || amount.GetRawText() != minor.ToString(System.Globalization.CultureInfo.InvariantCulture))
                throw new Problem("BALANCE_AMOUNT_INVALID");

            if (!groups.TryGetValue((currency, account), out var records))
            {
                records = new Dictionary<string, BalanceRecord>(StringComparer.Ordinal);
                groups.Add((currency, account), records);
            }
            string pointer = FormattableString.Invariant($"/{side}/{index}");
            if (!records.TryAdd(id, new(currency, (int)scale, account, id, minor, pointer)))
                throw new Problem("BALANCE_DUPLICATE_RECORD_ID");
            index++;
        }

        return groups;
    }

    private static AccountResult CompareAccount(string account,
        Dictionary<string, BalanceRecord>? expected, Dictionary<string, BalanceRecord>? observed)
    {
        long expectedMinor = expected?.Values.Sum(record => record.AmountMinor) ?? 0;
        long observedMinor = observed?.Values.Sum(record => record.AmountMinor) ?? 0;
        List<RecordDifference> discrepancies = [];
        var ids = (expected?.Keys.AsEnumerable() ?? []).Union(observed?.Keys.AsEnumerable() ?? [], StringComparer.Ordinal);
        foreach (string id in ids.Order(StringComparer.Ordinal))
        {
            var left = expected?.GetValueOrDefault(id);
            var right = observed?.GetValueOrDefault(id);
            if (left?.AmountMinor == right?.AmountMinor)
                continue;

            string reason = left == null ? "UNEXPECTED_RECORD" : right == null ? "MISSING_RECORD" : "AMOUNT_MISMATCH";
            long delta = (right?.AmountMinor ?? 0) - (left?.AmountMinor ?? 0);
            discrepancies.Add(new(id, reason, delta, left, right));
        }
        return new(account, expectedMinor, observedMinor, observedMinor - expectedMinor, discrepancies.ToArray());
    }
}
