using System;
using System.Collections.Generic;

public partial class GameManager
{
    // Only firm inputs vary. The reticle, quoted NRE, failure draws, cost and delay of each stepping are shared with player hardware.
    private static bool MaskFits(IndustryHardwareBlueprint b) => b.Chiplet ? b.FabTier >= 3 :
        HardwareEngineeringPhysics.Areas(b).Total <= HardwareEngineeringBalance.Get("reticleMm2");

    private IndustryHardwareQuote CompetitorMaskQuote(IndustryRivalFirm f, IndustryHardwareBlueprint board) =>
        RivalBoardQuote(f, board);

    private bool QueueCompetitorMask(IndustryRivalFirm f, IndustryCompetitorDesk desk, IndustryCompetitorGovernance board)
    {
        var s = FactoryBook(f);
        if (s.Mask != null) return true;
        var design = board.PendingMask;
        var quote = CompetitorMaskQuote(f, design);
        if (!MaskFits(design) || quote.ThermalBlocked) {
            board.PendingMask = null;
            board.PendingMaskResearch = null;
            EndCompetitorProject(f, desk, false);
            return true;
        }
        var prior = CompetitorMaskQuote(f, RivalModelBlueprint(f, f.ModelQuarter));
        double performance = f.Performance * quote.RawPerformance / Math.Max(1, prior.RawPerformance);
        if (board.PendingMaskResearch is {} terms) {
            BeginSignedMaskResearch(f, desk, board, s, terms, performance);
            if (s.Mask?.Product is {} pending) pending.TechRestorationGrade = quote.RestorationGrade;
            return true;
        }
        // Older commitments retain their design installments and factory invoice.
        var product = new IndustryHardwareProduct {
            Id = desk.Project.Start + 1, Name = f.Name, Blueprint = design, LaunchMonth = GameMonth + 1,
            TechRestorationGrade = quote.RestorationGrade
        };
        s.Mask = new(product, performance, quote.Nre, false);
        return true;
    }

    private void AdvanceCompetitorMask(IndustryRivalFirm f, AIStudio studio)
    {
        var s = f.Manufacturing;
        if (s.Mask is not {} job || job.Product.LaunchMonth > GameMonth) return;
        var desk = Industry.Competitors.Firms.Find(d => d.Name == f.Name);
        var board = BoardFor(CompetitorCompanyId(f.Name));
        if (desk?.Project?.Move != "generation" || board?.PendingMask == null) { s.Mask = null; return; }
        var p = job.Product;
        if (desk.Project.Target == DmFirmHouseholdDesktopTarget && !WorldTechnology.IsAvailable(DmFirmDesktopFormTech) &&
            (OpenDmFirmCapacity == null || !job.Funded || p.MaskResearchProjectId == null ||
             board.PendingMaskResearch is not { Reused: false } signed ||
             signed.LegalCompanyId != CompetitorCompanyId(f.Name) || signed.ProjectId != p.MaskResearchProjectId ||
             signed.SignedMonth != desk.Project.SignedMonth || signed.CompanyId != RivalTechCompany(f.Name))) {
            ObserveDmFirmDesktop(f, "validation-missing-paid-project");
            return;
        }
        if (desk.Project.Target == DmFirmHouseholdDesktopTarget &&
            (!RivalCatalogMaskReady(f, p.Blueprint, desktopDesignTrial: true) ||
             !RivalProductReady(p.Blueprint) && (p.Blueprint is not { Asic: true } || board.PendingMaskResearch is not { Reused: false }))) {
            ObserveDmFirmDesktop(f, "validation-prerequisite");
            return;
        }
        if (!job.Funded) {
            if (!PayFactory(studio, job.Nre)) return;
            p.OriginalMaskNre = job.Nre;
            s.Mask = job with { Funded = true };
        }
        IndependentResearchProject study = p.MaskResearchProjectId == null ? null :
            ResearchBook.Projects[p.MaskResearchProjectId];
        if (study != null && (board.PendingMaskResearch is not {} terms || terms.ProjectId != study.ProjectId ||
            terms.SignedMonth != desk.Project.SignedMonth || !job.Funded))
            throw new InvalidOperationException("Detached funded mask research");
        if (p.RespinDue == 0 && (study == null || p.OriginalMaskNre > 0)) QuoteMaskStepping(p, p.OriginalMaskNre, unchecked(MarketRivals.Seed * 31 + board.CompanyId),
            CompetitorMaskVerification(f));
        if (p.RespinDue > 0) {
            if (!(study == null ? PayFactory(studio, p.RespinDue) : PayMaskResearch(studio, study, p.RespinDue, "respin"))) return;
            CommitMaskRepair(p, GameMonth);
            board.Stepping = p.PaidMaskRepairs;
            f.Due = p.LaunchMonth / 3;
            RivalReport(RivalQuarter, f.Name, "expo", "generation", f.Due, desk.Project.EvidenceKey());
            return;
        }
        var previous = s.Models.Find(model => model.Id == f.ModelQuarter + 1);
        if (previous != null) {
            p.PredecessorId = previous.Id;
            p.CrossArchitecture = HardwareCross(previous, p.Blueprint);
            p.LaunchFatigue = IndustryHardwareDesign.Fatigue(GameMonth - (previous.FirstSale?.Month ?? f.ShippedModels.GetValueOrDefault(f.ModelQuarter)?.FirstShipment ?? previous.LaunchMonth));
        }
        f.Performance = job.Performance;
        f.ModelQuarter = RivalQuarter;
        var disclosure = Intel.Find(board.CompanyId);
        if (disclosure?.Promise is {} promise && promise.Product == desk.Project.EvidenceKey())
            disclosure.Promise = promise with { Product = "model/"+f.ModelQuarter };
        f.ModelBlueprints[RivalQuarter] = p.Blueprint;
        board.LaunchQuarter = RivalQuarter;
        board.PreviousOrders = f.LastOrders;
        board.PendingMask = null;
        p.Id = RivalQuarter + 1;
        if (desk.Project.Target == DmFirmHouseholdDesktopTarget) p.LaunchMonth = GameMonth;
        GuardRivalLaunchPrice(f, p);
        if (p.Blueprint.RiskProduction) p.RiskUntil = GameMonth + HardwareEngineeringBalance.Int("riskMonths");
        s.Models.Add(p);
        if (study != null) {
            if (board.PendingMaskResearch.Reused) study.Status = "reused";
            else {
                RecordValidatedRivalMask(f, p);
                if (study.Status != "completed") throw new InvalidOperationException("Validated mask missing its discovery receipt");
                if (desk.Project.Target == DmFirmHouseholdDesktopTarget && !WorldTechnology.IsAvailable(DmFirmDesktopFormTech))
                    RecordValidatedDmDesktop(f, p, study);
            }
        }
        board.PendingMaskResearch = null;
        s.Mask = null;
        EndCompetitorProject(f, desk, true);
    }
}
