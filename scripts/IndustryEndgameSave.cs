using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;

public partial class GameManager
{
    internal static void ValidateIndustryFrontiers(IndustryCampaignData campaign, int month)
    {
        var tech = campaign.Technology;
        if (tech?.ObservedFoundryStarts == null || tech.ObservedFoundryStarts.Any(p => p.Key <= 0 || !double.IsFinite(p.Value) || p.Value < 0) ||
            tech.FirstSharedProduction == null || tech.FirstSharedProduction.Any(p => p.Key <= 0 || p.Value < 0 || p.Value > month) ||
            tech.RivalDefects == null || tech.RivalDefects.Any(p => string.IsNullOrWhiteSpace(p.Key) || !double.IsFinite(p.Value) || p.Value <= 0) ||
            tech.DepartedProcessShare == null || tech.DepartedProcessShare.Any(p => string.IsNullOrWhiteSpace(p.Key) || !double.IsFinite(p.Value) || p.Value is <= 0 or > 1))
            throw new JsonException("Invalid process diffusion history");
        var funding = tech.RecentFunding;
        if (funding == null || funding.Count > 36 || funding.Any(r => r == null || r.Month < 0 || r.Month > month ||
            !double.IsFinite(r.Architecture + r.Process + r.Compiler) || Math.Min(r.Architecture, Math.Min(r.Process, r.Compiler)) < 0) ||
            funding.Select(r => r.Month).Distinct().Count() != funding.Count) throw new JsonException("Invalid monthly research history");
        var f = campaign.Frontiers;
        if (f == null || f.Projects == null || f.DisabledRules == null || f.Races == null || f.Remasters == null || f.SchoolsCompleted == null ||
            f.RecoveryIp == null || !double.IsFinite(f.FoundryReceipts) || f.FoundryReceipts < 0 || f.School == null || f.School.Length > 0 && !FrontierSchoolIds.Contains(f.School) || f.SectorReceipts == null || f.SectorReceipts.Values.Any(v => !double.IsFinite(v) || v < 0) || f.Adopted == null || f.Turnarounds == null || f.FirstWall == null || f.Active == null || f.ConsoleDesign == null || f.Business == null ||
            f.LastMonth < -1 || f.LastMonth > month || f.CeremonyMonth < -1 || f.CeremonyMonth > month || f.RecoveryMonth < -1 || f.RecoveryMonth > month ||
            f.ChronicleCount < 0 || f.SignedHighlights == null && f.ChronicleCount > campaign.Milestones.Count || !float.IsFinite(f.PledgedReceipts) || f.PledgedReceipts < 0 ||
            f.DisabledRules.Any(r => !FrontierBalance.Rules.Contains(r)) || f.DisabledRules.Distinct().Count() != f.DisabledRules.Count)
            throw new JsonException("Invalid company frontiers");
        if (f.CeremonyMonth >= 0)
        {
            // Migrate before technology catch-up can insert events into the live history.
            f.SignedHighlights ??= SnapshotFrontierChronicle(campaign);
            var entries = f.SignedHighlights;
            if (entries.Count > f.ChronicleCount || entries.Any(e => e == null || e.Month < 0 || e.Month > f.CeremonyMonth ||
                string.IsNullOrWhiteSpace(e.Id) || string.IsNullOrWhiteSpace(e.Key) || e.Names == null || e.Names.Any(n => n == null)) ||
                entries.Select(e => e.Id).Distinct(StringComparer.Ordinal).Count() != entries.Count)
                throw new JsonException("Invalid signed company chronicle");
        }
        else if (f.SignedHighlights != null || f.ChronicleCount != 0) throw new JsonException("Chronicle has no signature");
        foreach (var (wall, p) in f.Projects)
        {
            if (p == null || p.Route == null || !FrontierConfig.Routes.TryGetValue(p.Route, out var spec) || spec.Wall != wall || !Enum.IsDefined(p.Stage) ||
                !double.IsFinite(p.RouteDifficulty) || p.RouteDifficulty is < .55 or > 1.80 || p.Flagship == null || p.FlagshipTitle == null || p.Funding is < 1 or > 3 || !double.IsFinite(p.Proof + p.Validation) ||
                p.SignedWallIntervalDifficulty is double difficulty && (!double.IsFinite(difficulty) || difficulty is <= 0 or >= 2) ||
                p.Proof < 0 || p.Proof > FrontierConfig.ProofTarget || p.Validation < 0 || p.Validation > FrontierConfig.ProofTarget || p.Accepted < 0 || p.Lots < 0 ||
                !float.IsFinite(p.Spent + p.Receipts) || p.Spent < 0 || p.Receipts < 0 || p.ShippedMonth > month || p.ValidationMonth > month ||
                (p.ShippedMonth >= 0) != (p.Stage == IndustryFrontierStage.Shipped) ||
                (p.ConvertedLine != null) != (spec.Hardware && f.Active == wall && p.Stage == IndustryFrontierStage.Validation) ||
                p.ConvertedLine is {} line && (!IndustryHardwareLine.Valid(line.Cells) || line.Process is < 1 or > 8)) throw new JsonException("Invalid frontier project");
        }
        if (f.Active.Length > 0 && (!f.Projects.TryGetValue(f.Active, out var active) || active.Stage == IndustryFrontierStage.Shipped) ||
            f.FirstWall.Length > 0 && f.Projects.GetValueOrDefault(f.FirstWall)?.Stage != IndustryFrontierStage.Shipped ||
            f.CeremonyMonth >= 0 && (f.FirstWall.Length == 0 || f.ChronicleCount == 0) ||
            f.Races.Any(r => r == null || !FrontierBalance.Walls.Contains(r.Wall) || string.IsNullOrWhiteSpace(r.Studio) || r.Deadline < 0 ||
                r.StrikeMonth < -1 || r.StrikeMonth > month || r.Response is not ("" or "exclusive" or "pivot" or "poach" or "license") || r.Pivot == null))
            throw new JsonException("Invalid frontier history");
        // A legacy loss already reduced stock value. Recover its unit basis without charging the loss again.
        foreach (var war in campaign.Crisis.Standards.Where(w => w.Result == "lost"))
            AlignFrontierStockBasis(campaign.Hardware, war);
        SyncFrontierCeilings(campaign);
    }
}
