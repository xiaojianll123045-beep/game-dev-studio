using System.Security.Cryptography;
using System.Text.Json;

internal static partial class Program
{
    private static int checks;

    private static int Main()
    {
        var cases = new (string Name, Action Run)[]
        {
            ("A13 exposure bounds and replay", ExposureBounds),
            ("A13 zero install base and bundle/step proposals", HardwareAndGame),
            ("A13 shared and independent rights", LicenseScopes),
            ("RENEW exposure qualification and entitlement persistence", Renewal),
            ("A14 capacity, price gate and exact joint rights", Capacity),
            ("A14 65-copy split and history evidence", History),
            ("A14 memory boundaries and durable rights", Memory),
            ("A14 fixed choice, shortage, and replay", Shortage),
            ("A10 named-stream and month-boundary replay", MonthReplay),
            ("A02 combined resource checks", CombinedResources),
            ("A15 Q/T blowhigh, honest small and low-promise spam", QualityPromise),
            ("A15 media attribution and A03 delayed public evidence", MediaAndDelay),
            ("A15 V/S/A fixed points and insufficient V", StabilityServiceAffinity),
            ("A15 price and alternatives change choice, not Q", PriceAlternatives),
        };
        int failed = 0;
        foreach (var test in cases)
        {
            int start = checks;
            try
            {
                test.Run();
                Console.WriteLine($"PASS {test.Name} ({checks - start} checks)");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"FAIL {test.Name}: {ex}");
            }
        }
        Console.WriteLine($"SUMMARY passed={cases.Length - failed} failed={failed} assertions_attempted={checks}");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(bool condition, string context)
    {
        checks++;
        if (!condition) throw new InvalidOperationException(context);
    }

    private static void Equal<T>(T expected, T actual, string context) =>
        Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{context}: expected={expected}; actual={actual}");

    private static void Near(double expected, double? actual, string context) =>
        Check(actual.HasValue && Math.Abs(expected - actual.Value) <= 1e-10,
            $"{context}: expected={expected:R}; actual={actual:R}");

    private static void Reject<T>(Action act, string context) where T : Exception
    {
        try { act(); }
        catch (T) { Check(true, context); return; }
        Check(false, $"{context}: expected {typeof(T).Name}");
    }

    private static T Reload<T>(T state) => JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(state));
    private static string Hash<T>(T state) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(state)));
}
