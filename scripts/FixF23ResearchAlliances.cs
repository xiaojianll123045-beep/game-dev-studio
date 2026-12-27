using System;
using System.Collections.Generic;
using System.Linq;

public partial class IndustryCampaignData
{
    public HashSet<int> InitiatedResearchAlliances { get; set; } = new();
}

public partial class GameManager
{
    private AiTacticalContext ResearchAllianceContext(int sponsor, int month) => new((int)GlobalSettings.AiDecisionDifficulty,
        month, MarketRivals.Seed, sponsor.ToString(System.Globalization.CultureInfo.InvariantCulture),
        BoardFor(sponsor) is { } board ? IndustryAiBrain.PersonalityFor(board.Species) : AiCompanyPersonality.Platform,
        ReliableIntelligence: true);

    private CompetitorCoalitionOrder PlanResearchAlliance(CompetitorDiplomat target, DiplomacyCoalitionPeer[] affected,
        CompetitorCoalitionOrder order, int month)
    {
        var result = new CompetitorCoalitionOrder(target.Id, order?.Complaints ?? Array.Empty<int>(), Array.Empty<int>());
        bool active = target.PoolStart >= 0 && target.PoolClosed < 0;
        if (target.PoolClosed >= 0 || !active && target.AbuseUntil <= month && target.DominantQuarters < 2) return result;
        bool leader = IsCommercialMarketLeader(target);
        if (active && IndustryAiBrain.ChooseAlliances(ResearchAllianceContext(target.PoolSponsor ?? 0, month), false,
            new[] { new AiAllianceCandidate("pool", AiAllianceAction.Disband, 1, ObjectiveAchieved: !leader && target.AbuseUntil <= month) }).Count != 0)
            return result with { EndResearchAlliance = true };

        if (active && target.PoolMembers is { Length: >= 2 } signed)
            return result with { Victims = target.JoinedPool && target.Id != 0 ? signed.Append(0).Distinct().ToArray() : signed, ResearchSponsor = target.PoolSponsor };

        var peers = affected.Where(peer => peer.Id != target.Id && (peer.Trust < 0 || peer.Pain > 0 || peer.Replaced) &&
            CanExecuteDiplomacyOrder(peer.Id)).OrderByDescending(peer => peer.Pain).ThenBy(peer => peer.Trust).ThenBy(peer => peer.Id).ToArray();
        foreach (var sponsor in peers)
        {
            if (active && target.PoolSponsor.HasValue && target.PoolSponsor != sponsor.Id) continue;
            string name = Diplomacy.Company(sponsor.Id)?.Name;
            if (name == null || sponsor.Id == 0 && !target.JoinedPool) continue;
            bool invited = sponsor.Id == 0 || active;
            double dues = DipRule("poolQuarterCost");
            if ((sponsor.Id == 0 ? GovernanceCash : DipBalance(name)) < dues) continue;
            var context = ResearchAllianceContext(sponsor.Id, month);
            AiAllianceCandidate[] actions = invited
                ? [new("pool", AiAllianceAction.Accept, 1)]
                : [new("pool", AiAllianceAction.Propose, 1), new("pool", AiAllianceAction.Coordinate, 2),
                    new("pool", AiAllianceAction.OrganizeAgainstLeader, 3, IsRelatedMarketLeader: leader)];
            var choice = IndustryAiBrain.ChooseAlliances(context, Industry.InitiatedResearchAlliances.Contains(sponsor.Id), actions).FirstOrDefault();
            if (choice == null) continue;
            var members = new List<int> { sponsor.Id };
            foreach (var peer in peers)
            {
                string other = Diplomacy.Company(peer.Id)?.Name;
                if (peer.Id == sponsor.Id || other == null || peer.Id == 0 && !target.JoinedPool ||
                    DiplomacyCoalitionPeerCash(name, other) < dues) continue;
                if (peer.Id != 0 && IndustryAiBrain.ChooseAlliances(ResearchAllianceContext(peer.Id, month), false,
                    new[] { new AiAllianceCandidate("pool", AiAllianceAction.Accept, 1) }).Count == 0) continue;
                members.Add(peer.Id);
                if (!active && choice.Action == AiAllianceAction.Propose) break;
            }
            if (members.Count >= 2) return result with { Victims = members.ToArray(), ResearchSponsor = sponsor.Id };
        }
        return result;
    }

    private bool IsCommercialMarketLeader(CompetitorDiplomat target) => target.DominantQuarters >= 2 &&
        target.LastShare >= DipRule("dominance") && !Diplomacy.Actors.Any(peer => peer.Id != target.Id && peer.LastShare > target.LastShare);

    private bool AcceptsCommercialAlliance(int companyId, int month, string id) => companyId == 0 ||
        IndustryAiBrain.ChooseAlliances(ResearchAllianceContext(companyId, month), false,
            [new(id, AiAllianceAction.Accept, 1, SafeWhenUncertain: true)]).Count != 0;

    private bool CanCounterofferCommonStandard(int sponsor, int partner, int month)
    {
        if (sponsor <= 0 || partner <= 0 || !AcceptsCommercialAlliance(partner, month, "standard")) return false;
        bool leader = Diplomacy.Company(0) is { } player && IsCommercialMarketLeader(player);
        return IndustryAiBrain.ChooseAlliances(ResearchAllianceContext(sponsor, month), Industry.InitiatedResearchAlliances.Contains(sponsor),
            [new("standard", AiAllianceAction.Propose, 1), new("standard", AiAllianceAction.Coordinate, 2),
             new("standard", AiAllianceAction.OrganizeAgainstLeader, 3, IsRelatedMarketLeader: leader)]).Count != 0;
    }

    private bool PoolBarsDirectedSolicitation(string buyer, string employer)
    {
        if (!HasIndustryCampaign || buyer == null || employer == null || buyer == employer) return false;
        int bidder = Diplomacy.CompanyId(buyer), seller = Diplomacy.CompanyId(employer);
        return bidder >= 0 && seller >= 0 && bidder != seller &&
            (Diplomacy.Actors.Any(pool => B11AllianceTerms.B11PoolProtection(pool, bidder, seller, GameMonth)) || B11CommercialNonSolicitation(bidder, seller, GameMonth));
    }
}
