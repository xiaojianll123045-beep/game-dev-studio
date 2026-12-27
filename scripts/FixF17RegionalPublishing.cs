using System;
using System.Linq;

public sealed record FixF17RegionalQuote(string Region, string Publisher, double MinimumFee, double OfferedFee,
    double Reach, int EndsBefore, int SettlementMonths, long ExitFee, string DisabledReason);

public partial class GameManager
{
    private double F17RegionalReach(EmpireRegion region, IndustryRivalFirm firm)
    {
        var rules = FixF17Balance.Value;
        bool local = PopulationCompany(firm.Name)?.RegisteredOffice?.Region == region.Id;
        double networks = Math.Min(.2, Math.Log(1 + Math.Max(0, firm.DistributionAccounts)) / 50);
        return Math.Clamp(rules.RegionalBaseReach + rules.RegionalReachPerShare * Math.Max(0, firm.MarketShare) +
            (local ? rules.RegionalHomeReach : 0) + networks, .1, rules.RegionalMaxReach);
    }

    private int F17RegionalSettlementMonths(IndustryRivalFirm firm) => firm.DistributionAccounts > 0 ?
        FixF17Balance.Value.RegionalNetworkSettlementMonths : FixF17Balance.Value.RegionalStandardSettlementMonths;

    public FixF17RegionalQuote PreviewRegionalPublisher(string regionId, string name, double offeredFee)
    {
        var rules = FixF17Balance.Value;
        var region = OpeningRegionalRules.Regions.FirstOrDefault(r => r.Id == regionId);
        if (!HasIndustryCampaign || _gameOver || region == null)
            return new(regionId, name, 0, offeredFee, 1, GameMonth, 0, 0, Loc.Tr("fix.f17.unavailable"));
        var active = SelectedRegionalPublisher(region);
        if (active != null && active.Name == name)
            return new(regionId, name, active.Fee, offeredFee, active.Reach, active.EndsBefore, active.SettlementMonths, 0, Loc.Tr("fix.f17.unavailable"));
        long exit = active is { LegacyWithoutPenalty: false } && GameMonth < active.EndsBefore ?
            (long)Math.Ceiling(rules.RegionalExitFee * (active.EndsBefore - GameMonth) / (double)rules.RegionalTerm) : 0;
        if (string.IsNullOrEmpty(name))
            return new(regionId, null, 0, 0, 1, GameMonth, 0, exit,
                active == null ? Loc.Tr("fix.f17.unavailable") : _res.Money < exit ? Loc.Tr("fix.f17.funds") : null);
        if (FindRivalFirm(name) is not {} firm || !IndependentRival(firm) || !F17IndependentCompany(name))
            return new(regionId, name, 0, offeredFee, 1, GameMonth, 0, exit, Loc.Tr("fix.f17.unavailable"));
        double minimum = RegionalPublisherMinimum(region, firm);
        double reach = F17RegionalReach(region, firm);
        string reason = !double.IsFinite(offeredFee) || offeredFee > ProjectReleaseRules.Settings.DistributorMaximumFee || offeredFee + 1e-9 < minimum ?
            Loc.Tr("fix.f17.terms") : _res.Money < exit ? Loc.Tr("fix.f17.funds") : null;
        return new(regionId, name, minimum, offeredFee, reach, GameMonth + rules.RegionalTerm, F17RegionalSettlementMonths(firm), exit, reason);
    }

    public bool SignRegionalPublisher(FixF17RegionalQuote expected)
    {
        if (expected == null) return false;
        var quote = PreviewRegionalPublisher(expected.Region, expected.Publisher, expected.OfferedFee);
        if (quote != expected || quote.DisabledReason != null) return false;
        if (quote.ExitFee > 0)
        {
            var prior = Channels.RegionalPublishers[quote.Region];
            if (!_res.SpendMoney(quote.ExitFee, "publishing", prior.Name)) return false;
            F17CreditStudioParty(prior.Name, quote.ExitFee, StudioCashKind.Contract, "publishing/region/" + quote.Region);
        }
        if (quote.Publisher == null) Channels.RegionalPublishers.Remove(quote.Region);
        else Channels.RegionalPublishers[quote.Region] = new(quote.Publisher, quote.OfferedFee) { EndsBefore = quote.EndsBefore, Reach = quote.Reach, SettlementMonths = quote.SettlementMonths, B01SignedMonth = GameMonth };
        return true;
    }

    private void F17MigrateRegionalDeals()
    {
        foreach (var (id, deal) in Channels.RegionalPublishers.ToArray())
        {
            if (deal.EndsBefore != 0) continue;
            var region = OpeningRegionalRules.Regions.FirstOrDefault(r => r.Id == id);
            if (region == null || FindRivalFirm(deal.Name) is not {} firm) continue;
            Channels.RegionalPublishers[id] = deal with { EndsBefore = GameMonth + FixF17Balance.Value.RegionalNotice,
                Reach = F17RegionalReach(region, firm), LegacyWithoutPenalty = true };
        }
    }
}
