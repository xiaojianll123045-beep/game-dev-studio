using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// Historical receipts are never passed to the AI, exchange, payroll or intelligence loops.
public sealed record CompetitorLegacyWork(string Id, string Title, int Month, int Sales, float Score,
    GameGenre Genre, GameTheme Theme, IndustryStudioDistribution Distribution, IndustryRivalCultureReceipt Culture)
{
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    internal bool OpenWorld { get; init; }
}
public sealed record CompetitorLegacyReceipt(int Id, string Name, int Month, int Region, JsonElement Register,
    CompetitorLegacyWork[] Works);
public sealed record CompetitorHistoricalCompany(int Id, string Name, int Month, string Region, IReadOnlyList<CompetitorLegacyWork> Works);
public sealed record CompetitorRegionalBalance(string Region, int MigratedStudios, int MigratedStaff, double Cash, double Debt, double SecurityReceipts);
public sealed class CompetitorRegionalLedger
{
    public int Studios { get; set; }
    public int Staff { get; set; }
    public double Cash { get; set; }
    public double Debt { get; set; }
    public double SecurityReceipts { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal CashRemainder { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal DebtRemainder { get; set; }

    internal void PostMigratedWallet(StudioWallet wallet)
    {
        if (wallet.Balance < 0 || wallet.Balance == 0 && wallet.Remainder < 0)
            (Debt, DebtRemainder) = AddWallet(Debt, DebtRemainder, -(double)wallet.Balance, -wallet.Remainder);
        else
            (Cash, CashRemainder) = AddWallet(Cash, CashRemainder, wallet.Balance, wallet.Remainder);
    }

    private static (double Balance, decimal Remainder) AddWallet(double balance, decimal remainder, double deposit, decimal tail)
    {
        // Match StudioWallet's decimal conversion. Keep precision beyond the regional double projection in the save.
        double projected = balance + deposit;
        if (projected >= (double)decimal.MaxValue / 2) return (projected, remainder + tail);
        decimal exact = (decimal)balance + (decimal)deposit + remainder + tail;
        projected = (double)exact;
        return (projected, exact - (decimal)projected);
    }
}
public sealed partial class IndustryCompetitorPopulation
{
    public bool ExchangeMigrated { get; set; }
    private int[] _openingFounders = [];
    internal bool HasSavedOpeningFounders { get; private set; }
    public int[] OpeningFounders
    {
        get => _openingFounders;
        set { _openingFounders = value; HasSavedOpeningFounders = true; }
    }
    public CompetitorRegionalLedger[] Sectors { get; set; } = EconomicRegionCatalog.ActiveIds.Select(_ => new CompetitorRegionalLedger()).ToArray();
    public Dictionary<string, CompetitorLegacyReceipt> LegacyHistory { get; set; } = new(StringComparer.Ordinal);
}
public partial class GameManager
{
    public IReadOnlyList<CompetitorHistoricalCompany> CompetitorPopulationHistory() => Population.LegacyHistory.Values
        .OrderBy(row => row.Id).Select(row => new CompetitorHistoricalCompany(row.Id, row.Name, row.Month, Population.Regions[row.Region].Region, Array.AsReadOnly((CompetitorLegacyWork[])row.Works.Clone()))).ToArray();

    public IReadOnlyList<CompetitorRegionalBalance> CompetitorPopulationRegionalBalances() => Population.Regions.Select((region, i) => {
        var book = Population.Sectors[i];
        return new CompetitorRegionalBalance(region.Region, book.Studios, book.Staff, book.Cash, book.Debt, book.SecurityReceipts);
    }).ToArray();

    private void ShowRegionalCompanyHistory(Godot.Container body)
    {
        var rows = CompetitorPopulationHistory();
        if (rows.Count == 0) return;
        var card = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(card, Loc.Tr("industry.competition.company_history"));
        var picker = new Godot.OptionButton { Name = "RegionalHistoryPicker", FitToLongestItem = false };
        foreach (var row in rows) picker.AddItem(row.Name);
        card.AddChild(picker);
        var text = WorkspaceUi.Text(""); card.AddChild(text);
        var campaign = Industry;
        Godot.Button sell = null;
        sell = WorkspaceUi.ActionButton(BusinessText("出售持有股份", "Sell held shares"), () =>
        {
            if (!ReferenceEquals(campaign, Industry)) return;
            string name = rows[picker.Selected].Name;
            if (Population.Securities.TryGetValue(name, out var s) && SellCompetitorRegionalShares(name, CompetitorRegionalPlayerShares(name), s.Quote)) Select(picker.Selected);
        });
        card.AddChild(sell);
        void Select(int i)
        {
            var row = rows[i];
            var region = Array.Find(EmpireRules.Value.Regions, r => r.Id == row.Region);
            int held = CompetitorRegionalPlayerShares(row.Name);
            sell.Visible = held > 0;
            sell.Disabled = !Population.Securities.TryGetValue(row.Name, out var security) || !security.Tradable;
            if (held > 0 && security != null) sell.Text = $"{BusinessText("出售全部持股", "Sell all shares")} · {held:N0} × ¥{security.Quote:N2}";
            text.Text = $"{BusinessText(region.Zh, region.En)} · {TargetDate(row.Month)}\n" +
                string.Join("\n", row.Works.Select(w => $"{w.Title} · {TargetDate(w.Month)} · {w.Sales:N0}"));
        }
        picker.ItemSelected += i => Select((int)i); Select(0);
    }

    private static void ValidateRegionalExchange(IndustryCompetitorPopulation p, int lastId, int month)
    {
        static bool Balance(double amount) => double.IsFinite(amount) && amount >= 0;
        if (p.Sectors?.Length != EconomicRegionCatalog.ActiveIds.Count || p.Sectors.Any(s => s == null || s.Studios < 0 || s.Staff < 0 || !Balance(s.Cash) ||
            !Balance(s.Debt) || !Balance(s.SecurityReceipts)) || p.OpeningFounders == null || p.LegacyHistory == null ||
            p.SignedTitles == null || p.SignedPorts == null || p.Subscriptions == null || p.Securities == null ||
            p.SecurityEarnings == null || p.SignedLegacyWorkIds == null) throw new JsonException("Invalid regional books");
        if (!p.ExchangeMigrated && (p.LegacyHistory.Count != 0 || p.Sectors.Any(s => s.Studios != 0 || s.CashRemainder != 0 || s.DebtRemainder != 0)))
            throw new JsonException("Uncommitted regional transfer");
        var ids = new HashSet<int>();
        foreach (var (name, receipt) in p.LegacyHistory)
        {
            if (receipt == null || receipt.Name != name || receipt.Id <= 0 || receipt.Id > lastId || !ids.Add(receipt.Id) ||
                receipt.Month < 0 || receipt.Month > month || receipt.Region < 0 || receipt.Region >= p.Sectors.Length || receipt.Works == null ||
                receipt.Register.ValueKind != JsonValueKind.Object || receipt.Register.GetProperty("name").GetString() != name ||
                receipt.Works.Any(w => w == null || string.IsNullOrEmpty(w.Id) || w.Title == null || w.Sales < 0 || w.Month > month))
                throw new JsonException("Invalid historic company receipt");
        }
        if (p.OpeningFounders.Length > RivalAssets.Length || p.OpeningFounders.Distinct().Count() != p.OpeningFounders.Length ||
            p.OpeningFounders.Any(id => id <= 0 || id > lastId) || p.Subscriptions.Any(s => s?.License is not { Model: EngineBizModel.Subscription } ||
                !p.LegacyHistory.ContainsKey(s.Studio) || !Balance(s.License.Fee) || s.License.EngineSlot < 0 || s.License.PaidThrough > month) ||
            p.SignedTitles.Any(t => t?.Order is not { } o || t.Due < 0 || !p.LegacyHistory.ContainsKey(o.Studio) || o.WorkSerial <= 0 || o.Title == null) ||
            p.SignedPorts.Any(o => o == null || !p.LegacyHistory.TryGetValue(o.Studio, out var r) || !r.Works.Any(w => w.Id == o.Work && w.Distribution is { Deferred: > 0, PortMonth: < 0 })) ||
            p.Securities.Any(kv => !p.LegacyHistory.ContainsKey(kv.Key) || kv.Value is not { } s || s.Outstanding <= 0 || s.Holders == null ||
                s.Holders.Any(h => h.Value < 0) || s.Holders.Sum(h => (long)h.Value) > s.Outstanding || !Balance(s.Quote) || s.Tradable && s.Quote <= 0) ||
            p.SecurityEarnings.Any(e => !p.Securities.ContainsKey(e.Key) || !double.IsFinite(e.Value)))
            throw new JsonException("Invalid regional contract or share register");
    }

    private static int? ExpandPopulationRegions(IndustryCompetitorPopulation population, int openingYear)
    {
        var oldRegions = population.Regions;
        var oldSectors = population.Sectors;
        if (oldSectors is not { Length: 4 or 5 } || oldRegions == null) return null;
        var legacyIds = EconomicRegionCatalog.LegacyIds.Take(oldSectors.Length).ToArray();
        if (oldRegions.Length != 0 && (oldRegions.Length is not (4 or 5) ||
            !oldRegions.Select(r => r?.Region).SequenceEqual(EconomicRegionCatalog.LegacyIds.Take(oldRegions.Length))))
            throw new JsonException("Invalid legacy population regions");
        if (population.LegacyHistory == null || oldSectors.Any(s => s == null || s.Studios < 0 || s.Staff < 0 ||
            !double.IsFinite(s.Cash) || s.Cash < 0 || !double.IsFinite(s.Debt) || s.Debt < 0 ||
            !double.IsFinite(s.SecurityReceipts) || s.SecurityReceipts < 0))
            throw new JsonException("Invalid legacy regional ledger");
        if (oldRegions.Any(r => !double.IsFinite(r.Developers) || r.Developers < 0))
            throw new JsonException("Invalid historical developer count");

        var activeIds = EconomicRegionCatalog.ActiveIds.ToArray();
        var emergingIds = EconomicRegionCatalog.EmergingIds;
        var weights = emergingIds.Select(id => EmpireRegionalEconomyData.PopulationShare(id, openingYear)).ToArray();
        double sum = weights.Sum();
        for (int i = 0; i < weights.Length; i++) weights[i] /= sum;
        int largest = Array.IndexOf(weights, weights.Max());
        double[] Split(double amount) {
            var portions = weights.Select(weight => amount * weight).ToArray();
            portions[largest] = amount - portions.Where((_, i) => i != largest).Sum();
            return portions;
        }
        decimal[] SplitRemainder(decimal amount) {
            var portions = weights.Select(weight => amount * (decimal)weight).ToArray();
            portions[largest] = amount - portions.Where((_, i) => i != largest).Sum();
            return portions;
        }
        int[] SplitCount(int amount) {
            var portions = weights.Select(weight => amount * weight).ToArray();
            var counts = portions.Select(portion => (int)Math.Floor(portion)).ToArray();
            foreach (int i in Enumerable.Range(0, counts.Length).OrderByDescending(i => portions[i] - counts[i]).Take(amount - counts.Sum()))
                counts[i]++;
            return counts;
        }

        var legacy = oldSectors[3];
        var studios = SplitCount(legacy.Studios);
        var staff = SplitCount(legacy.Staff);
        var cash = Split(legacy.Cash);
        var debt = Split(legacy.Debt);
        var receipts = Split(legacy.SecurityReceipts);
        var cashRemainders = SplitRemainder(legacy.CashRemainder);
        var debtRemainders = SplitRemainder(legacy.DebtRemainder);
        population.Sectors = activeIds.Select(id => {
            int old = Array.IndexOf(legacyIds, id);
            if (old >= 0) return oldSectors[old];
            int i = Array.IndexOf(activeIds, id) - 3;
            return EconomicRegionCatalog.IsEmerging(id) ? new CompetitorRegionalLedger {
                Studios = studios[i], Staff = staff[i], Cash = cash[i], Debt = debt[i], SecurityReceipts = receipts[i],
                CashRemainder = cashRemainders[i], DebtRemainder = debtRemainders[i]
            } : new CompetitorRegionalLedger();
        }).ToArray();

        if (oldRegions.Length > 0) {
            var developers = Split(oldRegions[3].Developers);
            population.Regions = activeIds.Select((id, index) => {
                var prior = Array.Find(oldRegions, row => row.Region == id);
                if (prior != null) return prior;
                if (EconomicRegionCatalog.IsEmerging(id)) return oldRegions[3] with { Region = id, Developers = developers[index - 3] };
                var template = EmpireRules.Value.Regions.First(r => r.Id == id);
                return new CompetitorRegionalPool(id, 0, 0, template.Piracy, template.Gray);
            }).ToArray();
        }

        foreach (var (name, receipt) in population.LegacyHistory.ToArray()) {
            if (receipt == null || receipt.Region < 0 || receipt.Region >= legacyIds.Length)
                throw new JsonException("Invalid legacy company region");
            string id = EconomicRegionCatalog.ResolveRegion(legacyIds[receipt.Region]);
            population.LegacyHistory[name] = receipt with { Region = Array.IndexOf(activeIds, id) };
        }
        return oldRegions.Length > 0 ? oldRegions.Length : oldSectors.Length;
    }

    private bool OpeningPopulationFounder(int id) => MarketRivals.Quarter < 0 && Population.OpeningFounders.Contains(id) &&
        !MarketRivals.Firms.Exists(f => CompetitorCompanyId(f.Name) == id);

    private AIStudio[] RestoreOpeningFounders()
    {
        var roster = _competitor.OperatingStudios.Where(s => !Population.Archive.Exists(c => c.Name == s.Name)).ToArray();
        if (Population.HasSavedOpeningFounders)
        {
            var byId = roster.ToDictionary(s => CompetitorCompanyId(s.Name));
            return Population.OpeningFounders.Select(id => byId.GetValueOrDefault(id)).ToArray();
        }
        if (MarketRivals.Firms.Count > 0) return [];

        // Slots predating OpeningFounders charged six months of the old 4,000/person operating cost.
        // Recover only the historical draw. A new career uses the actual office quote and current reserves.
        const double legacyMonthlyCost = 4_000, legacyMinimumReserve = 50_000, legacyReservePerEmployee = 8_000;
        const int legacyDeliveryMonths = 6;
        int seed = MarketRivals.Seed;
        return roster.Where(s => !ControlsCorporateStudio(s) && s.EmployeeCount > 0 &&
                s.Money - legacyDeliveryMonths * legacyMonthlyCost * s.EmployeeCount >=
                    Math.Max(legacyMinimumReserve, legacyReservePerEmployee * s.EmployeeCount))
            .OrderBy(s => s.IsListed).ThenBy(s => RivalDraw(seed, 0, s.Name, int.MaxValue)).Take(RivalAssets.Length).ToArray();
    }

    internal void MigratePopulationExchange(bool restoringSave)
    {
        if (!HasIndustryCampaign) return;
        var p = Population;
        if (restoringSave) MigrateBankruptRetirements();
        if (p.ExchangeMigrated) { EnsureCompetitorPopulation(); return; }

        RegisterIndustryCompanies();
        AIStudio[] founders = [];
        if (MarketRivals.Quarter < 0)
        {
            MarketRivals.Seed = OpeningRivalSeed();
            founders = restoringSave ? RestoreOpeningFounders() : OpeningRivalFounders();
            if (!restoringSave || !p.HasSavedOpeningFounders)
                p.OpeningFounders = founders.Select(s => CompetitorCompanyId(s.Name)).ToArray();
        }
        EnsureCompetitorPopulation(founders);
        for (int i = 0; i < founders.Length; i++)
        {
            if (founders[i] is not {} studio || MarketRivals.Firms.Exists(f => f.Name == studio.Name)) continue;
            if (PopulationCompany(studio.Name) is not {} company)
                AdmitPopulationCompany(p.OpeningFounders[i], studio.Name, studio.FoundedMonth, CompetitorTier.Full, RivalAssets[i]);
            else
            {
                company.Asset = RivalAssets[i];
                company.SoftwareOnly = false;
                if (company.Tier == CompetitorTier.Full) continue;
                company.Tier = CompetitorTier.Full;
                BindTierOne(company, studio, restoring: true);
                SchedulePopulationWork(company);
            }
        }
        // Capital-backed pre-release specialists must be considered at the exchange boundary,
        // even if registering a hardware founder has already initialized the population book.
        if (!restoringSave && GameMonth == 0 && OpeningSnapshot?.ServicesOnly != true)
        {
            int available = p.OpeningSpecialistTarget - p.Active.Count(c => c.Tier == CompetitorTier.Specialist);
            int lead = FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty).MinProductionMonths;
#if DEBUG
            bool traceFunding = System.Environment.GetEnvironmentVariable("GDT_QA_OPENING_FUNDING") == "1";
            int candidates = 0, controlled = 0, existing = 0, future = 0, unstaffed = 0, funded = 0;
#endif
            var applicants = _competitor.OperatingStudios.Where(s =>
            {
#if DEBUG
                if (traceFunding)
                {
                    candidates++;
                    if (ControlsCorporateStudio(s)) { controlled++; return false; }
                    if (PopulationCompany(s.Name) != null) { existing++; return false; }
                    if (s.FoundedMonth > GameMonth) { future++; return false; }
                    if (s.EmployeeCount <= 0) { unstaffed++; return false; }
                    if (!CanFundOpeningOffice(s, lead)) return false;
                    funded++;
                    return true;
                }
#endif
                return !ControlsCorporateStudio(s) && PopulationCompany(s.Name) == null &&
                    s.FoundedMonth <= GameMonth && s.EmployeeCount > 0 && CanFundOpeningOffice(s, lead);
            })
                .OrderBy(s => s.IsListed).ThenBy(s => CompetitorCompanyId(s.Name)).Take(available).ToArray();
            foreach (var studio in applicants)
                AdmitPopulationCompany(CompetitorCompanyId(studio.Name), studio.Name, studio.FoundedMonth, CompetitorTier.Specialist, "studio");
#if DEBUG
            if (traceFunding)
                Godot.GD.Print($"WORLD_START FUNDING year={CampaignStartYear} available={available} candidates={candidates} " +
                    $"controlled={controlled} existing={existing} future={future} unstaffed={unstaffed} " +
                    $"fundingFailed={candidates - controlled - existing - future - unstaffed - funded} canFund={funded} admitted={applicants.Length}");
#endif
        }
        var contracts = LegacyContractParties();
        var issuers = _competitor.Studios.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        bool Held(AIStudio s) => s.Shareholders.Any(h => h.Value > 0 && issuers.Contains(h.Key));
        var residual = _competitor.OperatingStudios.Where(s => PopulationCompany(s.Name) == null &&
            !p.Archive.Exists(a => a.Name == s.Name) && !p.Dormant.Exists(a => a.Name == s.Name)).ToArray();
        bool NeedsCompany(AIStudio s) => MarketRivals.Firms.Exists(f => f.Name == s.Name) || ControlsCorporateStudio(s) ||
            Empire.HostingOrders.Any(o => o.Tenant == s.Name && o.Until > GameMonth) || Empire.Cases.Any(c => c.Target == s.Name) || _victoryMgr.PendingTakeover == s.Name;
        // Preserve every still-operating legal entity. Already migrated ledgers returned above.
        var required = residual
            .OrderByDescending(NeedsCompany).ThenByDescending(s => s.PlayerShares > 0).ThenByDescending(s => contracts.Contains(s.Name)).ThenByDescending(Held)
            .ThenBy(s => CompetitorCompanyId(s.Name));
        foreach (var s in required)
        {
            var firm = MarketRivals.Firms.Find(f => f.Name == s.Name);
            // The "studio" asset is used by real hardware operators too. A missing row may not demote them.
            var tier = s.IsListed || firm != null ? CompetitorTier.Full : CompetitorTier.Specialist;
            var c = AdmitPopulationCompany(CompetitorCompanyId(s.Name), s.Name, s.FoundedMonth, tier, firm?.Asset ?? "studio");
            if (!c.OrganizationBound) { c.SoftwareOnly = firm == null; AttachPopulationDivisions(c); }
        }
        _competitor.EnsureScheduledWorkIds();
        var keep = p.Active.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var s in _competitor.Studios.ToArray())
        {
            if (keep.Contains(s.Name) || p.Archive.Exists(c => c.Name == s.Name)) continue;
            int id = CompetitorCompanyId(s.Name);
            string key = IndustryReplay.StudioKey(s.Name);
            string origin = restoringSave ? EconomicRegionCatalog.ResolveRegion(EconomicRegionCatalog.LegacyIds[
                RivalDraw(MarketRivals.Seed, 0, key, _opening == null ? 4 : EconomicRegionCatalog.LegacyIds.Count)]) :
                ResolveCompanyOffice(new() { Asset = "studio" }, MarketRivals.Seed, key, CampaignStartYear).Region;
            int region = Array.FindIndex(p.Regions, row => row.Region == origin);
            var works = s.Releases.Select(r => LegacyWork(s, r)).ToArray();
            p.LegacyHistory.Add(s.Name, new(id, s.Name, GameMonth, region, JsonSerializer.Deserialize<JsonElement>(SerializeStudio(s)), works));
            if (s.IsOperating)
            {
                RegisterRegionalRights(s, Held(s));
                var book = p.Sectors[region];
                book.Studios++; book.Staff += s.EmployeeCount; book.PostMigratedWallet(s.Wallet);
                var r = p.Regions[region]; p.Regions[region] = r with { Developers = r.Developers + 1 };
            }
            _competitor.Studios.Remove(s);
        }
        foreach (var queued in _competitor.UpcomingReleases)
            p.SignedLegacyWorkIds.Add(CompetitorAI.GetRivalWorkId(queued.studio, queued.game));
        _competitor.RestoreRegionalHoldings();
        p.ExchangeMigrated = true;
        _companyListNeedRebuild = true;
    }

    private void MigrateBankruptRetirements()
    {
        var bankruptStudios = _competitor.Studios.Where(studio => studio.MarketRecord.Bankrupt)
            .Select(studio => studio.Name).ToHashSet(StringComparer.Ordinal);
        var exits = MarketLifecycle.Exits;
        var recordedExits = exits.Pending.Concat(exits.Delivered).Where(row => row.Kind == MarketCompetitionExitKind.Bankruptcy)
            .Select(row => row.CompanyId).ToHashSet(StringComparer.Ordinal);
        for (int i = 0; i < Population.Archive.Count; i++) {
            var closure = Population.Archive[i];
            if (closure.Closed < 0 || AnnualCompanyClosure(Industry, closure)) continue;
            if (!closure.Bankrupt && closure.UnpaidDebt == 0 && !bankruptStudios.Contains(closure.Name) &&
                !recordedExits.Contains(closure.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)) &&
                Court.Companies.GetValueOrDefault(closure.Id)?.Stage != CompetitorCourtStage.Archived) continue;
            if (!closure.Bankrupt) Population.Archive[i] = closure with { Bankrupt = true };
            // Roster reconciliation recovers legacy works independently. Do not repeat any settlement here.
            RetireBankruptCompany(closure);
        }
    }

    private HashSet<string> LegacyContractParties()
    {
        var parties = MarketRivals.Firms.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var studiosById = _competitor.Studios.ToDictionary(s => CompetitorCompanyId(s.Name));
        void KeepCompany(int id)
        {
            if (studiosById.TryGetValue(id, out var studio)) parties.Add(studio.Name);
        }

        foreach (var s in _competitor.Studios)
            if (s.License != null || s.FundedByPlayer || _victoryMgr.IsRetained(s.Name) || s.Portfolio.Count > 0 ||
                s.Payroll?.Offices is { Count: > 0 } || s.SeniorPayrollDue > 0 || s.Releases.Any(r => r.Distribution != null))
                parties.Add(s.Name);
        parties.Add(_victoryMgr.PendingTakeover);
        foreach (var q in _competitor.UpcomingReleases) parties.Add(q.studio.Name);
        foreach (var c in _devMgr.PublishedProjects) parties.Add(c.StudioName);
        foreach (var o in Empire.HostingOrders.Where(o => o.Until > GameMonth)) parties.Add(o.Tenant);
        foreach (var c in Empire.Cases) parties.Add(c.Target);
        foreach (var (name, due) in Empire.CourtEscrowDue) if (due > 0) parties.Add(name);
        foreach (var c in Industry.Competitors.Leases.Where(c => c.Until >= GameMonth)) { parties.Add(c.Seller); parties.Add(c.Buyer); }
        foreach (var o in Industry.CompetitorChannelOrders) parties.Add(o.Company);
        foreach (var desk in Industry.Competitors.Firms.Concat(Industry.Competitors.PendingDecisions))
            if (desk.Project != null || desk.AwaitingSales is { Count: > 0 }) parties.Add(desk.Name);
        foreach (var actor in Industry.Diplomacy.Actors) if (actor != null) parties.Add(actor.Name);
        if (Empire.RescueDebt > 0) parties.Add(Industry.Diplomacy.RescueLender);
        foreach (var f in MarketRivals.Wafers.Where(f => f.Quarter >= RivalQuarter))
        {
            parties.Add(f.Lead); foreach (var name in f.Units.Keys) parties.Add(name);
        }

        // CourtName resolves only active companies. Look up the saved parties in the source roster first.
        foreach (var (id, account) in Court.Companies)
            if (account.BankPrincipal > 0 || account.TermLoan != null || account.Stage is CompetitorCourtStage.Divestment or CompetitorCourtStage.Court)
                KeepCompany(id);
        foreach (var lot in Court.Auctions.Where(lot => lot.Result == CompetitorLotResult.Open))
        {
            KeepCompany(lot.Seller);
            foreach (var id in lot.Bids.Keys) KeepCompany(id);
            if (lot.PendingBids is {} pending)
                foreach (var id in pending.Offers.Keys) KeepCompany(id);
        }
        foreach (var o in Industry.StudioActions) KeepCompany(o.CompanyId);
        foreach (var o in Industry.CompetitorChiefOrders) KeepCompany(o.CompanyId);
        foreach (var o in Industry.FactoryPlans) KeepCompany(o.CompanyId);
        foreach (var o in Population.PackagingOrders) KeepCompany(o.CompanyId);
        foreach (var o in Population.LicenseOrders) { KeepCompany(o.SellerId); KeepCompany(o.BuyerId); }
        foreach (var o in Population.VentureOrders) KeepCompany(o.InvestorId);
        if (Industry.ScientistOrder is {} scientist) KeepCompany(scientist.CompanyId);
        if (Industry.PoachingOrder is {} poaching) KeepCompany(poaching.CompanyId);
        if (Industry.SpinoutOrder is {} spinout) KeepCompany(spinout.InvestorId);
        if (Industry.RivalResourceOrders is {} resources)
        {
            foreach (var bid in resources.Equipment) KeepCompany(bid.CompanyId);
            foreach (var bid in resources.Wafers) parties.Add(bid.Company);
        }
        if (Industry.StudioSecuritiesOrders is {} securities)
        {
            foreach (var listing in securities.Listings) KeepCompany(listing.CompanyId);
            foreach (var filing in securities.Filings) KeepCompany(filing.CompanyId);
            foreach (var trade in securities.Trades) { KeepCompany(trade.InvestorId); KeepCompany(trade.IssuerId); }
        }
        if (Industry.TechnologyOrders is { Count: > 0 } technologyOrders)
        {
            var techParties = technologyOrders.SelectMany(o => new[] { o.Quote.Seller, o.Quote.Buyer }).ToHashSet(StringComparer.Ordinal);
            foreach (var studio in _competitor.Studios)
                if (techParties.Contains(RivalTechCompany(studio.Name))) parties.Add(studio.Name);
        }
        return parties;
    }

    // The issuer's register still identifies the original beneficial owner. Route only cash
    // actually paid by an issuer or share buyer into the successor's regional book.
    internal void CreditRegionalShareholder(string holder, double amount, bool dividend = false)
    {
        if (HasIndustryCampaign && amount > 0 && Population.LegacyHistory.TryGetValue(holder, out var receipt))
        {
            var book = Population.Sectors[receipt.Region];
            book.Cash += amount; book.SecurityReceipts += amount;
            if (dividend) AddRegionalEarnings(holder, amount);
        }
    }
}
