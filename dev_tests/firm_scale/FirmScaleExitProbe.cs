#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class FirmScaleExitProbe : Node
{
    public override void _Ready()
    {
        try
        {
            FirmScaleProbe.Check(SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless",
                "exit diagnostics require an isolated headless profile");
            FirmScaleProbe.Check(Guid.TryParse(OS.GetEnvironment("GDT_FIRM_SCALE_QA_MVID"), out var expected) &&
                expected == typeof(GameManager).Module.ModuleVersionId, "exit diagnostics require the locked Debug assembly");
            Verify();
            GD.Print("FIRM_SCALE PASS exits");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("FIRM_SCALE FAIL exits " + error);
            GetTree().Quit(1);
        }
    }

    private static void Verify()
    {
        const int companies = 1000;
        var firms = Enumerable.Range(1, companies).Reverse().Select(i => new MarketCompetitionFirm(
            FormattableString.Invariant($"{i:D4}"), true, i % 20 != 0, i % 20 == 0, i % 20 == 1 ? "9999" : null)).ToArray();
        var initial = new MarketCompetitionExitEvent(1, "0001", MarketCompetitionExitKind.Acquisition, "9999");
        var plain = new MarketCompetitionExitState { Pending = [initial] };
        var observed = new MarketCompetitionExitState { Pending = [initial] };
        var expectedCalls = new List<MarketCompetitionExitEvent>();
        var actualCalls = new List<MarketCompetitionExitEvent>();
        var lines = new List<string>();
        int runs = 0;
        var diagnostics = MarketCompetitionExitDiagnostics.Begin(ref runs, 2, companies, observed, lines.Add);
        FirmScaleProbe.Check(diagnostics != null, "set GDT_MARKET_EXIT_TRACE=1 before launching the scene");
        diagnostics.CandidatesReady(observed);
        plain.Resolve(2, firms, item => { expectedCalls.Add(item); return expectedCalls.Count < 4; });
        observed.ResolveObserved(2, firms, item => { actualCalls.Add(item); return actualCalls.Count < 4; }, diagnostics);
        diagnostics.Finish(observed, completed: true);

        FirmScaleProbe.Check(actualCalls.SequenceEqual(expectedCalls) && plain.Pending.SequenceEqual(observed.Pending) &&
            plain.Delivered.SequenceEqual(observed.Delivered) && observed.Pending[0] == actualCalls[^1],
            "diagnostics preserve ordinals, queue contents and the refusal boundary");
        FirmScaleProbe.Check(lines.Count == 4 && lines[0].Contains("stage=begin companies=1000 pending=1 delivered=0 callbacks=0") &&
            lines[1].Contains("stage=candidates companies=1000 pending=1 delivered=0 callbacks=0") &&
            lines[2].Contains("stage=queued companies=1000 pending=100 delivered=0 callbacks=0") &&
            lines[3].Contains("stage=complete companies=1000 pending=97 delivered=3 callbacks=4"),
            "emit one aggregate line per boundary and count the refused callback");

        var pendingBeforeRetry = observed.Pending.ToArray();
        var deliveredBeforeRetry = observed.Delivered.ToArray();
        var plainRetryCalls = new List<MarketCompetitionExitEvent>();
        var observedRetryCalls = new List<MarketCompetitionExitEvent>();
        var retryDiagnostics = MarketCompetitionExitDiagnostics.Begin(ref runs, 2, companies, observed, lines.Add);
        FirmScaleProbe.Check(retryDiagnostics != null, "the second resolve is within the trace cap");
        retryDiagnostics.CandidatesReady(observed);
        plain.Resolve(2, firms, item => { plainRetryCalls.Add(item); return plainRetryCalls.Count == 1; });
        observed.ResolveObserved(2, firms, item => { observedRetryCalls.Add(item); return observedRetryCalls.Count == 1; }, retryDiagnostics);
        retryDiagnostics.Finish(observed, completed: true);

        var expectedRetryCalls = pendingBeforeRetry.Take(2).ToArray();
        FirmScaleProbe.Check(plainRetryCalls.SequenceEqual(expectedRetryCalls) && observedRetryCalls.SequenceEqual(expectedRetryCalls),
            "both paths retry the refused head exactly once, then offer the next event without replaying delivered events");
        var expectedDelivered = deliveredBeforeRetry.Append(pendingBeforeRetry[0]).ToArray();
        FirmScaleProbe.Check(plain.Delivered.SequenceEqual(expectedDelivered) && observed.Delivered.SequenceEqual(expectedDelivered),
            "only the accepted retry is appended to the delivery history");
        var expectedPending = pendingBeforeRetry.Skip(1).ToArray();
        FirmScaleProbe.Check(plain.Pending.SequenceEqual(expectedPending) && observed.Pending.SequenceEqual(expectedPending),
            "both paths retain the newly refused head and the remaining queue in order");
        FirmScaleProbe.Check(lines.Count == 8 && lines[6].Contains("stage=queued companies=1000 pending=97 delivered=3 callbacks=0") &&
            lines[7].Contains("stage=complete companies=1000 pending=96 delivered=4 callbacks=2"),
            "the retry adds no duplicate events and counts both callback attempts");

        while (runs < MarketCompetitionExitDiagnostics.MaxRuns)
            FirmScaleProbe.Check(MarketCompetitionExitDiagnostics.Begin(ref runs, 2, companies, observed, lines.Add) != null,
                "trace admits every run within the cap");
        int lineCount = lines.Count;
        FirmScaleProbe.Check(MarketCompetitionExitDiagnostics.Begin(ref runs, 2, companies, observed, lines.Add) == null &&
            lines.Count == lineCount, "trace cap leaves remaining exits silent");
        foreach (var line in lines.Take(8)) GD.Print(line);
    }
}
#endif
