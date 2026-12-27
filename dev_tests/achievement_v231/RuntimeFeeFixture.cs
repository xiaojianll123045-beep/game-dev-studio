using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    internal void AssertRuntimeFeeContract()
    {
        const string achievement = "ach_runtime_betrayal";
        static void Check(bool passed, string why)
        {
            if (!passed) throw new InvalidOperationException("Runtime Fee: " + why);
        }

        EnsureCompetitorPopulation();
        Empire.Divisions.RemoveAll(division => division.Kind == EmpireKind.Engine);
        var engine = new GameEngine { Name = "Runtime Fee QA", Generation = 1, BizModel = EngineBizModel.Buyout, BuyoutPrice = 100 };
        Engines.Add(engine);
        int slot = Engines.Count - 1;
        Check(!ApplyRuntimeFee(engine), "no EngineLabDivision or external license");
        Empire.Divisions.Add(new() { Kind = EmpireKind.Engine, Staff = 5, Target = 5 });
        Check(!ApplyRuntimeFee(engine), "no active customer");

        var licensees = _competitor.OperatingStudios.Where(s => !ControlsCorporateStudio(s) && !s.HasPlayerEngine).Take(4).ToArray();
        Check(licensees.Length == 4, "test needs four external studios");
        var sponsored = licensees[2];
        var noInstalls = licensees[3];
        foreach (var studio in licensees)
        {
            int companyId = CompetitorCompanyId(studio.Name);
            if (!Industry.Population.Active.Exists(company => company.Id == companyId))
                AdmitPopulationCompany(companyId, studio.Name, studio.FoundedMonth, CompetitorTier.Specialist, "studio");
        }
        licensees = licensees.Take(2).ToArray();
        _competitor.RegisterSponsoredEngine(sponsored, engine, slot, GameMonth);
        sponsored.Releases.Add(new() { Name = "QA sponsored installs", Sales = 25_000, EngineSlot = slot, ReleaseMonth = GameMonth });
        Check(_competitor.SignEngineLicense(noInstalls, slot, GameMonth), "commercial contract without active installs");
        noInstalls.Releases.Add(new() { Name = "QA zero installs", Sales = 0, EngineSlot = slot, ReleaseMonth = GameMonth });
        noInstalls.Releases.Add(new() { Name = "QA old installs", Sales = 25_000, EngineSlot = slot, ReleaseMonth = GameMonth - RuntimeFeeInstallWindowMonths });
        Check(PreviewRuntimeFee(engine) == (0, 0L, 0f) && !ApplyRuntimeFee(engine) && RuntimeFeeReceipt == null &&
            OpenSourceEngineThreat == 0 && !AchievementV231Progress.IsUnlocked(achievement),
            "sponsored buyout and commercial contract without active installs do not trigger the action");
        var sponsoredReceipt = new EngineRuntimeFeeEvent(GameMonth, slot, 25_000, 25_000,
            new[] { CompetitorCompanyId(sponsored.Name) });
        Check(!HasCommercialRuntimeFeeInstalls(sponsoredReceipt), "an old pending sponsor-only receipt cannot award commercial betrayal");
        foreach (var studio in licensees)
        {
            Check(_competitor.SignEngineLicense(studio, slot, GameMonth), "commercial engine contract");
            studio.Releases.Add(new() { Name = "QA active installs", Sales = 25_000, EngineSlot = slot, ReleaseMonth = GameMonth });
            studio.Releases.Add(new() { Name = "QA excluded engine", Sales = 500_000, EngineSlot = -1, ReleaseMonth = GameMonth });
            studio.Releases.Add(new() { Name = "QA expired installs", Sales = 500_000, EngineSlot = slot, ReleaseMonth = GameMonth - RuntimeFeeInstallWindowMonths });
        }
        float sponsoredCash = sponsored.Money, noInstallsCash = noInstalls.Money;
        double engineRevenue = engine.TotalRevenue;
        var wallets = licensees.Select(studio => studio.Money).ToArray();
        _devMgr.PublisherReputation = .8f;
        Empire.LockIn = .9;
        var affectedIds = licensees.Select(studio => CompetitorCompanyId(studio.Name)).Order().ToArray();
        var trustBefore = licensees.Select(studio => DipPair(RivalPlayer, studio.Name)?.Trust ?? 0).ToArray();
        var sponsorTrust = DipPair(RivalPlayer, sponsored.Name)?.Trust ?? 0;
        var idleTrust = DipPair(RivalPlayer, noInstalls.Name)?.Trust ?? 0;
        float openingCash = _res.Money;
        var quote = PreviewRuntimeFee(engine);
        Check(quote == (2, 50_000L, 50_000f), "only recent installs of the selected engine enter the bill");
        Check(ApplyRuntimeFee(engine) && !ApplyRuntimeFee(engine), "once-only action");
        Check(_res.Money == openingCash + 50_000 && engine.TotalRevenue == engineRevenue + 50_000, "cash and existing engine ledger");
        Check(sponsored.Money == sponsoredCash && noInstalls.Money == noInstallsCash &&
            RuntimeFeeReceipt.AffectedCompanyIds.SequenceEqual(affectedIds), "only paying customers with active installs were charged");
        Check((DipPair(RivalPlayer, sponsored.Name)?.Trust ?? 0) == sponsorTrust &&
            (DipPair(RivalPlayer, noInstalls.Name)?.Trust ?? 0) == idleTrust, "unbilled customers retain their bilateral trust");
        Check(Math.Abs(_devMgr.PublisherReputation - .40f) < 1e-6 && Math.Abs(Empire.LockIn - .45) < 1e-6 && OpenSourceEngineThreat == .35,
            "brand, ecosystem and global substitution pressure");
        for (int i = 0; i < licensees.Length; i++)
        {
            Check(licensees[i].Money == wallets[i] - 25_000 && DipPair(RivalPlayer, licensees[i].Name) is { Trust: <= -.30 } relation &&
                DipPair(licensees[i].Name, RivalPlayer) == relation && relation.Trust < trustBefore[i] &&
                DipBuyer(licensees[i].Name, RivalPlayer, relation).Breach,
                "customer debit and immediate trust loss");
            Check(RuntimeFeeCoalitionVictim(0, CompetitorCompanyId(licensees[i].Name)), "district and full-tier victims are eligible for coalition");
        }
        Check(!AchievementV231Progress.IsUnlocked(achievement) && RuntimeFeeReceipt is { Published: false }, "award is pending before Step 7");
        var pending = RuntimeFeeReceipt;
        Check(HasCommercialRuntimeFeeInstalls(pending with { CommercialVerified = false }), "old paid receipt can be certified from the contract and installs");
        string pendingHash = IndustryWorldHash();
        Industry.RuntimeFee = pending with { Published = true };
        Check(IndustryWorldHash() == pendingHash, "publication status is outside the deterministic world hash");
        Industry.RuntimeFee = pending;
        using (var saved = JsonDocument.Parse(BuildSaveJson()))
        {
            var restored = CampusPersistence.ReadCampaign(saved.RootElement.GetProperty("industryCampaign"));
            ValidateRuntimeFee(restored, saved.RootElement, GameMonth);
            Check(restored.RuntimeFee is { Published: false, Amount: 50_000 } && restored.OpenSourceEngineThreat == .35 &&
                restored.RuntimeFee.AffectedCompanyIds.SequenceEqual(RuntimeFeeReceipt.AffectedCompanyIds), "pending event and threat survive save/restore");
            foreach (var customer in saved.RootElement.GetProperty("competitors").EnumerateArray().Select(DeserializeStudio)
                .Where(studio => licensees.Any(licensee => licensee.Name == studio.Name)))
                Check(customer.Releases.Any(release => release.EngineSlot == slot && release.Sales == 25_000), "release engine survives save/restore");
        }
        // The fee can leave an actual customer in debt. Finance these same billed studios
        // for the next opening, then escrow the first customer's observed surplus for the vote.
        float dues = (float)DipRule("poolQuarterCost");
        foreach (var studio in licensees)
            studio.PostCash(Math.Max(0, 250_000d + dues - studio.Money), StudioCashKind.Grant, "qa/runtime-fee-working-capital");
        float otherCash = licensees[1].Money;
        double reserve = (double)licensees[0].Money - dues + 1;
        licensees[0].PostCash(-reserve, StudioCashKind.Escrow, "qa/runtime-fee-reserve");
        var review = new DiplomacyDecisionTime(GameMonth, RivalQuarter, true);
        Check(review.Reviews(0) && licensees[0].Money == dues - 1 && licensees[1].Money >= dues &&
            !CaptureDiplomacyCoalitions(review).Any(order => order.Target == 0),
            "one solvent victim cannot form a two-studio coalition");
        licensees[0].PostCash(1, StudioCashKind.Escrow, "qa/runtime-fee-reserve");
        var resistance = ReadDiplomacyCoalition(0, new HashSet<int>());
        Check(resistance?.Victims.Length == 2 && resistance.Victims.SequenceEqual(affectedIds), "coalition order contains both affected studios");
        PlanIndustryDiplomacyOrders();
        var signed = Industry.DiplomacyOrders?.Coalitions.SingleOrDefault(order => order.Target == 0);
        Check(signed?.Victims.SequenceEqual(affectedIds) == true && licensees[0].Money == dues &&
            licensees[1].Money == otherCash && Diplomacy.Company(0) is { PoolProgress: 0, PoolPaid: 0 },
            "Step 6 signs the two victims at the affordability threshold without collecting dues");
        licensees[0].PostCash(reserve - 1, StudioCashKind.Escrow, "qa/runtime-fee-reserve");
        int switchCompany = CompetitorCompanyId(licensees[0].Name);
        int switchMonth = GameMonth + 2;
        MarketRivals.Seed = Enumerable.Range(1, 1000).First(seed =>
            RivalDraw(seed, switchMonth, $"engine-open-source/{switchCompany}", 1_000_000) < 56_000);
        string profile = Godot.ProjectSettings.GlobalizePath("user://player_profile.json");
        System.IO.Directory.CreateDirectory(profile);
        try
        {
            Check(StepIndustryMonth(), "real month reaches Step 7 even when profile write fails");
        }
        finally { System.IO.Directory.Delete(profile); }
        Check(Diplomacy.Company(0) is { PoolProgress: 1 } pool && pool.PoolPaid == 2 * dues &&
            DipPair(licensees[0].Name, licensees[1].Name)?.Pacts(GameMonth).HasFlag(CompetitorPact.CrossLicense) == true,
            "next opening collects both dues and gives the two paying members a cross-license");
        Check(_monthEvents.Queue.Single(entry => entry.Id == EngineRuntimeFeeEvent.Id).Payload is EngineRuntimeFeeEvent { Amount: 50_000, CommercialVerified: true } &&
            RuntimeFeeReceipt is { Published: false, CommercialVerified: true } && !AchievementV231Progress.IsUnlocked(achievement),
            "failed account write leaves the receipt pending after the first Step 7 event");
        Check(licensees[0].License?.EngineSlot == slot && Industry.RuntimeEngineSwitches.Any(order =>
            order.CompanyId == switchCompany && order.EffectiveMonth == switchMonth && order.EngineSlot == slot),
            "Step 6 signs the engine switch while leaving this month's license intact");
        using (var saved = JsonDocument.Parse(BuildSaveJson())) {
            var restored = CampusPersistence.ReadCampaign(saved.RootElement.GetProperty("industryCampaign"));
            ValidateRuntimeFee(restored, saved.RootElement, GameMonth);
            Check(restored.RuntimeEngineSwitches.SequenceEqual(Industry.RuntimeEngineSwitches), "queued switch survives save/restore");
        }
        string firstCustomer = licensees[0].Name;
        const string pendingSave = "user://qa-pending-runtime-fee.json";
        Check(SaveGame(pendingSave) && LoadGame(pendingSave) && RuntimeFeeReceipt is { Published: false },
            "pending receipt survives a real save and reload after profile write failure");
        bool pendingAtCommit = false;
        void ObserveCommit() => PublishAfterMonth(() => pendingAtCommit = !_closingMonth && Kernel.Month == GameMonth &&
            RuntimeFeeReceipt is { Published: false } && !AchievementV231Progress.IsUnlocked(achievement));
        KernelAfterFinanceProbe += ObserveCommit;
        try
        {
            Check(StepIndustryMonth() && pendingAtCommit && !_monthEvents.Queue.Any(entry => entry.Id == EngineRuntimeFeeEvent.Id) &&
                Industry.Milestones.Count(entry => entry.Id == EngineRuntimeFeeEvent.Id) == 1 && OpenSourceEngineThreat == .35,
                "award waits for month commit, event is published once and permanent threat remains");
        }
        finally { KernelAfterFinanceProbe -= ObserveCommit; }
        using (var stored = JsonDocument.Parse(System.IO.File.ReadAllText(profile)))
            Check(RuntimeFeeReceipt.Published && AchievementV231Progress.IsUnlocked(achievement) &&
                stored.RootElement.GetProperty("achievement_v231").GetProperty("unlocked").EnumerateArray()
                    .Any(id => id.GetString() == achievement), "retry commits the account unlock before marking the receipt published");
        var switched = RivalStudio(firstCustomer);
        Check(switched is { License: null, HasPlayerEngine: false } && DiplomacyEngineReplaced(switched),
            "signed switch migrates the studio to open-source tools at the next opening");
    }
}
