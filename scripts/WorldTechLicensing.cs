using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// A paid, permanent right to use one implementation. It carries no right to sublicense it.
public sealed record WorldTechPaidLicense(string TechId, string Buyer, string Seller, int Month, float Paid,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TermMonths = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Exclusive = false) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized() => ValidateFields();

    internal void ValidateFields()
    {
        if (string.IsNullOrWhiteSpace(TechId) || string.IsNullOrWhiteSpace(Buyer) || string.IsNullOrWhiteSpace(Seller) ||
            Buyer == Seller || Month < 0 || (TermMonths.HasValue && (TermMonths <= 0 || TermMonths > int.MaxValue - Month)) ||
            Exclusive && !TermMonths.HasValue || !(Paid > 0 && float.IsFinite(Paid))) throw new JsonException("Invalid paid technology license");
    }
}

public sealed record WorldTechPoachingCredit(string TechId, string Buyer, string Seller, int Month, int EmployeeId, double Fraction);

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<WorldTechPoachingCredit> PoachingResearchCredits { get; set; }

    private List<WorldTechPaidLicense> technologyLicenses = new();
    public List<WorldTechPaidLicense> TechnologyLicenses {
        get => technologyLicenses;
        set {
            if (value == null || value.Any(c => c == null) || value.DistinctBy(c => (c.Buyer, c.TechId, c.Month)).Count() != value.Count)
                throw new JsonException("Invalid technology license register");
            technologyLicenses = value;
        }
    }
}

public partial class GameManager
{
    private const string TechnologyLicenseSource = "technology_license";
    private const string PaidTechnologyLicensePrefix = "license/";

    private sealed record TechnologyTradeRules(float BaseLicenseFee, float FeePerResearchManMonth,
        float PoachedResearchFraction, Dictionary<EmpireKind, string[]> SpecialistDomains,
        double DevelopmentCostFloorShare, double ExclusivePremium, double SellerLiquidityDiscount, int[] NegotiatedTermMonths); // Accept the legacy licensing JSON field.

    private static readonly Lazy<TechnologyTradeRules> TechnologyTrade = new(() => {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
        options.Converters.Add(new JsonStringEnumConverter<EmpireKind>());
        var rules = JsonSerializer.Deserialize<TechnologyTradeRules>(Godot.FileAccess.GetFileAsString("res://scripts/world_tech/licensing.json"), options);
        if (rules == null || !(rules.BaseLicenseFee > 0 && float.IsFinite(rules.BaseLicenseFee)) ||
            !(rules.FeePerResearchManMonth >= 0 && float.IsFinite(rules.FeePerResearchManMonth)) ||
            rules.DevelopmentCostFloorShare is <= 0 or > 1 || rules.ExclusivePremium <= 1 ||
            rules.SellerLiquidityDiscount is < 0 or >= 1 || rules.NegotiatedTermMonths is not { Length: > 0 } ||
            rules.NegotiatedTermMonths.Any(months => months <= 0) ||
            rules.SpecialistDomains == null ||
            rules.SpecialistDomains.Values.Any(domains => domains == null || domains.Length == 0 || domains.Any(string.IsNullOrWhiteSpace)))
            throw new JsonException("Invalid technology trade rules");
        return rules;
    });

    public sealed record RivalTechnologyQuote(string Seller, string TechId, int Month, float Price, string Buyer = PlayerTechCompany);

    private bool HoldsAssignableTechnologyUse(WorldTechEvidence row) => row.Kind == WorldTechEvidenceKind.Acquisition &&
        (row.Source == "acquisition_use" || row.Source == TechnologyLicenseSource &&
            Industry.TechnologyLicenses.Exists(c => c.TechId == row.TechId && c.Buyer == row.CompanyId &&
                !c.TermMonths.HasValue && LicenseReceiptId(c) == row.EvidenceId));

    private IEnumerable<string> LicensableTechnology(string seller, string buyer)
    {
        if (WorldTechnology.UsableTechIds(seller).Count == 0) return Array.Empty<string>();
        var evidence = WorldTechnology.ToSave().Evidence;
        var usable = evidence.Where(r => r.CompanyId == buyer && (WorldTechOpenSource.HasTitle(r) ||
            HoldsAssignableTechnologyUse(r) || r.Source == WorldTechOpenSource.Adoption)).Select(r => r.TechId).ToHashSet(StringComparer.Ordinal);
        usable.UnionWith(evidence.Where(r => r.CompanyId == buyer && r.Source == "cross_license" && r.Month <= GameMonth &&
            r.LicenseEndMonth > GameMonth).Select(r => r.TechId));
        usable.UnionWith(Industry.TechnologyLicenses.Where(c => c.Buyer == buyer && LicenseInForce(c, GameMonth)).Select(c => c.TechId));
        return evidence.Where(r => r.CompanyId == seller && !(r.Month > GameMonth) && WorldTechOpenSource.HasTitle(r) &&
                F22RetainsCourtTechnologyTitle(seller, r.TechId) && WorldTechnology.IsAvailable(r.TechId) && !usable.Contains(r.TechId))
            .Select(r => r.TechId).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal);
    }

    private bool CanOfferRivalTechnology(AIStudio studio) => HasIndustryCampaign && studio is { IsOperating: true, IsAcquired: false } &&
        !ControlsCorporateStudio(studio) && !CourtFrozen(studio.Name) && PopulationCompany(studio.Name)?.InRestructuring != true &&
        !(FindRivalFirm(studio.Name)?.Parent is { Length: > 0 });

    private float RivalTechnologyPrice(string id)
    {
        var rules = TechnologyTrade.Value;
        int work = TechTreeData.AllTech.TryGetValue(id, out var tech) ? Math.Max(0, tech.RequiredManMonths) : 0;
        return (float)Math.Ceiling(rules.BaseLicenseFee + (double)rules.FeePerResearchManMonth * work);
    }

    private static string TechParty(AIStudio studio) => studio == null ? PlayerTechCompany : RivalTechCompany(studio.Name);

    private bool CanQuoteTechnology(AIStudio seller, AIStudio buyer) => HasIndustryCampaign && seller != buyer &&
        (seller == null || CanOfferRivalTechnology(seller)) && (buyer == null || CanOfferRivalTechnology(buyer));

    private IEnumerable<RivalTechnologyQuote> TechnologyQuotes(AIStudio seller, AIStudio buyer)
    {
        if (!CanQuoteTechnology(seller, buyer)) yield break;
        string from = TechParty(seller), to = TechParty(buyer);
        foreach (string id in LicensableTechnology(from, to)) {
            if (!TechnologyLicenseSlot(from, to, id, false)) continue;
            if (seller == null && Industry.TechnologyListings?.Contains(id) != true) continue;
            double minimum = FixF16Rules.PermanentLicensePrice(RivalTechnologyPrice(id), MinimumTechnologyPrice(id, from, false),
                TechnologyTrade.Value.NegotiatedTermMonths[0], TechnologyTrade.Value.NegotiatedTermMonths.Max());
            float price = (float)minimum;
            if (price < minimum) price = MathF.BitIncrement(price);
            if (float.IsFinite(price)) yield return new(from, id, GameMonth, price, to);
        }
    }

    internal IEnumerable<RivalTechnologyQuote> RivalTechnologyQuotes(AIStudio studio) => TechnologyQuotes(studio, null);

    private bool CanPayTechnologyQuote(AIStudio buyer, AIStudio seller, float price)
    {
        double available = buyer == null ? _res.Money - StudioDue : Math.Min(CompetitorInvestmentCash(buyer),
            buyer.Money - PopRules.ReservePerWorker * (double)buyer.EmployeeCount);
        return price > 0 && available >= price &&
            FrontierPatentPayment(buyer?.Money ?? _res.Money, seller?.Money ?? _res.Money, price) == price;
    }

    // Desk purchases own their undo. Orders inside the kernel share the enclosing month's journal.
    private bool SettleTechnologyQuote(RivalTechnologyQuote quote, AIStudio seller, AIStudio buyer)
    {
        if (!TechnologyQuotes(seller, buyer).Contains(quote) || !CanPayTechnologyQuote(buyer, seller, quote.Price)) return false;
        return SettleTechnologyLicense(new(quote.TechId, quote.Buyer, quote.Seller, GameMonth, quote.Price), seller, buyer);
    }

    private bool SettleTechnologyLicense(WorldTechPaidLicense contract, AIStudio seller, AIStudio buyer)
    {
        string receipt = LicenseReceiptId(contract);
        if (buyer == null) {
            if (!_res.SpendMoney(contract.Paid, "engine_license", seller.Name, null)) return false;
        } else {
            buyer.PostCash(-contract.Paid, StudioCashKind.Royalty, receipt);
            buyer.QuarterLicenseExpense += contract.Paid;
        }
        if (seller == null) _res.EarnMoney(contract.Paid, "engine_license", buyer.Name);
        else ReceiveStudioRevenue(seller, contract.Paid, StudioCashKind.Royalty, receipt);
        RecordPaidTechnologyLicense(contract);
        return true;
    }

    private bool settlingTechnologyPurchase;

    internal bool BuyRivalTechnology(RivalTechnologyQuote quote)
    {
        if (settlingTechnologyPurchase || KernelPhase.HasValue || _gameOver || quote == null || quote.Month != GameMonth ||
            quote.Buyer != PlayerTechCompany || !HasIndustryCampaign ||
            _competitor?.OperatingStudios.FirstOrDefault(s => TechParty(s) == quote.Seller) is not {} seller) return false;
        var undo = IndustryKernelMonthUndo.Begin(this);
        settlingTechnologyPurchase = true;
        try { return SettleTechnologyQuote(quote, seller, null); }
        catch { undo.Restore(); throw; }
        finally { settlingTechnologyPurchase = false; undo.Release(); }
    }

    private static string LicenseReceiptId(WorldTechPaidLicense contract) => FormattableString.Invariant(
        $"{PaidTechnologyLicensePrefix}{Uri.EscapeDataString(contract.Seller)}/{Uri.EscapeDataString(contract.Buyer)}/{contract.Month}/{Uri.EscapeDataString(contract.TechId)}");

    private static WorldTechEvidence PaidTechnologyLicenseEvidence(WorldTechPaidLicense contract) =>
        new(contract.TechId, contract.Buyer, WorldTechEvidenceKind.Acquisition, TechnologyLicenseSource,
            contract.Month, LicenseReceiptId(contract), contract.Seller, LicenseEndMonth: contract.TermMonths is int term ? contract.Month + term : null);

    internal static void ValidateWorldTechPaidLicenses(IndustryCampaignData data, WorldTechState state, int month)
    {
        state.CurrentLicenseMonth = month;
        if (state.ToSave().WithdrawnPublications?.Values.Any(withdrawn => withdrawn > month) == true)
            throw new JsonException("Open-source withdrawal is from a future month.");
        ValidateTechnologyOrders(data, month);
        var contracts = data.TechnologyLicenses ?? throw new JsonException("Missing paid technology license register");
        // Engine licensing shares the source. The paid receipt prefix also catches a changed source.
        var acquisitions = state.ToSave().Evidence.Where(row => !B07ValidateEngineReceipt(row, month) &&
                (row.EvidenceId.StartsWith(PaidTechnologyLicensePrefix, StringComparison.Ordinal) ||
                 row.Source == TechnologyLicenseSource && !row.EvidenceId.StartsWith("engine_license/", StringComparison.Ordinal)))
            .ToDictionary(row => (row.TechId, row.EvidenceId));
        var seen = new List<WorldTechPaidLicense>();
        foreach (var contract in contracts.OrderBy(c => c?.Month ?? -1)) {
            if (contract == null) throw new JsonException("Invalid paid technology license");
            contract.ValidateFields();
            if (contract.Month > month || seen.Any(prior => LicenseInForce(prior, contract.Month) && prior.TechId == contract.TechId &&
                (prior.Buyer == contract.Buyer || prior.Seller == contract.Seller && (prior.Exclusive || contract.Exclusive))))
                throw new JsonException("Future or conflicting paid technology license");
            seen.Add(contract);
            var expected = PaidTechnologyLicenseEvidence(contract);
            if (!acquisitions.Remove((expected.TechId, expected.EvidenceId), out var actual) || actual != expected)
                throw new JsonException("Paid technology license differs from its acquisition receipt");
        }
        if (acquisitions.Count != 0) throw new JsonException("Technology license acquisition without a paid contract");
    }

    private void RecordPaidTechnologyLicense(WorldTechPaidLicense contract)
    {
        if (!WorldTechnology.Record(PaidTechnologyLicenseEvidence(contract))) throw new InvalidOperationException("Technology license already settled");
        Industry.TechnologyLicenses.Add(contract);
    }

    // The signed specialist order may include one specific implementation in its department's field.
    // Older orders sell general SDK know-how and keep their original consideration and delivery.
    private IEnumerable<RivalTechnologyQuote> SpecialistTechnologyQuotes(AIStudio seller, AIStudio buyer, EmpireKind department)
    {
        if (!TechnologyTrade.Value.SpecialistDomains.TryGetValue(department, out var domains)) yield break;
        foreach (var quote in TechnologyQuotes(seller, buyer))
            if (WorldTechCatalog.BuiltIn.Find(quote.TechId) is {} definition && domains.Contains(definition.Domain, StringComparer.Ordinal))
                yield return quote;
    }

    private bool CanDeliverSpecialistTechnology(string seller, string buyer, EmpireKind department, string id) =>
        id == null || TechnologyTrade.Value.SpecialistDomains.TryGetValue(department, out var domains) &&
        WorldTechCatalog.BuiltIn.Find(id) is {} definition && domains.Contains(definition.Domain, StringComparer.Ordinal) &&
        LicensableTechnology(RivalTechCompany(seller), RivalTechCompany(buyer)).Contains(id, StringComparer.Ordinal);

    private void RecordSpecialistTechnology(string seller, string buyer, string techId, float settledFee)
    {
        if (techId != null) RecordPaidTechnologyLicense(new(techId, RivalTechCompany(buyer), RivalTechCompany(seller), GameMonth, settledFee));
    }

    private const string PoachingEvidenceSource = "poaching";
    private const string PoachingEvidencePrefix = "poaching/v1/";
    private static string PoachingReceiptId(string seller, string buyer, int employeeId, int month) =>
        FormattableString.Invariant($"{PoachingEvidencePrefix}{Uri.EscapeDataString(seller)}/{Uri.EscapeDataString(buyer)}/{employeeId}/{month}");

    private static WorldTechEvidence PoachingEvidence(WorldTechPoachingCredit credit) => new(credit.TechId, credit.Buyer,
        WorldTechEvidenceKind.PartialProgress, PoachingEvidenceSource, credit.Month,
        PoachingReceiptId(credit.Seller, credit.Buyer, credit.EmployeeId, credit.Month), credit.Seller);

    internal static void ValidateWorldTechPoaching(IndustryCampaignData data, WorldTechState world, int month)
    {
        var credits = data.PoachingResearchCredits;
        var receipts = world.ToSave().Evidence.Where(r => r.EvidenceId.StartsWith(PoachingEvidencePrefix, StringComparison.Ordinal)).ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var credit in credits ?? Enumerable.Empty<WorldTechPoachingCredit>()) {
            if (credit == null || string.IsNullOrWhiteSpace(credit.TechId) || credit.Month < 0 || credit.Month > month ||
                credit.EmployeeId <= 1 || !(credit.Fraction is > 0 and < 1) ||
                !(credit.Buyer == PlayerTechCompany && RivalParty(credit.Seller) ||
                    credit.Seller == PlayerTechCompany && RivalParty(credit.Buyer) ||
                    RivalParty(credit.Seller) && RivalParty(credit.Buyer) && credit.Seller != credit.Buyer))
                throw new JsonException("Invalid poaching research credit");
            var expected = PoachingEvidence(credit);
            if (!ids.Add(expected.EvidenceId) || world.Receipt(expected.TechId, expected.EvidenceId) != expected)
                throw new JsonException("Poaching research differs from its receipt");
        }
        if (receipts.Length != ids.Count) throw new JsonException("Poaching receipt without research credit");

        static bool RivalParty(string company) => company is { Length: > 7 } && company.StartsWith("studio/", StringComparison.Ordinal);
    }

    internal double PoachingResearchProgress(string company, string techId) => Math.Min(.60,
        Industry.PoachingResearchCredits?.Where(c => c.Buyer == company && c.TechId == techId).Sum(c => c.Fraction) ?? 0);

    private static int PoachingTechnologyDepth(string id)
    {
        var prerequisites = WorldTechCatalog.PrerequisitesFor(id);
        return prerequisites is { Count: > 0 } ? 1 + prerequisites.Max(PoachingTechnologyDepth) : 0;
    }

    private void SettlePoachingResearch(string seller, string buyer, Employee employee, int? personId = null)
    {
        int idForReceipt = personId ?? employee.Id;
        if (idForReceipt <= 1) return;
        if (Industry.PoachingResearchCredits?.Any(c => c.Seller == seller && c.Buyer == buyer &&
                c.EmployeeId == idForReceipt && c.Month == GameMonth) == true) return;

        // A dated implementation is stronger evidence of the employee's frontier than an undated legacy holding.
        var evidence = WorldTechnology.ToSave().Evidence;
        var published = evidence.Where(r => WorldTechOpenSource.IsPublication(r) && r.Month <= GameMonth &&
            !WorldTechnology.IsPublicationWithdrawn(r)).Select(r => r.TechId).ToHashSet(StringComparer.Ordinal);
        var target = evidence.Where(r => r.CompanyId == seller && !(r.Month > GameMonth) && !published.Contains(r.TechId) &&
                (WorldTechOpenSource.HasTitle(r) || r.Source == "legacy_studio_technology") &&
                !WorldTechnology.CanUse(buyer, r.TechId) && WorldTechnology.IsAvailable(r.TechId) &&
                KnowsPoachingTechnology(employee, seller, r.TechId))
            .OrderByDescending(r => PoachingTechnologyDepth(r.TechId))
            .ThenByDescending(r => TechTreeData.AllTech.GetValueOrDefault(r.TechId).Level)
            .ThenByDescending(r => r.Month ?? -1)
            .ThenBy(r => r.TechId, StringComparer.Ordinal).FirstOrDefault();
        if (target == null) return;

        string id = target.TechId;
        var contributors = Industry.PoachingResearchCredits?.Where(c => c.Buyer == buyer && c.TechId == id).ToArray();
        if (contributors?.Any(c => c.EmployeeId == idForReceipt && c.Seller == seller) == true) return;
        double fraction = TalentHrRules.DiffusionIncrement(contributors?.Length ?? 0, PoachingResearchProgress(buyer, id));
        if (fraction <= 0) return;
        var credit = new WorldTechPoachingCredit(id, buyer, seller, GameMonth, idForReceipt, fraction);
        if (!WorldTechnology.Record(PoachingEvidence(credit))) return;
        (Industry.PoachingResearchCredits ??= new()).Add(credit);

        if (buyer != PlayerTechCompany) return;
        if (TechTreeData.AllTech.TryGetValue(id, out var tech)) {
            float prior = _techMgr.ResearchProgress.GetValueOrDefault(id);
            float progress = Math.Min(MathF.BitDecrement((float)tech.RequiredManMonths), (float)(prior + tech.RequiredManMonths * fraction));
            if (progress > prior) _techMgr.ResearchProgress[id] = progress;
        } else if (FrontierConfig.Routes.TryGetValue(id, out var route) && FrontierProject(route.Wall) is { Stage: IndustryFrontierStage.Pilot } project &&
            project.Route == id) {
            project.Proof = Math.Max(project.Proof, Math.Min(Math.BitDecrement(FrontierConfig.ProofTarget),
                project.Proof + FrontierConfig.ProofTarget * fraction));
        }
    }

    private double RivalPoachingResearchWork(AIStudio studio, IndustryCompetitorProject project)
    {
        string target = project.Move switch {
            "research" => project.SignedPilotRoute ?? BoardFor(CompetitorCompanyId(studio.Name))?.PilotRoute,
            "sdk" or "generation" => project.Target,
            _ => null
        };
        return string.IsNullOrEmpty(target) ? 0 : project.Budget * PoachingResearchProgress(TechParty(studio), target);
    }

    private double PlayerFrontierPoachingProof(string route) => FrontierConfig.ProofTarget * PoachingResearchProgress(PlayerTechCompany, route);

    private void CreditPoachedResearch(string former, Employee hire) =>
        SettlePoachingResearch(RivalTechCompany(former), PlayerTechCompany, hire);

    private void RecordDepartedResearcher(Employee employee, AIStudio buyer)
    {
        // Legacy policy settlements can still reach this entry point. A spinout has no poaching contract.
        if (HasIndustryCampaign && !_empMgr.Employees.Contains(employee) &&
            buyer.Payroll?.Contracts.Any(c => c.Source == "poached/" + employee.Id ||
                c.Source == "scientist/" + employee.Name) == true)
            SettlePoachingResearch(PlayerTechCompany, RivalTechCompany(buyer.Name), employee);
    }
}
