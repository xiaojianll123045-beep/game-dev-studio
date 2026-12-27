using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private sealed record F16DevelopmentRules(int ResearchTeam, int GraceMonths, int ProductTeam, int ProductManMonths,
        double JointProductLeadShare, double CommissionSponsorShare, int ExclusiveMonths, double ProductCashRisk,
        double AssignmentPriceShare = .25, double PortWorkShare = .33, double DerivativeLicenseShare = .20, int DerivativePlanningAge = 24);

    private static readonly Lazy<F16DevelopmentRules> F16Development = new(() => JsonSerializer.Deserialize<F16DevelopmentRules>(
        Godot.FileAccess.GetFileAsString("res://scripts/world_tech/fix_f16_development.json"), new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    private double CollaborationCapacity(string company) => company == PlayerTechCompany ?
        _empMgr.Employees.Sum(e => StudioResearchNet(e) * (1 - ResearchWorkerReserved(PortfolioWorker(e)))) +
        Empire.Divisions.Where(d => CollaborationDivision(d.Kind))
            .Sum(d => EstimateResearchWorker(PortfolioPool(PortfolioDivision(d.Kind))) * (1 - ResearchWorkerReserved(PortfolioPool(PortfolioDivision(d.Kind))))) :
        OpenSourceStudio(company) is {} studio ? Math.Max(0, Math.Min(studio.EmployeeCount, studio.OfficeSeats ?? studio.EmployeeCount) -
            _competitor.UpcomingReleases.Count(r => r.studio == studio) * F16Development.Value.ProductTeam) : 0;

    private static bool CollaborationDivision(EmpireKind kind) => kind is EmpireKind.Engine or EmpireKind.Hardware or
        EmpireKind.OS or EmpireKind.Compiler or EmpireKind.ArchitectureLab;

    private double PlayerCollaborationReservation(double alreadyReserved)
    {
        if (_empMgr == null || !HasIndustryCampaign) return alreadyReserved;
        double reserved = ReservedResearchCollaboration(PlayerTechCompany) + ReservedOriginalProductStaff(RivalPlayer);
        if (reserved <= 0) return alreadyReserved;
        double capacity = CollaborationCapacity(PlayerTechCompany);
        return alreadyReserved + (1 - alreadyReserved) * Math.Clamp(reserved / Math.Max(1, capacity), 0, 1);
    }

    private double JointResearchMonthlyWork(DirectedJointResearch project, string company)
    {
        double reserved = (Industry.DirectedResearch ?? []).Where(p => p.Closed == null && p.Signed < GameMonth &&
            (p.Lead == company || p.Partner == company)).TakeWhile(p => p.Receipt != project.Receipt).Count() * F16Development.Value.ResearchTeam;
        string name = company == PlayerTechCompany ? RivalPlayer : OpenSourceStudio(company)?.Name;
        return Math.Clamp(CollaborationCapacity(company) - reserved - ReservedOriginalProductStaff(name), 0, F16Development.Value.ResearchTeam);
    }

    private double ReservedResearchCollaboration(string company) => (Industry.DirectedResearch ?? [])
        .Count(p => p.Closed == null && (p.Lead == company || p.Partner == company)) * F16Development.Value.ResearchTeam;

    private bool CanReserveJointResearch(DirectedJointResearch quote) =>
        CollaborationCapacity(quote.Lead) - ReservedResearchCollaboration(quote.Lead) - ReservedOriginalProductStaff(quote.Lead == PlayerTechCompany ? RivalPlayer : OpenSourceStudio(quote.Lead)?.Name) >= F16Development.Value.ResearchTeam &&
        CollaborationCapacity(quote.Partner) - ReservedResearchCollaboration(quote.Partner) - ReservedOriginalProductStaff(OpenSourceStudio(quote.Partner)?.Name) >= F16Development.Value.ResearchTeam;

    internal (DirectedJointResearch Quote, string Reason) PreviewJointResearch(AIStudio partner, string tech)
    {
        if (!PortResearchPartners().Contains(partner) || !DirectedJointTargets(partner).Contains(tech))
            return (null, Loc.Tr("fix.f16.unavailable"));
        var quote = QuoteDirectedJointResearch(partner, tech);
        if (!CanReserveJointResearch(quote)) return (quote, Loc.Tr("fix.f16.no_capacity"));
        return (quote, AvailableDirectedJointResearch(partner, tech) != null
            ? null : Loc.Tr("fix.f16.insufficient_cash"));
    }

    private bool JointResearchPartnerAccepts(AIStudio partner, DirectedJointResearch quote, JointResearchProbe probe = null, string side = null, JointResearchQuarter quarter = null)
    {
        using var acceptance = probe?.Measure(side);
        long cashStart = probe?.Start() ?? 0;
        double investmentCash = quarter?.InvestmentCash(partner) ?? CompetitorInvestmentCash(partner);
        probe?.End("InvestmentCash", cashStart);
        probe?.InvestmentCash(partner, side, investmentCash);
        double cash = Math.Min(investmentCash, partner.Money - PopRules.ReservePerWorker * (double)partner.EmployeeCount);
        var dna = BoardFor(CompetitorCompanyId(partner.Name))?.Dna;
        if (!(quote.PartnerCost < (double)decimal.MaxValue && partner.Wallet.Available >= (decimal)quote.PartnerCost))
        {
            probe?.Outcome(side + "/wallet");
            return false;
        }
        if (!AcceptsJointResearch(cash, quote.PartnerCost, ResearchDecisions.Value.JointCashRiskShare * (.5 + (dna?[0] ?? .5)),
            ResearchStrategicFit(WorldTechCatalog.BuiltIn.Find(quote.Tech)?.Domain, dna, partner.Strategy)))
        {
            probe?.Outcome(side + "/cash-risk-fit");
            return false;
        }
        using var startup = probe?.Measure("Startup");
        bool allowed = EcoGameStartupAllowsSpend(partner, (decimal)quote.PartnerCost);
        if (!allowed) probe?.Outcome(side + "/startup");
        return allowed;
    }

    private void PlanAiJointResearch()
    {
        if (GameMonth % 3 != 0 || ModDecisionReadOnly) return;
        JointResearchProbe probe = null;
#if DEBUG
        if (GameMonth == 3 && Environment.GetEnvironmentVariable("ECO_JOINT_RESEARCH_M3_PROBE") == "1")
            probe = new JointResearchProbe(this);
#endif
        using var evidence = probe;
        long partnerStart = probe?.Start() ?? 0;
        var studios = PortResearchPartners().ToArray();
        probe?.End("PartnerPool", partnerStart);
#if DEBUG
        if (probe?.Reference == true || Environment.GetEnvironmentVariable("ECO_JOINT_RESEARCH_REFERENCE") == "1")
        {
            PlanAiJointResearch(studios, null, probe);
            return;
        }
#endif
        if (studios.Length < 2) return;
        bool reuseCapacityAndQuotes = true;
#if DEBUG
        reuseCapacityAndQuotes = Environment.GetEnvironmentVariable("ECO_JOINT_RESEARCH_CAPACITY_REFERENCE") != "1";
#endif
        long quarterStart = probe?.Start() ?? 0;
        var quarter = new JointResearchQuarter(this, reuseCapacityAndQuotes);
        probe?.End("QuarterSetup", quarterStart);
        if (probe == null && reuseCapacityAndQuotes)
        {
            PlanAvailableJointResearch(studios, quarter);
            return;
        }
        PlanAiJointResearch(studios, quarter, probe);
    }

    // Preserve partner order. Available staff can only decrease as this quarter signs contracts.
    private void PlanAvailableJointResearch(AIStudio[] studios, JointResearchQuarter quarter)
    {
        var eligible = new List<(AIStudio Studio, string Company, int Id)>();
        quarter.IndexStaff();
        foreach (var studio in studios)
        {
            string company = TechParty(studio);
            if (quarter.HasRoom(company)) eligible.Add((studio, company, Diplomacy.CompanyId(studio.Name)));
        }
        var spent = new bool[eligible.Count];
        var masks = new ulong[eligible.Count][];
        for (int i = 0; i < eligible.Count; i++) masks[i] = quarter.AvailableTargets(eligible[i].Company);
        var pool = DmExposureDecision.Pool;
        var picks = pool == null ? null : new int[512];
        int signed = 0;
        for (int i = 0; i < eligible.Count; ++i)
        {
            var sponsor = eligible[i];
            if (spent[i]) continue;
            int limit = pool == null ? eligible.Count : pool(Industry.Replay.DomainSeed($"joint-pool/{GameMonth}/{sponsor.Company}"),
                eligible.Count, i, ref picks[0], picks.Length);
            if (limit < 0) throw new InvalidOperationException("Invalid partner pool");
            for (int k = 0; k < limit; ++k)
            {
                int j = pool == null ? k : picks[k];
                if (i == j || spent[j]) continue;
                var partner = eligible[j];
                if (sponsor.Studio == partner.Studio) continue;
                string tech = quarter.SharedTarget(masks[i], masks[j]);
                if (tech == null || !quarter.Willing(sponsor.Studio, tech, true) || !quarter.Willing(partner.Studio, tech, false)) continue;
                if (Diplomacy.PairById(sponsor.Id, partner.Id)?.CaseUntil is not (null or 0)) continue;
                var quote = quarter.Quote(partner.Studio, tech) with { Sponsor = sponsor.Company };
                if (!quarter.CanReserve(quote) || !TrySignAiJointResearch(sponsor.Studio, partner.Studio, quote, null, quarter)) continue;
                quarter.Add(quote);
                signed++;
                masks[i] = quarter.AvailableTargets(sponsor.Company);
                masks[j] = quarter.AvailableTargets(partner.Company);
                spent[i] = !quarter.HasRoom(sponsor.Company);
                spent[j] = !quarter.HasRoom(partner.Company);
                break;
            }
        }
#if DEBUG
        if (SteamManager.QaIsolationActive) Godot.GD.Print($"JOINT POOL firms={eligible.Count} signed={signed} sampled={pool != null}");
#endif
    }

    private void PlanAiJointResearch(AIStudio[] studios, JointResearchQuarter quarter, JointResearchProbe probe)
    {
        foreach (var sponsor in studios) {
            string company = TechParty(sponsor);
            using var sponsorScope = probe?.Measure("Sponsor");
            probe?.Sponsor(company);
            long capacityStart = probe?.Start() ?? 0;
            double unreserved = quarter?.UnreservedCapacity(company) ??
                (CollaborationCapacity(company) - ReservedResearchCollaboration(company));
            probe?.End("SponsorCapacity", capacityStart);
            if (unreserved < F16Development.Value.ResearchTeam) { probe?.Outcome("sponsor-capacity"); continue; }
            foreach (var partner in studios) {
                if (sponsor == partner) continue;
                long diplomacyStart = probe?.Start() ?? 0;
                bool permitted = DipPair(sponsor.Name, partner.Name)?.CaseUntil is null or 0;
                probe?.End("Diplomacy", diplomacyStart);
                probe?.Pair(company, partner);
                if (!permitted) { probe?.Outcome("diplomacy"); continue; }
                long targetStart = probe?.Start() ?? 0;
#if DEBUG
                string tech = quarter == null ? DirectedJointTargets(partner, company).FirstOrDefault() :
                    quarter.FirstTarget(company, TechParty(partner));
#else
                string tech = quarter.FirstTarget(company, TechParty(partner));
#endif
                probe?.End("FirstTarget", targetStart);
                if (tech == null) { probe?.Outcome("no-target"); continue; }
                long quoteStart = probe?.Start() ?? 0;
                var quote = (quarter?.Quote(partner, tech) ?? QuoteDirectedJointResearch(partner, tech)) with { Sponsor = company };
                probe?.End("Quote", quoteStart);
                probe?.Quote(quote);
                long reserveStart = probe?.Start() ?? 0;
                bool canReserve = quarter?.CanReserve(quote) ?? CanReserveJointResearch(quote);
                probe?.End("PairCapacity", reserveStart);
                if (!canReserve) { probe?.Outcome("pair-capacity"); continue; }
                if (!TrySignAiJointResearch(sponsor, partner, quote, probe, quarter)) continue;
                quarter?.Add(quote);
                break;
            }
        }
    }

    private bool TrySignAiJointResearch(AIStudio sponsor, AIStudio partner, DirectedJointResearch quote, JointResearchProbe probe = null, JointResearchQuarter quarter = null)
    {
        if (!JointResearchPartnerAccepts(partner, quote, probe, "Partner", quarter) ||
            !JointResearchPartnerAccepts(sponsor, quote with { PartnerCost = quote.PlayerCost }, probe, "SponsorAcceptance", quarter)) return false;
        long postingStart = probe?.Start() ?? 0;
        var sponsorBefore = probe != null ? sponsor.Wallet : default;
        var partnerBefore = probe != null ? partner.Wallet : default;
        int sponsorVouchers = probe != null ? sponsor.CashCompany?.CashBook.Vouchers.Count ?? 0 : 0;
        int partnerVouchers = probe != null ? partner.CashCompany?.CashBook.Vouchers.Count ?? 0 : 0;
        sponsor.PostCash(-quote.PlayerCost, StudioCashKind.Expense, quote.Receipt);
        partner.PostCash(-quote.PartnerCost, StudioCashKind.Expense, quote.Receipt);
        quarter?.InvalidateCash(sponsor, partner);
        (Industry.DirectedResearch ??= []).Add(quote);
        probe?.End("Posting", postingStart);
        probe?.Signed(quote, sponsor, partner, sponsorBefore, partnerBefore, sponsorVouchers, partnerVouchers);
        return true;
    }

    // Disabled outside the opt-in M3 Debug probe. Trace work does not change planning inputs.
    private sealed class JointResearchProbe : IDisposable
    {
        private readonly GameManager game;
        private readonly System.Security.Cryptography.IncrementalHash hash =
            System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        private readonly Dictionary<string, (long Ticks, int Calls)> timings = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> outcomes = new(StringComparer.Ordinal);
        private readonly HashSet<AIStudio> signedStudios = new(ReferenceEqualityComparer.Instance);
        private readonly List<object> agreements = new();
        private readonly object before;
        private int pairs;
        private int previouslySignedPartners;
        private int previouslySignedPartnerCashChecks;
        private int rows;
        internal bool Reference { get; }

        internal JointResearchProbe(GameManager game)
        {
            this.game = game;
            Reference = Environment.GetEnvironmentVariable("ECO_JOINT_RESEARCH_M3_REFERENCE") == "1";
            before = Positions();
        }

        private object Positions() => game.ReplayStreams.Positions.OrderBy(row => row.Key, StringComparer.Ordinal).ToArray();
        internal long Start() => System.Diagnostics.Stopwatch.GetTimestamp();
        internal void End(string name, long start)
        {
            var (ticks, calls) = timings.GetValueOrDefault(name);
            timings[name] = (ticks + Start() - start, calls + 1);
        }

        internal Scope Measure(string name) => new(this, name, Start());
        internal sealed class Scope(JointResearchProbe probe, string name, long start) : IDisposable
        {
            public void Dispose() => probe.End(name, start);
        }

        private void Row(object row)
        {
            hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(row));
            hash.AppendData("\n"u8);
            rows++;
        }

        internal void Sponsor(string company) => Row(new { Sponsor = company });
        internal void Pair(string sponsor, AIStudio partner)
        {
            pairs++;
            bool previouslySigned = signedStudios.Contains(partner);
            if (previouslySigned) previouslySignedPartners++;
            Row(new { Sponsor = sponsor, Partner = TechParty(partner), PreviouslySigned = previouslySigned });
        }

        internal void Quote(DirectedJointResearch quote) => Row(new { Quote = quote });
        internal void InvestmentCash(AIStudio studio, string side, double cash)
        {
            bool previouslySigned = signedStudios.Contains(studio);
            if (previouslySigned && side == "Partner") previouslySignedPartnerCashChecks++;
            Row(new { CashSide = side, Company = TechParty(studio), PreviouslySigned = previouslySigned,
                CashBits = BitConverter.DoubleToInt64Bits(cash) });
        }
        internal void Outcome(string reason)
        {
            outcomes[reason] = outcomes.GetValueOrDefault(reason) + 1;
            Row(new { Outcome = reason });
        }

        internal void Signed(DirectedJointResearch quote, AIStudio sponsor, AIStudio partner, StudioWallet sponsorBefore,
            StudioWallet partnerBefore, int sponsorVouchers, int partnerVouchers)
        {
            signedStudios.Add(sponsor);
            signedStudios.Add(partner);
            Outcome("signed");
            agreements.Add(new { Quote = quote, quote.Receipt,
                Postings = new[] { Posting(sponsor, sponsorBefore, sponsorVouchers, -quote.PlayerCost),
                    Posting(partner, partnerBefore, partnerVouchers, -quote.PartnerCost) } });
        }

        private static object Posting(AIStudio studio, StudioWallet before, int start, double amount) => new
        {
            Company = TechParty(studio), Requested = amount, Before = before, After = studio.Wallet,
            Vouchers = studio.CashCompany?.CashBook.Vouchers.Skip(start).ToArray() ?? []
        };

        public void Dispose()
        {
            var digest = Convert.ToHexString(hash.GetHashAndReset());
            hash.Dispose();
            Godot.GD.Print("JOINT_RESEARCH_M3 " + JsonSerializer.Serialize(new {
                Month = game.GameMonth, Reference, Module = typeof(GameManager).Assembly.ManifestModule.ModuleVersionId,
                Digest = digest, Rows = rows, Pairs = pairs, PreviouslySignedPartners = previouslySignedPartners,
                PreviouslySignedPartnerCashChecks = previouslySignedPartnerCashChecks,
                Outcomes = outcomes, Agreements = agreements, Before = before, After = Positions(),
                Timings = timings.Select(row => new { Stage = row.Key, row.Value.Calls,
                    Ms = 1000d * row.Value.Ticks / System.Diagnostics.Stopwatch.Frequency }).ToArray() }));
        }
    }

    // Only cash and open agreements change during the ordered signing loop.
    private sealed class JointResearchQuarter
    {
        private readonly GameManager game;
        private readonly bool reuseCapacityAndQuotes;
        private readonly string[] targets;
        private readonly Dictionary<string, HashSet<string>> usable = new(StringComparer.Ordinal);
        private readonly HashSet<(string Company, string Tech)> open = new();
        private readonly Dictionary<string, int> reservations = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (double Capacity, double OriginalWork)> capacity = new(StringComparer.Ordinal);
        private readonly Dictionary<string, DirectedJointResearch> quotes = new(StringComparer.Ordinal);
        private readonly Dictionary<AIStudio, double> investmentCash = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<(AIStudio Studio, string Tech, bool Lead), bool> willingness = new();

        internal bool HasRoom(string company) => UnreservedCapacity(company) - Capacity(company).OriginalWork >= F16Development.Value.ResearchTeam;

        internal bool Willing(AIStudio studio, string tech, bool lead)
        {
            var key = (studio, tech, lead);
            if (willingness.TryGetValue(key, out bool answer)) return answer;
            var offer = Quote(studio, tech);
            if (lead) offer = offer with { PartnerCost = offer.PlayerCost };
            return willingness[key] = game.JointResearchPartnerAccepts(studio, offer, quarter: this);
        }

        // This planner changes operating budgets only when both parties pay for an agreement.
        internal double InvestmentCash(AIStudio studio)
        {
            if (!investmentCash.TryGetValue(studio, out double value))
                investmentCash.Add(studio, value = game.CompetitorInvestmentCash(studio));
            return value;
        }

        internal void InvalidateCash(AIStudio sponsor, AIStudio partner)
        {
            investmentCash.Remove(sponsor);
            investmentCash.Remove(partner);
            foreach (var tech in quotes.Keys)
            {
                willingness.Remove((sponsor, tech, true));
                willingness.Remove((sponsor, tech, false));
                willingness.Remove((partner, tech, true));
                willingness.Remove((partner, tech, false));
            }
        }

        internal JointResearchQuarter(GameManager game, bool reuseCapacityAndQuotes)
        {
            this.game = game;
            this.reuseCapacityAndQuotes = reuseCapacityAndQuotes;
            targets = WorldTechCatalog.BuiltIn.Definitions.Where(def => IsDirectedJointTarget(def) &&
                def.Prerequisites.All(game.WorldTechnology.IsAvailable)).Select(def => def.Id)
                .Order(StringComparer.Ordinal).ToArray();
            if (game.Industry.DirectedResearch is { } agreements)
                foreach (var agreement in agreements)
                    if (agreement.Closed == null) Add(agreement);
        }

        private HashSet<string> Usable(string company)
        {
            if (!usable.TryGetValue(company, out var technologies))
            {
                technologies = game.WorldTechnology.UsableTechIds(company).ToHashSet(StringComparer.Ordinal);
                usable.Add(company, technologies);
            }
            return technologies;
        }

        internal void IndexStaff()
        {
            var releases = game._competitor.UpcomingReleases.ToLookup(r => r.studio);
            foreach (var studio in game._competitor.OperatingStudios)
            {
                string key = TechParty(studio);
                if (capacity.ContainsKey(key)) continue;
                double available = Math.Max(0, Math.Min(studio.EmployeeCount, studio.OfficeSeats ?? studio.EmployeeCount) -
                    releases[studio].Count() * F16Development.Value.ProductTeam);
                capacity.Add(key, (available, game.ReservedOriginalProductStaff(studio.Name)));
            }
        }

        internal ulong[] AvailableTargets(string company)
        {
            var bits = new ulong[(targets.Length + 63) / 64];
            var known = Usable(company);
            for (int i = 0; i < targets.Length; ++i)
                if (!known.Contains(targets[i]) && !open.Contains((company, targets[i]))) bits[i >> 6] |= 1UL << (i & 63);
            return bits;
        }

        internal string SharedTarget(ulong[] a, ulong[] b)
        {
            for (int i = 0; i < a.Length; ++i)
                if ((a[i] & b[i]) != 0) return targets[i * 64 + System.Numerics.BitOperations.TrailingZeroCount(a[i] & b[i])];
            return null;
        }

        internal string FirstTarget(string sponsor, string partner)
        {
            var sponsorUsable = Usable(sponsor);
            var partnerUsable = Usable(partner);
            foreach (var tech in targets)
                if (!sponsorUsable.Contains(tech) && !partnerUsable.Contains(tech) &&
                    !open.Contains((sponsor, tech)) && !open.Contains((partner, tech))) return tech;
            return null;
        }

        internal void Add(DirectedJointResearch agreement)
        {
            open.Add((agreement.Lead, agreement.Tech));
            open.Add((agreement.Partner, agreement.Tech));
            if (!reuseCapacityAndQuotes) return;
            reservations[agreement.Lead] = reservations.GetValueOrDefault(agreement.Lead) + 1;
            if (agreement.Lead != agreement.Partner)
                reservations[agreement.Partner] = reservations.GetValueOrDefault(agreement.Partner) + 1;
        }

        private (double Capacity, double OriginalWork) Capacity(string company)
        {
            if (!capacity.TryGetValue(company, out var value))
            {
                string studioName = company == PlayerTechCompany ? RivalPlayer : game.OpenSourceStudio(company)?.Name;
                value = (game.CollaborationCapacity(company), game.ReservedOriginalProductStaff(studioName));
                capacity.Add(company, value);
            }
            return value;
        }

        internal double UnreservedCapacity(string company) => reuseCapacityAndQuotes
            ? Capacity(company).Capacity - reservations.GetValueOrDefault(company) * F16Development.Value.ResearchTeam
            : game.CollaborationCapacity(company) - game.ReservedResearchCollaboration(company);

        internal bool CanReserve(DirectedJointResearch quote) => reuseCapacityAndQuotes
            ? UnreservedCapacity(quote.Lead) - Capacity(quote.Lead).OriginalWork >= F16Development.Value.ResearchTeam &&
                UnreservedCapacity(quote.Partner) - Capacity(quote.Partner).OriginalWork >= F16Development.Value.ResearchTeam
            : game.CanReserveJointResearch(quote);

        internal DirectedJointResearch Quote(AIStudio partner, string tech)
        {
            if (!reuseCapacityAndQuotes) return game.QuoteDirectedJointResearch(partner, tech);
            if (!quotes.TryGetValue(tech, out var quote))
            {
                quote = game.QuoteDirectedJointResearch(partner, tech);
                quotes.Add(tech, quote);
            }
            return quote with { Partner = TechParty(partner) };
        }
    }
}
