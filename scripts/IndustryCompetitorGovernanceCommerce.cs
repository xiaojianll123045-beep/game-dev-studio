using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// A dated authorization belongs to exactly one company and one trial incarnation.
public sealed record CompetitorChannelOrder(string Company, string Idea, int Signed, int TrialStart, string Tactic,
    double Budget, bool Listed) : IJsonOnDeserialized
{
    public void OnDeserialized()
    {
        if (string.IsNullOrEmpty(Company) || !IndustryCommerceConcept.All.Any(c => c.Id == Idea) || Signed < 0 ||
            TrialStart < -1 || TrialStart > Signed || !double.IsFinite(Budget) || Budget <= 0 ||
            (TrialStart < 0 ? Tactic != "" : Tactic is not ("discount" or "giveaway" or "exclusive")))
            throw new JsonException("Invalid signed commercial order");
    }
}

public partial class IndustryCampaignData
{
    public List<CompetitorChannelOrder> CompetitorChannelOrders { get; set; } = new();
}

public partial class GameManager
{
    [Flags]
    private enum ChannelDepartments { None = 0, Games = 1, Store = 2, Software = 4, Cloud = 8 }

    private readonly record struct ChannelIdea(IndustryCommerceConcept Idea, IndustryCommerceTrial Trial,
        ChannelDepartments Departments, bool Digital, string Tactic, int FollowerCost);
    private readonly record struct ChannelOffer(int IdeaIndex, string Idea, int TrialStart, string Tactic, double SwitchCost,
        double Cost, double Required, double Signal, double Buyers, bool BoardVote, bool Proven);
    private sealed record ChannelOwner(string Name, int Id, bool Listed, double Cap, double Wallet, double Pending, int Orders,
        double Retail, double Software, double Profit, IReadOnlyList<ChannelOffer> Offers);
    private sealed record ChannelClose(double PlayerShare, Dictionary<string,ChannelOwner> Owners);

    private static double Outstanding(IndustryCompetitorProject p) => p == null ? 0 : p.Budget - p.Spent + p.Bid;
    private static string FollowerTactic(int adopters) => (adopters % 3) switch { 0 => "discount", 1 => "exclusive", _ => "giveaway" };
    private static int FollowerMonths(string tactic) => tactic switch { "exclusive" => 4, "giveaway" => 3, "discount" => 1, _ => 0 };

    // On its own platform a publisher can serve the buyers of its exclusive. A later port does not restart that audience.
    // Player licensing and third-party storefront settlements continue to use their generic-copy market.
    private CommerceMarket CompetitorCommerceMarket(CommerceMarket generic)
    {
        int closed = GameMonth - 1;
        List<CommerceRivalGame> expanded = null;
        double added = 0;
        foreach (var studio in _competitor.OperatingStudios) {
            if (studio.IsAcquired || ControlsCorporateStudio(studio)) continue;
            foreach (var game in studio.Releases) {
                int age = closed - game.ReleaseMonth;
                if (age is < 0 or >= 12 || game.Distribution is not { ModelCopies: > 0, Model.ProductId: 0 } d || d.Model.Maker != studio.Name) continue;
                double own = d.ModelCopies * (12 - age) / 78d;
                added += own;
                (expanded ??= new List<CommerceRivalGame>(generic.Rivals)).Add(new(studio,game,own));
            }
        }
        return expanded == null ? generic : generic with { Rivals = expanded.ToArray(), MarketSize = Math.Max(5000,
            generic.Games.Sum(g => (double)g.Buyers) + generic.Rivals.Sum(r => r.Buyers) + added) };
    }

    private static ChannelDepartments ChannelDepartment(EmpireKind kind) => kind switch {
        EmpireKind.Games => ChannelDepartments.Games,
        EmpireKind.Store => ChannelDepartments.Store,
        EmpireKind.Software => ChannelDepartments.Software,
        EmpireKind.Cloud => ChannelDepartments.Cloud,
        _ => ChannelDepartments.None
    };

    private static ChannelDepartments ReadChannelDepartments(CompetitorLegalCompany company, IndustryRivalFirm firm,
        IndustryCompetitorGovernance board)
    {
        // Same department sources as PopulationChannelAllowed, using the firm's close index.
        // These four departments have no special embedded or divested-line cases.
        if (company == null || company.Id == 0)
            return ChannelDepartments.Games | ChannelDepartments.Store | ChannelDepartments.Software | ChannelDepartments.Cloud;
        if (board == null) return ChannelDepartments.None;
        var departments = ChannelDepartments.None;
        foreach (var division in company.Divisions) {
            var department = ChannelDepartment(division.Kind);
            if (department != ChannelDepartments.None && PermitsDepartment(board.Species, division.Kind)) departments |= department;
        }
        if (firm != null) {
            foreach (var holding in firm.EmpireHoldings) {
                var department = ChannelDepartment(holding.Kind);
                if (department != ChannelDepartments.None && (departments & department) == 0 && PermitsDepartment(board.Species, holding.Kind))
                    departments |= department;
            }
        }
        return departments;
    }

    private ChannelClose ReadCompetitorChannelClose()
    {
        var owners = new Dictionary<string,ChannelOwner>(StringComparer.Ordinal);
        var firms = _rivalDecisionFirms;
        if (KernelPhase != IndustryKernelPhase.Rivals) {
            var rivalFirms = MarketRivals.Firms;
            firms = new(rivalFirms.Count, StringComparer.Ordinal);
            foreach (var firm in rivalFirms) firms.Add(firm.Name, firm);
        }

        var concepts = IndustryCommerceConcept.All;
        var ideas = new ChannelIdea[concepts.Length];
        int open = 0, pioneers = 0, boardVotes = 0;
        for (int i = 0; i < concepts.Length; i++) {
            var idea = concepts[i];
            if (!CommerceWindow(idea)) continue;
            var trial = CommerceTrial(idea.Id);
            bool digital = Array.IndexOf(DigitalMarkets, idea.Id) >= 0;
            if (trial is { Failed: >= 0 } || digital && trial is { Proven: < 0 }) continue;
            var departments = idea.Id switch {
                "store" => ChannelDepartments.Store,
                "f2p" => ChannelDepartments.Games | ChannelDepartments.Store,
                "subscription" => ChannelDepartments.Software | ChannelDepartments.Cloud | ChannelDepartments.Games,
                _ => ChannelDepartments.Games | ChannelDepartments.Store | ChannelDepartments.Software
            };
            string tactic = trial == null ? "" : FollowerTactic(trial.Adopters.Count);
            ideas[i] = new(idea, trial, departments, digital, tactic, idea.Monthly * FollowerMonths(tactic));
            open |= 1 << i;
            if (trial == null) pioneers |= 1 << i;
            if (digital) boardVotes |= 1 << i;
        }

        int priorMonth = GameMonth - 1;
        bool rivalsPhase = KernelPhase == IndustryKernelPhase.Rivals;
        int closed = rivalsPhase ? GameMonth : priorMonth;
        int eligibleOutsideReview = open & ~boardVotes;
        if ((GameMonth + 1) % 3 != 0) eligibleOutsideReview &= pioneers;
        double lastShare = Distribution.LastShare;
        Dictionary<string,(int Mask, double Budget)> pending = null;
        foreach (var order in Industry.CompetitorChannelOrders) {
            if (order.Signed != priorMonth) continue;
            var trial = CommerceTrial(order.Idea);
            if (order.TrialStart < 0 ? trial != null : trial == null || trial.Started != order.TrialStart || trial.Adopters.ContainsKey(order.Company)) continue;
            // Orders for ideas outside the current planning window still reserve their budgets.
            pending ??= new(StringComparer.Ordinal);
            var held = pending.GetValueOrDefault(order.Company);
            for (int i = 0; i < concepts.Length; i++) {
                if (concepts[i].Id != order.Idea) continue;
                held.Mask |= 1 << i;
                break;
            }
            held.Budget += order.Budget;
            pending[order.Company] = held;
        }

        foreach (var s in _competitor.Studios) {
            var firm = firms.GetValueOrDefault(s.Name);
            if (firm is { Parent.Length: > 0 }) continue;
            CompetitorLegalCompany company;
            int id;
            if (rivalsPhase && _rivalDecisionStudios.TryGetValue(s.Name, out var roster) && ReferenceEquals(roster.Studio, s)) {
                if (!roster.Eligible || roster.Controlled || firm != null && roster.InCourt) continue;
                company = roster.Legal;
                id = roster.Id;
            } else {
                if (!s.IsOperating || s.IsAcquired || ControlsCorporateStudio(s)) continue;
                company = PopulationCompany(s.Name);
                if (KernelPhase != null && company != null && company.Founded >= GameMonth) continue;
                id = firm == null ? -1 : CompetitorCompanyId(s.Name);
                if (firm != null && HasIndustryCampaign && CourtFrozen(id)) continue;
            }
            bool governed = company != null || firm != null;
            if (!governed && open == 0) continue;

            var held = pending?.GetValueOrDefault(s.Name) ?? default;
            var board = company == null ? null : BoardFor(company.Id);
            bool reviewDue = board?.Scheduled(GameMonth) == true;
            int candidates = open & ~held.Mask;
            // Specialists have no hardware project to use an off-cycle channel quote.
            // Outside a review they can only sign non-digital offers on the channel's recruitment schedule.
            if (rivalsPhase && firm == null && governed && !reviewDue) candidates &= eligibleOutsideReview;
            int eligible = 0;
            if (candidates != 0) {
                bool neverPioneers = firm != null
                    ? (board?.Species ?? CompetitorSpeciesIdentity.FromLegacyProfile(firm.Type, firm.Asset)) == CompetitorSpecies.FAST_FOLLOWER_CLONER
                    : s.Strategy == AIStrategy.Copycat;
                if (neverPioneers) candidates &= ~pioneers;
                var departments = ReadChannelDepartments(company, firm, board);
                foreach (int i in new ChannelIndices(candidates)) {
                    var entry = ideas[i];
                    if (firm?.EntrantCommerce != null && entry.Digital) continue;
                    if ((entry.Departments & departments) == 0 || entry.Trial?.Pioneer == s.Name ||
                        entry.Trial?.Adopters.ContainsKey(s.Name) == true || firm?.Adopted.Contains(entry.Idea.Id) == true) continue;
                    eligible |= 1 << i;
                }
            }

            double buyers = eligible == 0 ? 0 : ReadCompetitorChannelAudience(s, closed);
            if (!governed && buyers == 0) continue;
            if (rivalsPhase && firm == null && eligible == 0 && company != null && !reviewDue) continue;
            int orders = firm?.LastOrders ?? 0;
            double retail = firm?.EntrantRetailGross ?? 0;
            double software = Math.Max(0, s.LastQuarterRevenue);
            List<ChannelOffer> offers = null;
            double? transitionCost = null;
            foreach (int i in new ChannelIndices(eligible)) {
                var entry = ideas[i];
                var idea = entry.Idea;
                var trial = entry.Trial;
                bool vote = governed && entry.Digital;
                // A hardware distributor can join a proved channel using its own sales base. Pioneering needs a shipped title.
                // A proved business can also be copied through a funded industry project without a recent game release.
                bool proven = trial is { Proven: >= 0 };
                if (buyers <= 0 && !(governed && proven && (firm != null || retail + software > 0))) continue;
                double setup = idea.Setup;
                if (entry.Digital) {
                    double positiveRetail = Math.Max(0, retail);
                    transitionCost ??= EmpireState.RetailCost(positiveRetail / Math.Max(1, positiveRetail + software), positiveRetail / 3);
                    setup += transitionCost.Value;
                }
                double cost = setup + entry.FollowerCost;
                double required = trial == null ? 3 * setup : Math.Max(cost, setup + (vote ? 3 : 4) * idea.Monthly);
                double signal = Math.Max(lastShare, trial?.Penetration ?? software / Math.Max(1, retail + software));
                (offers ??= new List<ChannelOffer>(System.Numerics.BitOperations.PopCount((uint)eligible))).Add(
                    new(i, idea.Id, trial?.Started ?? -1, entry.Tactic, setup, cost, required, Math.Clamp(signal, 0, 1), buyers, vote, proven));
            }
            bool listed = s.IsListed;
            // Only a board in its review slot uses the valuation. Standalone callers can establish a board after this read.
            double cap = listed && (reviewDue || KernelPhase == null) ? s.MarketCapAtQuote(ReadRivalDecisionQuote(s)) : 0;
            if (!rivalsPhase && firm == null) id = CompetitorCompanyId(s.Name);
            owners.Add(s.Name, new(s.Name, id, listed, cap,
                rivalsPhase && firm == null && offers == null ? 0 : CompetitorOperatingWallet(firm, s), held.Budget, orders, retail, software,
                s.LastQuarterProfit + (firm?.RetailMargin ?? 0), offers ?? (IReadOnlyList<ChannelOffer>)Array.Empty<ChannelOffer>()));
        }
        return new(IndustryRivalPlayerShare, owners);
    }

    private struct ChannelIndices(int mask)
    {
        private uint remaining = (uint)mask;
        public readonly ChannelIndices GetEnumerator() => this;
        public int Current { get; private set; }
        public bool MoveNext()
        {
            if (remaining == 0) return false;
            Current = System.Numerics.BitOperations.TrailingZeroCount(remaining);
            remaining &= remaining - 1;
            return true;
        }
    }

    private double ReadCompetitorChannelAudience(AIStudio studio, int closed)
    {
        double best = 0;
        foreach (var title in studio.Releases) {
            var distribution = title.Distribution;
            int ownAge = closed - title.ReleaseMonth;
            int genericAge = distribution is { PortMonth: >= 0 } ? closed - distribution.PortMonth : ownAge;
            bool recentGeneric = genericAge is >= 0 and < 12;
            bool recentOwn = ownAge is >= 0 and < 12;
            // An older release can still contribute if it received a recent generic port.
            if (!recentGeneric && !recentOwn) continue;
            double buyers = 0;
            if (recentGeneric) {
                int units = distribution?.Model == null ? title.Sales : distribution.GenericCopies;
                buyers = units * (12 - genericAge) / 78d;
            }
            if (recentOwn && distribution is { ModelCopies: > 0, Model.ProductId: 0 } && distribution.Model.Maker == studio.Name)
                buyers = Math.Max(buyers, distribution.ModelCopies * (12 - ownAge) / 78d);
            if (buyers <= 0) continue;
            best = Math.Max(best, buyers);
        }
        return best;
    }

    private void SignCompetitorChannels(ChannelClose close, Dictionary<string,IndustryCompetitorDesk> desks,
        Dictionary<int, IndustryCompetitorGovernance> reviews = null)
    {
        var concepts = IndustryCommerceConcept.All;
        List<(ChannelOwner Owner, ChannelOffer Offer, int Position)>[] candidates = null;
        int ownerCount = close.Owners.Count;
        Span<double> reserves = ownerCount <= 256 ? stackalloc double[ownerCount] : new double[ownerCount];
        int position = 0;
        bool recruitment = (GameMonth + 1) % 3 == 0;
        foreach (var owner in close.Owners.Values) {
            var offers = owner.Offers;
            if (offers.Count == 0) continue;
            var project = desks.GetValueOrDefault(owner.Name)?.Project;
            int slot = position++;
            reserves[slot] = owner.Pending + Outstanding(project);
            string approvedPivot = null;
            bool readReview = false;
            for (int i = 0; i < offers.Count; i++) {
                var offer = offers[i];
                if (offer.BoardVote) {
                    if (!readReview) {
                        var board = reviews == null ? BoardFor(owner.Id) : reviews.GetValueOrDefault(owner.Id);
                        if (board?.LastReview == GameMonth) approvedPivot = board.ApprovedPivot;
                        readReview = true;
                    }
                    if (approvedPivot != offer.Idea) continue;
                } else if (offer.Buyers <= 0 || offer.TrialStart >= 0 && !recruitment) continue;
                if (project is { Move: "copy" } && project.Target == offer.Idea ||
                    project is { Move: "launcher", Target: "store" } && offer.Idea == "store") continue;
                candidates ??= new List<(ChannelOwner, ChannelOffer, int)>[concepts.Length];
                (candidates[offer.IdeaIndex] ??= new()).Add((owner, offer, slot));
            }
        }
        if (candidates == null) {
            SignEntrantCommerce(desks);
            return;
        }
        // Preserve concept priority and recheck affordability after each winning reservation.
        for (int i = 0; i < candidates.Length; i++) {
            if (candidates[i] is not {} contenders) continue;
            ChannelOwner winner = null;
            ChannelOffer selected = default;
            int winningSlot = -1;
            foreach (var (owner, offer, slot) in contenders) {
                if (owner.Wallet - reserves[slot] < offer.Required) continue;
                if (winner != null && (offer.Buyers < selected.Buyers || offer.Buyers == selected.Buyers && owner.Id >= winner.Id)) continue;
                winner = owner;
                selected = offer;
                winningSlot = slot;
            }
            if (winner == null) continue;
            Industry.CompetitorChannelOrders.Add(new(winner.Name, selected.Idea, GameMonth, selected.TrialStart, selected.Tactic, selected.Cost, winner.Listed));
            reserves[winningSlot] += selected.Cost;
        }
        SignEntrantCommerce(desks);
    }

    private CompetitorChannelOrder FindCompetitorChannelOrder(string idea,int trialStart) =>
        Industry.CompetitorChannelOrders.Find(o => o.Idea == idea && o.TrialStart == trialStart && o.Signed == GameMonth - 1);

    private void ExecuteCommerceFollower(CompetitorChannelOrder order,IndustryCommerceTrial trial,AIStudio studio,IndustryRivalFirm firm,double cost)
    {
        studio.PostCash(-(float)cost, StudioCashKind.Expense, order.Idea);
        trial.Adopters.Add(order.Company,order.Tactic);
        firm?.Adopted.Add(order.Idea);
        BeginRivalTransition(order.Idea,studio);
    }

    private bool ExecutableChannelOrder(CompetitorChannelOrder o, out AIStudio studio, out IndustryRivalFirm firm, out double cost)
    {
        studio = RivalStudio(o.Company); firm = MarketRivals.Firms.Find(f => f.Name == o.Company); cost = 0;
        if (studio == null || studio.IsAcquired || ControlsCorporateStudio(studio) || studio.IsListed != o.Listed || CourtFrozen(o.Company) ||
            firm is { Parent.Length: > 0 } || firm?.EntrantCommerce != null && EntrantDigitalChannel(o.Idea) || !PopulationChannelAllowed(o.Company,o.Idea) || firm?.Adopted.Contains(o.Idea) == true) return false;
        var t = CommerceTrial(o.Idea);
        if ((t?.Started ?? -1) != o.TrialStart || t is { Failed: >= 0 } || t?.Pioneer == o.Company ||
            t != null && (t.Adopters.ContainsKey(o.Company) || FollowerTactic(t.Adopters.Count) != o.Tactic)) return false;
        var idea = IndustryCommerceConcept.All.First(c => c.Id == o.Idea);
        cost = CommerceRivalSwitchCost(idea,studio,firm) + idea.Monthly * FollowerMonths(o.Tactic);
        return cost <= o.Budget && cost <= CompetitorOperatingWallet(firm,studio) -
            Outstanding(Industry.Competitors.Firms.Find(d => d.Name == o.Company)?.Project);
    }

    private void SettleCompetitorChannels()
    {
        foreach (var o in Industry.CompetitorChannelOrders) {
            // The normal commerce tick already handled licensed games and quarter-bound recruitment.
            // A board may contract a proved transition on its own phase, including a physical distributor.
            if (o.Signed != GameMonth - 1 || o.TrialStart < 0 || Array.IndexOf(DigitalMarkets,o.Idea) < 0 ||
                BoardFor(CompetitorCompanyId(o.Company)) == null || CommerceTrial(o.Idea) is not { Proven: >= 0 } t ||
                !ExecutableChannelOrder(o,out var studio,out var f,out double cost)) continue;
            ExecuteCommerceFollower(o,t,studio,f,cost);
        }
        Industry.CompetitorChannelOrders.RemoveAll(o => o.Signed < GameMonth);
        SettleEntrantCommerce();
    }
}
