using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public partial class GameManager
{
    private IndustryRivalFirm ActiveFrontierRival(IndustryFrontierRace race) =>
        !race.Beaten && !IndustryWallBroken(race.Wall) &&
        MarketRivals.Firms.Find(f => f.Name == race.Studio) is { } firm && IndependentRival(firm) ? firm : null;

    private void TickFrontierRaces()
    {
        var f = Frontiers;
        var cfg = FrontierConfig;
        // Close inactive races while retaining their warnings, strikes and responses in the save.
        foreach (var race in f.Races.Where(r => !r.Beaten && ActiveFrontierRival(r) == null))
            race.Beaten = true;
        if (!IndustryEndlessRuleEnabled("rivals"))
        {
            if (f.Races.LastOrDefault() is { StrikeMonth: < 0, Beaten: false } hold) hold.Deadline++;
            return;
        }
        var pending = f.Races.LastOrDefault();
        if (pending is { StrikeMonth: < 0 } && ActiveFrontierRival(pending) is { } firm)
        {
            if (GameMonth < pending.Deadline) return;
            if (!CanSettleRivalFrontierStrike(firm, pending)) { pending.Beaten = true; return; }
            pending.StrikeMonth = GameMonth;
            firm.Stage = 2;
            firm.StageQuarter = RivalQuarter;
            firm.Performance *= 1.8;
            var tech = IndustryTech;
            tech.RivalPerformance = Math.Max(tech.RivalPerformance * 1.45, tech.EffectivePerformance * 1.25);
            // The technology and market ticks have already sampled this quarter.
            if (tech.PerformanceHistory.LastOrDefault() is { } sample && sample.Month == GameMonth)
                tech.PerformanceHistory[^1] = sample with { Rival = tech.RivalPerformance };
            FrontierRecord("strike:" + pending.Wall, "event.strike." + pending.Wall, pending.Studio);
            RecordRivalFrontierStrike(firm, pending);
            FrontierNotice("event.strike." + pending.Wall, pending.Studio);
            return;
        }

    }

    private float FrontierDefenseCost(string action) => action switch {
        "exclusive" => DistributionSignings(DistributionRights.Timed).Where(o=>o.Launch<=GameMonth+36).Select(o=>(float)o.Cost).DefaultIfEmpty(float.PositiveInfinity).Min(),
        "poach" => 240000, "license" => 320000, _ => 0 };
    internal bool RespondIndustryFrontier(string wall, string action, string pivotRoute = "")
    {
        var race = Frontiers.Races.LastOrDefault(r => r.Wall == wall && !r.Beaten);
        if (!IndustryEndlessRuleEnabled("rivals") || race == null || race.Response.Length != 0 ||
            ActiveFrontierRival(race) is not { } firm || !FrontierCanFund(FrontierDefenseCost(action))) return false;
        var rival = RivalStudio(firm.Name);
        switch (action)
        {
            case "exclusive":
                if (!BuyStudioExclusive(GameMonth+36)) return false;
                foreach (var product in Industry.Hardware.Products.Where(p => !p.Retired)) SetHardwareRetailPrice(product.Id, product.Blueprint.Price * .90);
                firm.Sdk *= .8;
                race.ProtectionUntil = GameMonth + 36;
                if (race.StrikeMonth < 0) race.Deadline += 12;
                break;
            case "pivot":
                if (!FrontierConfig.Routes.TryGetValue(pivotRoute, out var target) || target.Wall == wall || !FrontierTeamReady ||
                    IndustryWallReadiness(target.Wall) < FrontierConfig.FrontierThreshold || IndustryWallBroken(target.Wall)) return false;
                var existing = FrontierProject(target.Wall);
                if (existing != null && existing.Route != pivotRoute) return false;
                if (existing == null && !FrontierCanFund(FrontierSetup(pivotRoute, false))) return false;
                var prior = Frontiers.Active;
                SuspendIndustryFrontier();
                if (!StartIndustryFrontier(pivotRoute))
                {
                    if (prior.Length > 0) StartIndustryFrontier(FrontierProject(prior).Route);
                    return false;
                }
                var alternate = FrontierProject(target.Wall);
                if (alternate.Stage == IndustryFrontierStage.Pilot) alternate.Proof = Math.Min(FrontierConfig.ProofTarget - 1, alternate.Proof + 15);
                race.Pivot = target.Wall;
                break;
            case "poach":
                if (!HireIndustryFrontierScientist(rival.Name, FrontierDefenseCost(action))) return false;
                if (race.StrikeMonth < 0) race.Deadline += 18;
                else firm.Performance *= .85;
                race.ProtectionUntil = GameMonth + 24;
                break;
            case "license":
                if (!FrontierPay(FrontierDefenseCost(action), "bill.license")) return false;
                ReceiveStudioRevenue(rival, FrontierDefenseCost(action), StudioCashKind.Royalty, "player-license");
                _devMgr.IsPublisher = true;
                race.ProtectionUntil = int.MaxValue;
                break;
            default: return false;
        }
        race.Response = action;
        FrontierRecord("defense:" + wall, "event.defense." + action, rival.Name);
        return true;
    }

    internal void RecordFrontierReceipt(string category, string reason, double received)
    {
        if (!HasIndustryCampaign || received <= 0) return;
        string sector = category switch {
            "industry_hardware" when reason == HardwarePrefix + "cash.rental" => "licensing",
            "industry_hardware" when reason == HardwarePrefix + "cash.packin" => "publishing",
            "industry_hardware" => "hardware",
            "industry_frontier" when reason == FrontierPrefix + "bill.rent" => "licensing",
            "engine" or "engine_license" or "voice_license" or "movie_rights" => "licensing",
            "publishing_royalty" when reason?.StartsWith(CataloguePrefix, StringComparison.Ordinal) == true => "licensing",
            "publishing_royalty" when reason == "industry.crisis.deal.publisher" => null,
            "publishing_royalty" or "game_sales" or "bundle" or "collector" or "deluxe" or "subscription" or "skin_dlc" or "liveops" => "publishing",
            _ => null
        };
        if (category == "industry_hardware" && reason == HardwarePrefix + "cash.rental") Frontiers.FoundryReceipts += received;
        var totals = Frontiers.SectorReceipts;
        if (sector != null) totals[sector] = totals.GetValueOrDefault(sector) + received;
    }

    // Pre-posting beta saves tallied only at month end. Catch them up once, after restoring finance.
    private void RestoreFrontierReceipts()
    {
        if (!HasIndustryCampaign || Frontiers.ReceiptsAtPosting) return;
        var years = _res.AnnualCashHistory();
        if (Frontiers.SectorReceipts.Count == 0 || years.Length > 0 && years.All(y => !y.Partial))
        {
            Frontiers.SectorReceipts.Clear();
            Frontiers.FoundryReceipts = 0;
            foreach (var year in years)
                foreach (var row in year.Lines.Where(r => r.Income)) RecordFrontierReceipt(row.Category, row.Reason, row.Amount);
        }
        else
        {
            var ledger = _res.Cashbook.Where(e => e.Day >= Frontiers.LastReceiptDay).GroupBy(e => e.Day);
            foreach (var day in ledger)
                foreach (var entry in day.Skip(day.Key == Frontiers.LastReceiptDay ? Frontiers.CashEntriesSeenToday : 0))
                    RecordFrontierReceipt(entry.Category, entry.ReasonKey, entry.Amount);
        }
        Frontiers.ReceiptsAtPosting = true;
    }

    private void SettleFrontierLicenses()
    {
        var f = Frontiers;
        if (f.Projects.Count == 0 && f.Races.Count == 0 && f.RecoveryMonth < 0) return;
        var releases = _devMgr.ReleasedGameSources().ToArray();
        long buyers = releases.Sum(g => (long)(g.Market?.Receipts.LastOrDefault(r => r.Month == GameMonth)?.Units ?? 0));
        long devices = Industry.Hardware.Products.Sum(p => (long)(p.LastSale?.Month == GameMonth ? p.LastSale.Units : 0));
        int licensees = _competitor.OperatingStudios.Count(s => s.HasPlayerEngine);
        foreach (var (wall, p) in f.Projects.Where(kv => kv.Value.Stage == IndustryFrontierStage.Shipped).OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            long volume = wall switch { "silicon" => devices, "memory" => devices + buyers / 3,
                "compiler" => buyers / 2 + 60L * licensees, _ => buyers };
            float income = (float)Math.Min(1e10, (double)volume * FrontierConfig.Routes[p.Route].Royalty);
            if (income <= 0) continue;
            _res.EarnMoney(income, "engine_license", null, FrontierPrefix + "bill.royalty." + wall);
            p.Receipts += income;
        }
        foreach (var r in f.Races.Where(r => r.StrikeMonth >= 0 && IndustryEndlessRuleEnabled("rivals")))
        {
            if (ActiveFrontierRival(r) is not { } firm) continue;
            var rival = RivalStudio(firm.Name);
            if (r.Response == "license")
                _res.EarnMoney((float)(buyers * 3), "publishing_royalty", rival.Name, FrontierPrefix + "bill.partner");
            else if (GameMonth > r.ProtectionUntil && (r.Pivot.Length == 0 || !IndustryWallBroken(r.Pivot)))
            {
                float fee = (float)Math.Min(Math.Max(0, _res.Money - StudioDue), buyers + 2.0 * devices);
                if (fee > 0 && _res.SpendMoney(fee, "engine_license", rival.Name, FrontierPrefix + "bill.patent")) ReceiveStudioRevenue(rival, fee, StudioCashKind.Royalty, "player-patent");
            }
        }
        if (f.RecoveryMonth < 0) return;
        int lastIteration = Industry.Hardware.Products.Where(p => p.LaunchMonth > f.RecoveryMonth && p.ShippedUnits > 0)
            .Select(p => p.FirstSale?.Month ?? p.LaunchMonth).DefaultIfEmpty(f.RecoveryMonth).Max();
        int recoveryYears = Math.Max(0, GameMonth - lastIteration) / 12;
        int replacementYear = FrontierConfig.LossOfLicensesMonth / 12;
        double licenseRetention = Math.Clamp(1 - (recoveryYears - replacementYear + 1) / 4.0, .15, 1);
        // Licensees develop substitutes on the recovery clock. Each work's catalogue value ages from its release.
        var best = releases.Where(p => f.RecoveryIp.Length == 0 || p.DesktopId == f.RecoveryIp).Select(p => new {
            p.Name,
            Value = .001 * p.Revenue * Math.Pow(.80, Math.Max(0, GameMonth - p.OriginalReleaseMonth) / 12)
        }).MaxBy(p => p.Value);
        float licenses = (float)Math.Round(buyers * 1.5 + licenseRetention * licensees * 550 + (best?.Value ?? 0));
        if (licenses > 0) _res.EarnMoney(licenses, "engine_license", best?.Name, FrontierPrefix + "bill.catalog");
        if (f.PledgedReceipts <= 0) return;
        float installment = Math.Min(f.PledgedReceipts, (float)Math.Min(Math.Max(0, _res.Money - StudioDue), .20 * (licenses + buyers + devices)));
        if (installment > 0 && _res.SpendMoney(installment, "corporate_investment", null, FrontierPrefix + "bill.creditors")) f.PledgedReceipts -= installment;
    }

    // Hook at terminal default, after settlement of senior bills. A transient low balance cannot invoke this.
    internal bool TryRestructureIndustry()
    {
        if (!HasIndustryCampaign || !TerminalDefault || _gameOver || StudioDue <= 0) return false;
        _account.Defaults = DefaultLimit - 1;
        SettleDue();
        foreach (var issuer in _competitor.OperatingStudios.Where(s => s.CanTradeShares && s.Shareholders.GetValueOrDefault(StudioShares.Player) > 0).ToArray())
        {
            if (StudioDue <= 0) break;
            int count = (int)Math.Min(issuer.Shareholders[StudioShares.Player], Math.Ceiling(StudioDue / (issuer.SharePrice * .99)));
            if (_competitor.TryTradeStudioShares(issuer, StudioShares.Player, count, issuer.SharePrice)) SettleDue();
        }
        foreach (var (issuer,security) in Population.Securities) {
            if (StudioDue<=0) break;
            int held=CompetitorRegionalPlayerShares(issuer);
            if (!security.Tradable || held<=0) continue;
            int count=(int)Math.Min(held,Math.Ceiling(StudioDue/(security.Quote*.99)));
            if(SellCompetitorRegionalShares(issuer,count,security.Quote)) SettleDue();
        }
        if (StudioDue <= 0) { _account.Defaults = 0; return true; }
        var hw = Industry.Hardware;
        // Sell inventory before dismantling a studio that can still meet its bills.
        foreach (var p in hw.Products.Where(p => p.Inventory > 0 && p.InventoryValue > 0).OrderBy(p => p.LastSale?.NetCash ?? 0))
        {
            double salvage = .4 * p.InventoryValue / p.Inventory;
            int count = (int)Math.Min(p.Inventory, Math.Ceiling(StudioDue / salvage));
            IndustryHardwareMarkets.RemoveStock(p, count);
            _res.EarnMoney((float)(count * salvage), "corporate_recovery", p.Name, FrontierPrefix + "bill.liquidation");
            SettleDue();
            if (StudioDue <= 0) { _account.Defaults = 0; return true; }
        }
        SuspendIndustryFrontier();
        foreach (var line in hw.Lines.OrderBy(l => l.Efficiency).ToArray())
        {
            hw.Lines.Remove(line);
            IndustryMonthlyDepreciation = (float)IndustryHardwareMonthlyDepreciation;
            SellCapitalEquipment(line.CapitalId, (float)(IndustryHardwareFactory.LinePrice(0, line.Process) * .35), "corporate_recovery", null, FrontierPrefix + "bill.liquidation");
            SettleDue();
            if (StudioDue <= 0) { _account.Defaults = 0; return true; }
        }
        while (Engineering.InstalledTier > 0) {
            double proceeds = .35 * HardwareEngineeringBalance.At("capex", Engineering.InstalledTier);
            Engineering.InstalledTier--;
            SellCapitalEquipment(-Engineering.InstalledTier - 1, (float)proceeds, "corporate_recovery", null, FrontierPrefix + "bill.liquidation");
            SettleDue();
            if (StudioDue <= 0) { _account.Defaults = 0; return true; }
        }
        foreach (var p in hw.Products) if (p.Blueprint.Form is IndustryDevice.Home or IndustryDevice.Handheld or IndustryDevice.Arcade) p.Retired = true;
        // Convert remaining debt once. Accrued principal already includes the principal of overdue installments.
        Kernel.Finance.Pending.ConvertedPayables += SeniorDue;
        Kernel.Finance.Pending.ConvertedInterest += Loan.DueInterest;
        Frontiers.PledgedReceipts += SeniorDue + Loan.GetEarlyPayoff() + (float)hw.DepreciationDue;
        _account.Rent = _account.Maintenance = _account.F19SocialInsuranceDue = _victoryMgr.WagesDue = 0;
        hw.DepreciationDue = 0;
        ConvertPlayerBankClaim();
        _account.Defaults = 0;
        var team = _empMgr.Employees.OrderByDescending(e => e.IsFounder).ThenByDescending(e => e.IsChiefArchitect).ThenByDescending(e => e.CanMentor).ThenByDescending(e => e.GetHighestLevel()).ThenBy(e => e.Id).ToArray();
        foreach (var emp in team.Skip(Math.Max(1, (team.Length + 2) / 3))) _empMgr.DismissEmployee(emp);
        _devMgr.IsPublisher = true;
        _techMgr.EngineOpenForLicense = true;
        Frontiers.RecoveryIp = _devMgr.ReleasedGameSources().Where(GameDevManager.UsesFullProduction)
            .OrderByDescending(g => g.Revenue * Math.Pow(.8, Math.Max(0, GameMonth - g.OriginalReleaseMonth) / 12))
            .ThenBy(g => g.DesktopId, StringComparer.Ordinal).FirstOrDefault()?.DesktopId ?? "";
        Frontiers.RecoveryMonth = GameMonth;
        Frontiers.Restructurings++;
        FrontierRecord("recovery:" + GameMonth, "event.recovery");
        FrontierNotice("event.recovery");
        return true;
    }
}
