#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    private const int ParityEngineMonths = 120;

    private sealed record ParityLicenseState(int Month, float PlayerCash, float PlayerDue, float SellerCash,
        bool PlayerCanUse, bool PlayerHasTitle, WorldTechEvidence Origin, WorldTechPaidLicense[] Contracts,
        WorldTechEvidence[] PlayerReceipts, ResourceManager.CashEntry[] PlayerDebits,
        bool SellerHasAuditedBook, StudioCashVoucher[] SellerCredits);

    internal void ObserveParityLicense(string output, string input, string manifest)
    {
        using var steps = ParityEvidence.Journal(output, "driver.jsonl");
        using var commands = ParityEvidence.Journal(output, "player-commands.jsonl");
        using var audit = ParityEvidence.Journal(output, "license.jsonl");
        using var saved = SaveFileIO.Read(input);
        var clock = SavedStudioClock.Read(saved.RootElement);
        float savedCash = saved.RootElement.GetProperty("meta").GetProperty("Money").GetSingle();
        using var selection = JsonDocument.Parse(File.ReadAllBytes(manifest));
        var selected = selection.RootElement;
        string inputSha256 = ParityEvidence.Sha(File.ReadAllBytes(input));
        RequireParityLicense(GameMonth == clock.Month && GameMonth == Kernel.Month && GameMonth == Industry.LastMonth &&
            clock.Calendar.IsIndustry && HasStudioClock && HasIndustryCampaign && _res.Money == savedCash &&
            inputSha256 == selected.GetProperty("sourceSha256").GetString() &&
            ReplayStreams?.Seed == selected.GetProperty("seed").GetUInt64(),
            "The branch did not load the selected formal save.");

        var offers = new List<(WorldTechEvidence Origin, AIStudio Seller, RivalTechnologyQuote Quote, bool CanPay)>();
        bool eligibleOrigin = false;
        foreach (var candidate in selected.GetProperty("candidates").EnumerateArray()) {
            var expected = candidate.GetProperty("origin").Deserialize<WorldTechEvidence>();
            bool eligible = expected is { Source: "ai_research", Kind: WorldTechEvidenceKind.Actual, SourceCompanyId: null } &&
                expected.CompanyId?.StartsWith("studio/", StringComparison.Ordinal) == true &&
                expected.Month is int completionMonth && completionMonth > 0 && completionMonth <= GameMonth &&
                WorldTechnology.FirstEvidence(expected.TechId) == expected && !_techMgr.IsResearched(expected.TechId) &&
                !WorldTechnology.ToSave().Evidence.Any(r => r.TechId == expected.TechId && r.CompanyId == PlayerTechCompany) &&
                !Industry.TechnologyLicenses.Any(c => c.TechId == expected.TechId && c.Buyer == PlayerTechCompany);
            var provider = eligible ? FindParityLicenseSeller(expected.CompanyId) : null;
            var liveQuote = provider == null ? null : RivalTechnologyQuotes(provider).SingleOrDefault(q =>
                q.TechId == expected.TechId && q.Seller == expected.CompanyId && q.Buyer == PlayerTechCompany &&
                q.Month == GameMonth && q.Price > 0);
            ParityEvidence.Append(audit, new { stage = "live-candidate", month = GameMonth, expected, eligible,
                sellerName = provider?.Name, liveQuote });
            eligibleOrigin |= eligible;
            if (liveQuote != null)
                offers.Add((expected, provider, liveQuote, CanPayTechnologyQuote(null, provider, liveQuote.Price)));
        }
        if (offers.Count == 0) {
            ParityEvidence.WriteFile(output, "catch-up-result.json", new {
                status = eligibleOrigin ? "unavailable_quote" : "no_eligible_save", month = GameMonth
            });
            return;
        }

        var (origin, seller, quote, canPay) = offers.OrderByDescending(offer => offer.CanPay).First();
        string tech = origin.TechId;
        var before = ReadParityLicenseState(seller, quote);
        ParityEvidence.Append(audit, new {
            stage = "quoted", input, inputSha256, manifest,
            sellerName = seller.Name, sellerLegalId = CompetitorCompanyId(seller.Name), buyer = PlayerTechCompany, before, quote,
            playerAvailableCash = before.PlayerCash - before.PlayerDue, canPay,
            bothWalletsRepresentable = FrontierPatentPayment(before.PlayerCash, before.SellerCash, quote.Price) == quote.Price
        });
        RequireParityLicense(!before.PlayerCanUse && !before.PlayerHasTitle && before.Contracts.Length == 0 &&
            before.PlayerReceipts.Length == 0 && before.SellerCredits.Length == 0,
            "The input branch already has a player claim or seller voucher for the candidate technology.");
        SaveParityCheckpoint(output, "before-purchase.json", steps);

        bool bought = BuyRivalTechnology(quote); // Same production command used by the rival technology desk.
        ParityEvidence.Append(commands, new { command = "BuyRivalTechnology", quote, accepted = bought });
        var after = ReadParityLicenseState(seller, quote);
        ParityEvidence.Append(audit, new { stage = "after-purchase", quote, accepted = bought, after,
            buyerPaid = (double)before.PlayerCash - after.PlayerCash, sellerReceived = (double)after.SellerCash - before.SellerCash });
        if (!bought) {
            bool unchanged = SameParityLicenseState(before, after);
            bool insufficient = before.PlayerCash - before.PlayerDue < quote.Price;
            ParityEvidence.WriteFile(output, "catch-up-result.json", new {
                status = unchanged ? (insufficient ? "insufficient_available_cash" : "purchase_rejected") : "rejection_changed_state",
                month = GameMonth, quote, unchanged, before, after
            });
            RequireParityLicense(unchanged, "A rejected quote changed wallets, license rights or vouchers.");
            SaveParityCheckpoint(output, "after-rejection.json", steps);
            return;
        }

        RequireParityLicense(canPay && VerifiedParityLicense(after, quote, origin) &&
            (double)before.PlayerCash - after.PlayerCash == quote.Price && (double)after.SellerCash - before.SellerCash == quote.Price &&
            after.PlayerDebits.Length == before.PlayerDebits.Length + 1 &&
            after.PlayerDebits.Take(before.PlayerDebits.Length).SequenceEqual(before.PlayerDebits) &&
            after.PlayerDebits[^1].Amount == -quote.Price && after.PlayerDebits[^1].Balance == after.PlayerCash &&
            before.SellerHasAuditedBook && after.SellerHasAuditedBook &&
            after.SellerCredits is [var credit] && credit.Amount == quote.Price && credit.Month == quote.Month,
            "Production purchase did not reconcile the price, both wallets, acquisition receipt and contract.");
        SaveParityCheckpoint(output, "after-purchase.json", steps);
        ReloadParityLicenseSlot(output, "after-purchase.json", steps);
        var reloaded = ReadParityLicenseState(FindParityLicenseSeller(quote.Seller), quote);
        ParityEvidence.Append(audit, new { stage = "after-load", reloaded, matches = SameParityLicenseState(after, reloaded) });
        RequireParityLicense(SameParityLicenseState(after, reloaded), "Reload changed the payment, rights or vouchers.");

        bool duplicate = BuyRivalTechnology(quote);
        ParityEvidence.Append(commands, new { command = "BuyRivalTechnology", scenario = "duplicate after reload", quote, accepted = duplicate });
        var repeated = ReadParityLicenseState(FindParityLicenseSeller(quote.Seller), quote);
        bool stillListed = RivalTechnologyQuotes(FindParityLicenseSeller(quote.Seller)).Any(q => q.TechId == tech);
        ParityEvidence.Append(audit, new { stage = "duplicate-after-load", duplicate, stillListed, repeated });
        RequireParityLicense(!duplicate && !stillListed && SameParityLicenseState(reloaded, repeated),
            "The reloaded paid license could be quoted or settled again.");

        var use = tech == "save_system" ? ApplyParitySaveSystem(output, steps, commands, audit) : null;
        use ??= ApplyParityLicense(tech, commands, audit);
        if (use != null) {
            SaveParityCheckpoint(output, "after-application.json", steps);
            ReloadParityLicenseSlot(output, "after-application.json", steps);
            bool applicationPersisted = use.Kind switch {
                "console_project" => _devMgr.Projects.Any(p => p.DesktopId == use.ProductId && p.PostRelease == PostReleaseType.ConsoleHardware),
                "engine_upgrade" => Engines.Any(e => e.Name == use.ProductId && e.Generation == use.Generation && e.AppliedTechs.Contains(tech)),
                "studio_project" => _devMgr.Projects.Any(p => p.DesktopId == use.ProductId && p.Genre == GameGenre.RPG && p.GraphicsScore == use.Graphics),
                _ => false
            };
            var applicationReload = ReadParityLicenseState(FindParityLicenseSeller(quote.Seller), quote);
            ParityEvidence.Append(audit, new { stage = "application-after-load", use, applicationPersisted, applicationReload });
            RequireParityLicense(applicationPersisted && VerifiedParityLicense(applicationReload, quote, origin),
                "The licensed application or its paid rights did not survive reload.");
        }
        ParityEvidence.WriteFile(output, "catch-up-result.json", new {
            status = use == null ? "purchase_verified_application_blocked" : "purchase_and_application_verified",
            quote, origin, after, use,
            sellerReceiptCount = after.SellerCredits.Length, duplicateRejectedAfterReload = true
        });
    }

    private void ReloadParityLicenseSlot(string output, string slot, StreamWriter steps)
    {
        bool loaded = LoadGame(Path.Combine(output, slot));
        ParityEvidence.Append(steps, new { action = "LoadGame", slot, loaded, actual = GameMonth });
        RequireParityLicense(loaded, $"The production slot {slot} could not be reloaded.");
    }

    private AIStudio FindParityLicenseSeller(string company) =>
        _competitor.Studios.SingleOrDefault(s => RivalTechCompany(s.Name) == company);

    private ParityLicenseState ReadParityLicenseState(AIStudio seller, RivalTechnologyQuote quote)
    {
        RequireParityLicense(seller != null, "The licensed seller is missing from the reloaded career.");
        string tech = quote.TechId;
        var receipts = WorldTechnology.ToSave().Evidence.Where(r => r.TechId == tech && r.CompanyId == PlayerTechCompany).ToArray();
        var contracts = Industry.TechnologyLicenses.Where(c => c.TechId == tech && c.Buyer == PlayerTechCompany).ToArray();
        string receiptId = LicenseReceiptId(new(tech, quote.Buyer, quote.Seller, quote.Month, quote.Price));
        var debits = _res.Cashbook.Where(r => r.Category == "engine_license" && r.Amount < 0 && r.Detail == seller.Name &&
            (r.AccountingMonth ?? GameMonth) == GameMonth).ToArray();
        var sellerBook = PopulationCompany(seller.Name)?.CashBook;
        var credits = sellerBook?.Vouchers.Where(v => v.Kind == StudioCashKind.Royalty && v.Source == receiptId).ToArray() ?? [];
        return new(GameMonth, _res.Money, StudioDue, seller.Money, _techMgr.IsResearched(tech),
            receipts.Any(WorldTechOpenSource.HasTitle), WorldTechnology.FirstEvidence(tech), contracts, receipts, debits,
            sellerBook != null, credits);
    }

    private static bool SameParityLicenseState(ParityLicenseState a, ParityLicenseState b) =>
        a.Month == b.Month && a.PlayerCash == b.PlayerCash && a.PlayerDue == b.PlayerDue && a.SellerCash == b.SellerCash &&
        a.PlayerCanUse == b.PlayerCanUse && a.PlayerHasTitle == b.PlayerHasTitle && a.Origin == b.Origin &&
        a.SellerHasAuditedBook == b.SellerHasAuditedBook &&
        a.Contracts.SequenceEqual(b.Contracts) && a.PlayerReceipts.SequenceEqual(b.PlayerReceipts) &&
        a.PlayerDebits.SequenceEqual(b.PlayerDebits) && a.SellerCredits.SequenceEqual(b.SellerCredits);

    private static bool VerifiedParityLicense(ParityLicenseState state, RivalTechnologyQuote quote, WorldTechEvidence origin) =>
        state.PlayerCanUse && !state.PlayerHasTitle && state.Origin == origin &&
        state.Contracts is [var contract] && contract.TechId == quote.TechId && contract.Buyer == PlayerTechCompany &&
        contract.Seller == quote.Seller && contract.Month == quote.Month && contract.Paid == quote.Price &&
        state.PlayerReceipts is [var receipt] && receipt == PaidTechnologyLicenseEvidence(contract);

    private static void RequireParityLicense(bool check, string failure)
    {
        if (!check) throw new InvalidOperationException(failure);
    }

    private sealed record ParityApplication(string Kind, string ProductId, int Month, int? Generation = null, float? Graphics = null);

    private ParityApplication ApplyParitySaveSystem(string output, StreamWriter steps, StreamWriter commands, StreamWriter audit)
    {
        if (!EraGenre(GameGenre.RPG) || !EraPlatform(Platform.PC) ||
            !GameInitialUnlocks.IsThemeUnlocked(GameTheme.Fantasy, WorldTechnology)) return null;

        GameProject SignProject() => _devMgr.CreateProject(true, "Parity save-system RPG", GameGenre.RPG,
            GameTheme.Fantasy, Platform.PC, 3, MarketingStrategy.LowKey, 0, scale: 0.1f);

        // Both branches use the signed production-project command on the same career month.
        ReloadParityLicenseSlot(output, "before-purchase.json", steps);
        RequireParityLicense(!_techMgr.IsResearched("save_system"), "The control already has the save-system rights.");
        var control = SignProject();
        ReloadParityLicenseSlot(output, "after-purchase.json", steps);
        RequireParityLicense(_techMgr.IsResearched("save_system"), "The licensed branch lost the save-system rights.");
        if (control == null) return null;
        var project = SignProject();
        ParityEvidence.Append(commands, new { command = "GameDevManager.CreateProject", month = GameMonth,
            technology = "save_system", accepted = project != null, productId = project?.DesktopId });
        if (project == null) return null;
        ParityEvidence.Append(audit, new { stage = "studio-project-application", month = GameMonth, project.DesktopId,
            baselineGraphics = control.GraphicsScore, licensedGraphics = project.GraphicsScore, signingCost = project.DevelopmentCost });
        RequireParityLicense(project.Genre == control.Genre && project.Theme == control.Theme &&
            project.Platform == control.Platform && project.DevelopmentCost == control.DevelopmentCost &&
            project.GraphicsScore == control.GraphicsScore + 20 && _devMgr.Projects.Contains(project),
            "The licensed save-system rights must remove the RPG engine compatibility penalty on the signed project.");
        return new("studio_project", project.DesktopId, GameMonth, Graphics: project.GraphicsScore);
    }

    private ParityApplication ApplyParityLicense(string tech, StreamWriter commands, StreamWriter audit)
    {
        bool hardwarePage = EraShowsApp("hardware"), consoleGenre = EraGenre(GameGenre.SAN), consolePlatform = EraPlatform(Platform.Console);
        bool enginePage = EraShowsApp("engine");
        ParityEvidence.Append(audit, new { stage = "application-prerequisites", month = GameMonth,
            hardwarePage, consoleGenre, consolePlatform, enginePage, playerCanUse = _techMgr.IsResearched(tech) });
        if (tech == "hardware_design" && hardwarePage && consoleGenre && consolePlatform) {
            var menu = new DevMenu(this);
            try {
                menu.Show();
                var panel = _openPanels.Peek();
                var previousIds = _devMgr.Projects.Select(p => p.DesktopId).ToHashSet();
                var console = ParityButtons(panel).SingleOrDefault(b => b.AccessibilityName == Loc.Tr("devmenu.console_btn"));
                if (console != null) {
                    console.EmitSignal(BaseButton.SignalName.Pressed);
                    var start = ParityButtons(panel).SingleOrDefault(b => b.Text == Loc.Tr("devmenu.console_start"));
                    if (start != null) {
                        start.EmitSignal(BaseButton.SignalName.Pressed);
                        var project = _devMgr.Projects.SingleOrDefault(p => !previousIds.Contains(p.DesktopId) && p.PostRelease == PostReleaseType.ConsoleHardware);
                        ParityEvidence.Append(commands, new { command = "DevMenu.StartConsole", month = GameMonth,
                            accepted = project != null, productId = project?.DesktopId, projectName = project?.Name });
                        if (project != null) return new("console_project", project.DesktopId, GameMonth);
                    }
                }
                ParityEvidence.Append(audit, new { stage = "console-application-unavailable", month = GameMonth });
            } finally { menu.Close(); }
        }
        if (!enginePage) return null;
        return ApplyParityLicenseToEngine(tech, commands, audit);
    }

    private ParityApplication ApplyParityLicenseToEngine(string tech, StreamWriter commands, StreamWriter audit)
    {
        // Limit this selector to an unambiguous single engine. All selection and work are done by DevMenu and the production clock.
        if (Engines.Count != 1 || Engines[0].IsDeveloping || Engines[0].AppliedTechs.Contains(tech) || !_teamMgr.Teams.Any(CanAssignEngineTeam)) {
            ParityEvidence.Append(audit, new { stage = "engine-upgrade-unavailable", engines = Engines.Count,
                idleCrew = _teamMgr.Teams.Any(CanAssignEngineTeam) });
            return null;
        }
        var engine = Engines[0];
        var menu = new DevMenu(this);
        try {
            menu.ShowEnginePage();
            var panel = _openPanels.Peek();
            var upgrade = ParityButtons(panel).SingleOrDefault(b => b.Text == Loc.Tr("devmenu.upgrade_btn"));
            if (upgrade == null) return null;
            upgrade.EmitSignal(BaseButton.SignalName.Pressed);
            string technologyName = TechTreeData.AllTech[tech].Name;
            var add = ParityButtons(panel).SingleOrDefault(b => b.Text == Loc.Tr("devmenu.add") &&
                b.GetParent().GetChildren().OfType<Label>().Any(label => label.Text.Contains(technologyName, StringComparison.Ordinal)));
            if (add == null) return null;
            add.EmitSignal(BaseButton.SignalName.Pressed);
            var start = ParityButtons(panel).SingleOrDefault(b => b.Text == Loc.Tr("devmenu.start_upgrade"));
            if (start == null) return null;
            start.EmitSignal(BaseButton.SignalName.Pressed);
        } finally { menu.Close(); }
        bool started = engine.IsDeveloping && engine.PendingUpgradeTechs.Contains(tech);
        ParityEvidence.Append(commands, new { command = "DevMenu.StartEngineUpgrade", month = GameMonth, engine.Name,
            technology = tech, accepted = started });
        if (!started) return null;
        int originalGeneration = engine.Generation;
        for (int i = 0; i < ParityEngineMonths && engine.IsDeveloping; i++) {
            bool closed = StepIndustryMonth();
            ParityEvidence.Append(audit, new { stage = "engine-upgrade-month", month = GameMonth, closed, engine.Name,
                engine.Generation, engine.IsDeveloping, engine.DevMonthsRemaining, applied = engine.AppliedTechs.ToArray() });
            if (!closed) return null;
        }
        return !engine.IsDeveloping && engine.Generation == originalGeneration + 1 && engine.AppliedTechs.Contains(tech)
            ? new("engine_upgrade", engine.Name, GameMonth, engine.Generation) : null;
    }

    private static IEnumerable<Button> ParityButtons(Node parent)
    {
        foreach (var child in parent.GetChildren()) {
            if (child.IsQueuedForDeletion() || child is CanvasItem { Visible: false }) continue;
            if (child is Button { Disabled: false } button) yield return button;
            foreach (var nested in ParityButtons(child)) yield return nested;
        }
    }
}
#endif
