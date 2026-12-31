using System.Text.Json;

internal static partial class Program
{
    private static void BalanceTests()
    {
        object Row(string account, long amount, string currency = "XTS", string id = "OPEN", int scale = 2) =>
            new { currency, scale, account, recordId = id, amountMinor = amount };
        object[] Baseline() => [Row("cash", 1000), Row("clearing", 2000)];
        (int Exit, JsonElement Output, string Hash) Compare(string name, object[] expected, params object[] observed)
        {
            string input = Fresh(name + ".json");
            byte[] bytes = Bytes(JsonSerializer.Serialize(new { schema = "synthetic-account-balance-input-v1", expected, observed }));
            File.WriteAllBytes(input, bytes);
            var (exit, output) = Cli("reconcile-balances", input);
            return (exit, output, IndependentHash(bytes));
        }

        Test("balances-zero-total-exposes-both-offsets", () =>
        {
            var result = Compare("balances-zero", Baseline(), Row("cash", 1100), Row("clearing", 1900));
            Assert(result.Exit == 2 && result.Output.GetProperty("outcome").GetString() == "fail");
            Assert(result.Output.GetProperty("inputSha256").GetString() == result.Hash);
            var group = result.Output.GetProperty("currencies")[0];
            Assert(group.GetProperty("deltaMinor").GetInt64() == 0 && group.GetProperty("nettingMasksAccountDifferences").GetBoolean());
            Assert(group.GetProperty("expectedMinor").GetInt64() == 3000 && group.GetProperty("observedMinor").GetInt64() == 3000);
            var accounts = group.GetProperty("accounts");
            Assert(accounts.GetArrayLength() == 2);
            for (int i = 0; i < 2; i++)
            {
                var account = accounts[i];
                Assert(account.GetProperty("account").GetString() == (i == 0 ? "cash" : "clearing"));
                long delta = i == 0 ? 100 : -100;
                var differences = account.GetProperty("discrepancies");
                Assert(account.GetProperty("deltaMinor").GetInt64() == delta && differences.GetArrayLength() == 1);
                var issue = differences[0];
                Assert(issue.GetProperty("reason").GetString() == "AMOUNT_MISMATCH" && issue.GetProperty("deltaMinor").GetInt64() == delta);
                Assert(issue.GetProperty("recordId").GetString() == "OPEN");
                Assert(issue.GetProperty("expected").GetProperty("pointer").GetString() == $"/expected/{i}");
                Assert(issue.GetProperty("observed").GetProperty("pointer").GetString() == $"/observed/{i}");
            }
        });
        Test("balances-healthy-with-reordered-records", () =>
        {
            var result = Compare("balances-healthy", Baseline(), Row("clearing", 2000), Row("cash", 1000));
            Assert(result.Exit == 0 && result.Output.GetProperty("outcome").GetString() == "pass");
            Assert(result.Output.GetProperty("currencies")[0].GetProperty("accounts").EnumerateArray()
                .All(account => account.GetProperty("discrepancies").GetArrayLength() == 0));
        });
        Test("balances-nonzero-total-still-reports-account", () =>
        {
            var result = Compare("balances-nonzero", Baseline(), Row("cash", 1050), Row("clearing", 2000));
            var group = result.Output.GetProperty("currencies")[0];
            Assert(result.Exit == 2 && group.GetProperty("deltaMinor").GetInt64() == 50);
            Assert(!group.GetProperty("nettingMasksAccountDifferences").GetBoolean());
            Assert(group.GetProperty("accounts")[0].GetProperty("discrepancies").GetArrayLength() == 1);
        });
        Test("balances-different-currencies-never-net", () =>
        {
            var result = Compare("balances-currencies", [Row("cash", 1000, "XAA"), Row("cash", 2000)],
                Row("cash", 1100, "XAA"), Row("cash", 1900));
            var groups = result.Output.GetProperty("currencies").EnumerateArray().ToArray();
            Assert(result.Exit == 2 && groups.Length == 2);
            Assert(groups[0].GetProperty("currency").GetString() == "XAA" && groups[0].GetProperty("deltaMinor").GetInt64() == 100);
            Assert(groups[1].GetProperty("currency").GetString() == "XTS" && groups[1].GetProperty("deltaMinor").GetInt64() == -100);
            Assert(groups.All(group => !group.GetProperty("nettingMasksAccountDifferences").GetBoolean()));
        });
        Test("balances-duplicate-id-rejected-on-either-side", () =>
        {
            foreach (bool duplicateExpected in new[] { true, false })
            {
                object[] duplicate = [Row("cash", 1000), Row("cash", 1000)];
                var result = Compare("balances-duplicate-" + duplicateExpected, duplicateExpected ? duplicate : Baseline(),
                    duplicateExpected ? Baseline() : duplicate);
                Assert(result.Exit == 1 && !result.Output.GetProperty("complete").GetBoolean());
                Assert(result.Output.GetProperty("reason").GetString() == "BALANCE_DUPLICATE_RECORD_ID");
            }
        });
        Test("balances-missing-and-unexpected-zero-records-remain-visible", () =>
        {
            var result = Compare("balances-zero-presence", [Row("cash", 0, id: "MISSING")], Row("cash", 0, id: "EXTRA"));
            var issues = result.Output.GetProperty("currencies")[0].GetProperty("accounts")[0].GetProperty("discrepancies");
            Assert(result.Exit == 2 && issues.GetArrayLength() == 2);
            Assert(issues[0].GetProperty("reason").GetString() == "UNEXPECTED_RECORD");
            Assert(issues[0].GetProperty("expected").ValueKind == JsonValueKind.Null);
            Assert(issues[1].GetProperty("reason").GetString() == "MISSING_RECORD");
            Assert(issues[1].GetProperty("observed").ValueKind == JsonValueKind.Null);
        });
        Test("balances-scale-mismatch-is-incomplete", () =>
        {
            var result = Compare("balances-scale", Baseline(), Row("cash", 1000, scale: 3));
            Assert(result.Exit == 1 && result.Output.GetProperty("reason").GetString() == "BALANCE_CURRENCY_SCALE_MISMATCH");
        });
    }
}
