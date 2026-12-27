#if DEBUG
using System;
using System.Linq;

internal static class DmSurveyRegression
{
    // Invoked by the development harness from the next build. No campaign state or files are mutated.
    internal static void VerifyDeviceFrame()
    {
        var full = new DmSurveyDeviceChannel("USA", 4, 1, 1);
        var frames = new[]
        {
            new DmSurveyDeviceSampling.Stratum("lower", "USA", "0", [new(90_000_000, DmCohortEligibility.No)], full),
            new DmSurveyDeviceSampling.Stratum("upper", "USA", "2", [new(10_000_000, DmCohortEligibility.Yes)], full)
        };
        var first = DmSurveyDeviceSampling.Draw(frames, "PC", "player", 4, 42, 400, "catalog/2026");
        var replay = DmSurveyDeviceSampling.Draw(frames.Reverse(), "PC", "player", 4, 42, 400, "catalog/2026");
        var duplicate = DmSurveyDeviceSampling.Draw(frames, "PC", "rival", 4, 42, 400, "catalog/2026");
        Check(first.Audit.Invited == 400 && first.Audit.TargetPeople == 100_000_000 && first.Audit.CanRepresentTarget);
        Check(first.Samples.SequenceEqual(replay.Samples));
        Check(first.Samples.Select(s => s.SubjectId).Distinct().Count() == 400);
        Check(first.Samples.Select(s => s.SubjectId).SequenceEqual(duplicate.Samples.Select(s => s.SubjectId)));
        var terms = new DmSurveyTerms(new(DmSurveyDeviceSampling.Metric, ["USA"], Platform: "PC"),
            DmSurveyMethod.Probability, 4, 4, 4, 4, 4, 4, 4, 300, .07, 1, 1000, 0);
        var report = DmSurveySampling.Summarize("frame", terms, first.Samples, 4);
        Check(Math.Abs(report.Estimate.GetValueOrDefault() - .1) < 1e-9 && report.SamplingError > 0);

        var unknown = frames.ToArray();
        unknown[1] = frames[1] with { Intervals = [new(10_000_000, DmCohortEligibility.Unknown)] };
        var incomplete = DmSurveyDeviceSampling.Draw(unknown, "PC", "player", 4, 42, 400, "catalog/2026");
        Check(incomplete.Audit.UnknownDevice > 0 && !incomplete.Audit.CanRepresentTarget);
        Check(DmSurveySampling.Summarize("unknown", terms, incomplete.Samples, 4).SamplingError == null);
        var refused = DmSurveyDeviceSampling.Draw([frames[0] with { Channel = full with { ConsentRate = 0 } }], "PC", "player", 4, 42, 25, "catalog/2026");
        Check(refused.Audit.Refused == 25 && refused.Samples.Length == 0);
        var unavailable = DmSurveyDeviceSampling.Draw([frames[0] with { Channel = null }], "PC", "player", 4, 42, 25, "catalog/2026");
        Check(unavailable.Audit.ContactablePeople == 0 && unavailable.Audit.Invited == 0 && !unavailable.Audit.CanRepresentTarget);
        var partial = DmSurveyDeviceSampling.Draw([frames[0] with { Channel = full with { ContactCoverage = .5 } }], "PC", "player", 4, 42, 25, "catalog/2026");
        Check(partial.Audit.ContactablePeople == 45_000_000 && !partial.Audit.CanRepresentTarget);
    }

    private static void Check(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Dynamic market device probability survey regression failed");
    }
}

public partial class GameManager
{
    internal void VerifyDmSurveyCourtRegression()
    {
        DmSurveyCourtFixture(terminate: false);
        DmSurveyCourtFixture(terminate: true);
    }

    private void DmSurveyCourtFixture(bool terminate)
    {
        var undo = IndustryKernelMonthUndo.Begin(this);
        try
        {
            var studio = FundPopulationStartup(EmpireKind.Software, null, null, 0, null, 1_000, officeRegion: HomeRegion);
            if (studio == null) throw new InvalidOperationException("Could not establish survey court fixture company");
            var company = PopulationCompany(studio.Name);
            string supplier = TechParty(studio);
            var d = new DmSurveyDepartment { Plan = new(new(10, 10, 10), default, ["USA"], [DmSurveyMethod.Convenience], true, true, 0, 0) };
            DmSurveyBook.Departments.Add(supplier, d);
            int month = GameMonth;
            var terms = new DmSurveyTerms(new("dm.survey.metric.experience", ["USA"]), DmSurveyMethod.Convenience,
                month, month, month, month + 1, month + 2, month + 3, month + 1, 1, 1, 1, 30_000, 3_000);
            var c = new DmSurveyContract { Id = "court-authorized-sample", Buyer = PlayerTechCompany, Supplier = supplier,
                QuoteVersion = 1, Status = DmSurveyContractStatus.Signed, BuyerConfirmed = true, SupplierConfirmed = true };
            var p = new DmSurveyPeriod { Terms = terms };
            c.Periods.Add(p);
            DmSurveyBook.Contracts.Add(c.Id, c);
            DmSurveyLock(c, p, month);
            var court = CourtAccount(company.Id);
            court.Stage = terminate ? CompetitorCourtStage.Court : CompetitorCourtStage.Divestment;
            if (terminate) court.BankPrincipal = 2_000m;
            int cashRows = DmSurveyBook.Ledger.Count;
            if (terminate && DmSurveyRestrictedCash(supplier) != 3_000) throw new InvalidOperationException("Survey guarantee was not locked");
            CloseCourtCase(company, studio, null, court);
            if (!terminate)
            {
                if (court.Stage is not (CompetitorCourtStage.Recovered or CompetitorCourtStage.Monitoring) ||
                    c.Status != DmSurveyContractStatus.Signed || p.Escrow != 30_000 || p.Guarantee != 3_000 || DmSurveyBook.Ledger.Count != cashRows)
                    throw new InvalidOperationException("Recoverable company lost its survey commitments");
                return;
            }
            var entries = DmSurveyBook.Ledger.Values.Where(x => x.ContractId == c.Id && x.Reason == "supplier-exit").ToArray();
            if (court.Stage != CompetitorCourtStage.Archived || p.Status != DmSurveyPeriodStatus.Refunded ||
                p.Escrow != 0 || p.Guarantee != 0 || entries.Length != 1 || entries[0].BuyerCash != 33_000 || entries[0].SupplierCash != 0)
                throw new InvalidOperationException("Court did not return the escrow and guarantee exactly once");
            CloseDmSurveyMonth(month, []);
            int closedRows = DmSurveyBook.Ledger.Count;
            CloseDmSurveyMonth(month, []);
            if (ArchivePopulationCompany(studio) || CloseDmSurveyCompanyBeforeArchive(studio) || DmSurveyBook.Ledger.Count != closedRows)
                throw new InvalidOperationException("Court or same-month replay posted the survey escrow twice");
        }
        finally
        {
            undo.Restore();
            undo.Release();
        }
    }
}
#endif
