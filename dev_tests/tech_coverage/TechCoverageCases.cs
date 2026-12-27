using System;
using System.Collections.Generic;
using System.Linq;

public static class TechCoverageCases
{
    public static void Run()
    {
        VerifyPrimaryAndRounds();
        VerifyUnitsAndOrdinalTies();
        VerifyEmptyAndUnavailable();
        VerifyScale();
    }

    private static void VerifyPrimaryAndRounds()
    {
        var support = new Dictionary<string, string[]>
        {
            ["primary"] = ["p"],
            ["broad"] = ["a", "b", "c", "d"],
            ["overlap"] = ["a", "b", "p", "x"],
            ["second"] = ["x", "y"],
            ["market"] = ["z"]
        };
        var result = TechCoverage.Assign("primary", ["overlap", "market", "second", "primary", "broad", "overlap"],
            ["p", "z", "x", "a", "gaps", "b", "c", "b", "d", "y", "", null],
            (language, target) => support[language].Contains(target, StringComparer.Ordinal),
            target => target == "z" ? 1_000_000 : 1);

        Expect(result, ("p", "primary"), ("a", "broad"), ("b", "broad"), ("c", "broad"),
            ("d", "broad"), ("x", "second"), ("y", "second"), ("z", "market"));
    }

    private static void VerifyUnitsAndOrdinalTies()
    {
        var support = new Dictionary<string, string[]>
        {
            ["z-max"] = ["a", "b", "c", "d"],
            ["a-low"] = ["a", "b", "x", "low"],
            ["b-high"] = ["c", "x", "high"],
            ["a"] = ["tie"],
            ["A"] = ["tie"]
        };
        string[] targets = ["a", "b", "c", "d", "x", "low", "high", "tie"];
        string[] reserves = ["a-low", "b-high", "z-max", "a", "A"];
        bool Supports(string language, string target) => support[language].Contains(target, StringComparer.Ordinal);
        double Units(string target) => target switch
        {
            "d" => 200,
            "a" => 100,
            "high" => 5,
            "low" => double.NaN,
            _ => 0
        };

        var result = TechCoverage.Assign(null, reserves, targets, Supports, Units);
        Expect(result, ("a", "z-max"), ("b", "z-max"), ("c", "z-max"), ("d", "z-max"),
            ("x", "b-high"), ("high", "b-high"), ("low", "a-low"), ("tie", "A"));
        var reversed = TechCoverage.Assign(null, reserves.Reverse(), targets.Reverse(), Supports, Units);
        if (!result.SequenceEqual(reversed)) throw new InvalidOperationException("Input order changed coverage.");
    }

    private static void VerifyEmptyAndUnavailable()
    {
        bool Unavailable(string language, string target) => false;
        double UnexpectedUnits(string target) => throw new InvalidOperationException($"Unexpected units lookup for {target}.");
        Expect(TechCoverage.Assign("primary", ["reserve"], null, Unavailable, UnexpectedUnits));
        Expect(TechCoverage.Assign("primary", ["reserve", "reserve", null, " "], ["target"], Unavailable, UnexpectedUnits));
        Expect(TechCoverage.Assign("primary", null, ["target", "target"], (_, _) => true, UnexpectedUnits), ("target", "primary"));
        Expect(TechCoverage.Assign(null, ["reserve"], ["target"], (_, _) => true, _ => 0), ("target", "reserve"));
    }

    private static void VerifyScale()
    {
        const int languages = 100;
        const int targetsPerLanguage = 40;
        string[] reserves = Enumerable.Range(0, languages).Select(index => $"lang{index:D3}").ToArray();
        string[] targets = reserves.SelectMany(language =>
            Enumerable.Range(0, targetsPerLanguage).Select(index => $"{language}/{index}")).ToArray();
        int supportCalls = 0;
        int unitsCalls = 0;
        var result = TechCoverage.Assign(null, reserves.Concat(reserves), targets.Concat(targets), (language, target) =>
        {
            supportCalls++;
            return target.StartsWith(language, StringComparison.Ordinal);
        }, _ =>
        {
            unitsCalls++;
            return 1;
        });

        if (result.Count != targets.Length || result.Any(pair => !pair.Key.StartsWith(pair.Value, StringComparison.Ordinal)) ||
            supportCalls != languages * targets.Length || unitsCalls != targets.Length)
        {
            throw new InvalidOperationException("Scale case failed coverage or repeated callback evaluation.");
        }
    }

    private static void Expect(Dictionary<string, string> actual, params (string Target, string Language)[] expected)
    {
        if (actual.Count != expected.Length || expected.Any(pair =>
            !actual.TryGetValue(pair.Target, out string language) || language != pair.Language))
        {
            throw new InvalidOperationException("Unexpected assignments: " +
                string.Join(", ", actual.Select(pair => $"{pair.Key}={pair.Value}")));
        }
    }
}
