#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    // Both branches start with the same dated career, cash, tooling and accounting history.
    internal void CheckDesktopMaskRespins()
    {
        static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException("Mask respin: " + message);
        }
        void CloseMonth()
        {
            int month = GameMonth;
            OnMonthEnd();
            Check(GameMonth == month + 1 && Kernel.Month == GameMonth, "career clock stopped at " + month);
        }

        // Probe the same mask quotation that player tape-outs and competitor factories use.
        var prototype = new IndustryHardwareProduct { Id = 3, Name = "Verification sample", Blueprint = new() { Asic = true, Architecture = 3 } };
        var raw = new HardwareMaskVerification(0, 0);
        var suite = new HardwareMaskVerification(1, 0);
        var verified = new HardwareMaskVerification(1, 1);
        Check(raw.FailureChance(3) > suite.FailureChance(3) && suite.FailureChance(3) > verified.FailureChance(3), "independent EDA and formal coverage");
        int failed = 0, metalCount = 0, fullyVerifiedFailures = 0;
        const int observations = 50000;
        for (int seed = 0; seed < observations; seed++) {
            prototype.RespinDue = 0;
            QuoteMaskStepping(prototype, 600000, seed, raw);
            if (prototype.RespinDue > 0) {
                failed++;
                if (prototype.RespinMonths <= 2) metalCount++;
            }
            prototype.RespinDue = 0;
            QuoteMaskStepping(prototype, 600000, seed, verified);
            if (prototype.RespinDue > 0) fullyVerifiedFailures++;
        }
        double measured = (double)failed / observations, verifiedRate = (double)fullyVerifiedFailures / observations;
        double metalShare = (double)metalCount / failed;
        Check(Math.Abs(measured - raw.FailureChance(3)) < .015 && Math.Abs(verifiedRate - verified.FailureChance(3)) < .015 &&
            Math.Abs(metalShare - HardwareEngineeringBalance.Get("respinMetalShare")) < .015, "production sampling odds");
        var eda = new EmpireSoftware { Id = "eda", Users = 3, CodeDebt = .25 };
        Empire.Products.Add(eda);
        try {
            Check(Math.Abs(PlayerMaskVerification().EdaMaturity - .8) < 1e-8, "active EDA product");
            eda.Frozen = true;
            Check(PlayerMaskVerification().EdaMaturity == 0, "frozen EDA still in use");
        } finally { Empire.Products.Remove(eda); }
        Frontiers.Projects.Add("compiler", new() { Stage = IndustryFrontierStage.Validation, Validation = FrontierConfig.ProofTarget * .5 });
        try {
            Check(Math.Abs(PlayerMaskVerification().FormalCoverage - .5) < 1e-8, "validation checkpoint");
            Frontiers.Projects["compiler"].Stage = IndustryFrontierStage.Shipped;
            Check(PlayerMaskVerification().FormalCoverage == 1, "verified compiler delivery");
        } finally { Frontiers.Projects.Remove("compiler"); }
        GD.Print($"MASK VERIFICATION PASS seeds={observations} raw={measured:P2} qualified={verifiedRate:P2} metal={metalShare:P2} full={1-metalShare:P2}");

        _res.EarnMoney(10_000_000, "qa_fixture");
        while (GameMonth < 120) CloseMonth();
        Hardware.Draft.Form = IndustryDevice.Home;
        Hardware.Draft.Asic = true;
        Hardware.Draft.Price = 250;
        Check(BuyHardwareLine(), "fixture could not buy line");
        const string slot = "user://desktop-mask-branches.json";
        Check(SaveGame(slot), "fixture could not save start month");
        foreach (bool metal in new[] { true, false })
        {
            Check(LoadGame(slot), "fixture could not restore start month");
            Industry.Technology.Decisions.Add(new IndustryTechDecision(TechRoadmap.ByRoute["asic"].Id, "asic", 0, 1));
            string name = metal ? "A0-Metal" : "A0-Full";
            Hardware.DraftName = name;
            var blueprint = EngineeringDraft(Hardware.Draft);
            var quote = HardwareQuote(Hardware.Draft, HardwareEfficiency(Hardware.Draft), false);
            double due = quote.Nre * (metal ? HardwareEngineeringBalance.Get("metalNreRatio") : 1);
            Check(due > 0, "empty design quote");
            var preview = new IndustryHardwareProduct { Id = Hardware.Products.Count + 1, Name = name, Blueprint = blueprint };
            for (int seed = 1; seed <= 5000; seed++)
            {
                MarketRivals.Seed = seed;
                preview.PaidMaskRepairs = 0;
                preview.RespinDue = 0;
                EngineeringTapeout(preview, quote);
                if (preview.RespinDue != due) continue;
                preview.PaidMaskRepairs = 1;
                preview.RespinDue = 0;
                QuoteMaskRepair(preview, quote.Nre);
                if (metal ? preview.RespinDue != 0 : preview.RespinDue != quote.Nre) continue;
                if (!metal) {
                    preview.PaidMaskRepairs = 2;
                    preview.RespinDue = 0;
                    QuoteMaskRepair(preview, quote.Nre);
                    if (preview.RespinDue != 0) continue;
                }
                break;
            }
            Check(CommissionHardware(), name + " commissioning failed");
            var product = Hardware.Products.Last();
            Hardware.DraftName = "Reuse pending mask";
            double beforeReuse = _res.Money;
            Check(EngineeringDesignError(EngineeringDraft(Hardware.Draft)) == "engineering.mask_pending" &&
                !CommissionHardware() && _res.Money == beforeReuse, "a dependent SKU bypassed an unpaid mask defect");
            int delay = product.RespinMonths;
            Check(product.RespinDue == due && (metal ? delay is 1 or 2 : delay is >= 4 and <= 6), name + " quotation / lead");
            int originalDate = product.LaunchMonth;
            while (GameMonth < originalDate) CloseMonth();
            Check(product.RespinDue == 0 && product.LaunchMonth == originalDate + delay && product.ShippedUnits == 0,
                name + " launch not held for respin");
            var receipts = _res.Cashbook.Where(r => r.Detail == name && r.ReasonKey == "industry.hardware.cash.engineering").ToArray();
            Check(receipts.Length == 2 && Math.Abs(receipts[0].Amount + quote.Nre) < 1 && Math.Abs(receipts[1].Amount + due) < 1,
                name + " NRE cash receipts");
            var finance = Kernel.Finance;
            var statement = KernelLastStatement;
            var asset = finance.Assets.Single(a => a.Start == originalDate && a.Kind == IndustryKernelAssetKind.Equipment && a.Owner == 0);
            int life = (int)KernelRules.AssetLifeYears[(int)asset.Kind] * 12;
            double monthly = asset.Cost / life;
            Check(Math.Abs(asset.Cost - due) < 1 && Math.Abs(statement.Capex - asset.Cost) < 1 &&
                Math.Abs(finance.CarryingValue(KernelRules, asset, originalDate) - (asset.Cost - monthly)) < .001,
                name + " cash, CapEx and carrying basis diverged");
            Check(Math.Abs(statement.Depreciation - finance.Assets.Where(a => a.Start <= originalDate).Sum(a =>
                a.Cost / (KernelRules.AssetLifeYears[(int)a.Kind] * 12))) < .01, name + " monthly statement depreciation");
            CloseMonth();
            Check(_res.Cashbook.Count(r => r.Detail == name && r.ReasonKey == "industry.hardware.cash.engineering") == 2,
                name + " duplicate charge at next close");
            GD.Print($"MASK RESPIN PASS {name} first={quote.Nre} respin={asset.Cost} monthly={monthly} launch={originalDate}->{product.LaunchMonth}");
            if (!metal) {
                const string inFlight = "user://desktop-mask-repair.json";
                Check(SaveGame(inFlight) && LoadGame(inFlight), "second silicon stepping cannot resume from a save");
                product = Hardware.Products.Single(p => p.Name == name);
                // The same second failure on a cash-constrained balance cannot be bypassed by relaunching or reloading.
                Check(_res.SpendMoney(_res.Money - 100_000, "qa_fixture"), "prepare cash-constrained branch");
                GameMonth = product.LaunchMonth;
                int paid = product.PaidMaskRepairs;
                float available = _res.Money;
                SettleMaskRepair(product);
                SettleMaskRepair(product);
                Check(product.RespinDue == quote.Nre && _res.Money == available && product.PaidMaskRepairs == paid && product.ShippedUnits == 0,
                    "unfunded full repair lost the outstanding invoice, delivered product, or overdrew cash");
                GD.Print($"MASK CASH SHORTFALL PASS cash={available} payable={product.RespinDue} units={product.ShippedUnits}");
                Check(LoadGame(inFlight), "restore funded branch");
                product = Hardware.Products.Single(p => p.Name == name);
            }
            int retest = product.LaunchMonth;
            while (GameMonth < retest) CloseMonth();
            if (!metal) {
                Check(product.PaidMaskRepairs == 2 && product.OriginalMaskNre == quote.Nre && product.ShippedUnits == 0 &&
                    product.LaunchMonth - retest is >= 4 and <= 6 && Math.Abs(KernelLastStatement.Capex - due) < 1,
                    "second full revision did not defer production and pay its own mask invoice");
                while (GameMonth < product.LaunchMonth) CloseMonth();
            }
            Check(product.OriginalMaskNre == 0 && product.RespinDue == 0 && product.PaidMaskRepairs == (metal ? 1 : 2),
                "final test did not release the validated mask");
            GD.Print($"MASK REVISION PASS {name} paidRepairs={product.PaidMaskRepairs} approved={GameMonth}");
        }
    }
}
#endif
