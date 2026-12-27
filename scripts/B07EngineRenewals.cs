using System;
using System.Linq;

public partial class GameManager
{
    internal sealed record B07EngineRenewalQuote(int Month, int Seats, long Due, string BlockKey)
    {
        public bool Allowed => BlockKey == null;
        public string Reason => Allowed ? null : Loc.Tr(BlockKey);
    }

    internal static B07EngineRenewalQuote B07SubscriptionCharge(F07EngineDeal deal, int month, int seats)
    {
        if (deal?.Terms is not { Model: EngineBizModel.Subscription } terms) return new(month, 0, 0, null);
        seats = terms.PerSeat ? Math.Max(1, seats) : 1;
        int unpaidSeats = deal.PaidThrough < month ? seats : deal.PaidThrough > month || deal.B07PaidSeats == 0
            ? 0 : Math.Max(0, seats - deal.B07PaidSeats);
        if (terms.Price < 0 || unpaidSeats > 0 && terms.Price > long.MaxValue / unpaidSeats)
            return new(month, seats, 0, "fix.f07.engine_unavailable");
        return new(month, seats, terms.Price * unpaidSeats, null);
    }

    private B07EngineRenewalQuote B07PreviewEngineRenewal(F07EngineDeal deal, int month, int seats, AIStudio buyer)
    {
        var quote = B07SubscriptionCharge(deal, month, seats);
        if (!quote.Allowed || quote.Seats == 0 || deal.PaidThrough >= month && quote.Due == 0) return quote;
        bool historical = deal.Seller.StartsWith("history/", StringComparison.Ordinal);
        if (!historical && deal.Seller != PlayerTechCompany && RivalStudio(deal.Seller)?.IsOperating != true)
            return quote with { BlockKey = "fix.f07.engine_unavailable" };
        string owner = historical || deal.Seller == PlayerTechCompany ? deal.Seller : RivalTechCompany(deal.Seller);
        if (!EnginePressureAllows(new(owner, PressureProductKind.Engine, deal.OfferId, false),
                buyer == null ? PlayerTechCompany : RivalTechCompany(buyer.Name)))
            return quote with { BlockKey = "fix.f07.license_refused" };
        decimal available = buyer == null ? _res.AvailableForBank(quote.Due) : RivalResearchAvailableCash(buyer);
        return quote.Due > available ? quote with { BlockKey = "fix.f07.insufficient_funds" } : quote;
    }

    internal bool B07RenewEngine(ref F07EngineDeal deal, int month, int seats, string title, AIStudio buyer, out long paid)
    {
        paid = 0;
        var quote = B07PreviewEngineRenewal(deal, month, seats, buyer);
        if (!quote.Allowed) return false;
        if (quote.Seats == 0 || deal.PaidThrough > month || deal.PaidThrough == month && quote.Due == 0) return true;
        if (quote.Due > 0)
        {
            bool success = buyer == null ? _res.PostExactCorporateCash(-quote.Due, "engine_license") :
                TrySpendRivalResearch(buyer, quote.Due, "engine-license/" + deal.OfferId);
            if (!success) return false;
            paid = quote.Due;
        }
        deal = deal with { PaidThrough = month, B07PaidSeats = quote.Seats };
        if (paid > 0 && deal.Seller == PlayerTechCompany) _res.PostExactCorporateCash(paid, "engine_license", operatingIncome: true);
        else if (paid > 0 && RivalStudio(deal.Seller) is { } supplier)
        {
            supplier.OpenOperatingBooks(StudioPostingMonth);
            supplier.PostCash(paid, StudioCashKind.Royalty, title, exact: paid);
            RecordStudioGross(supplier, paid);
        }
        return true;
    }

    private int B07GameEngineSeats(GameProject owner, GameProject project, Team crew)
    {
        if (owner.ExternalEngine.Terms.PerSeat != true) return 1;
        var teams = _teamMgr.Teams.Where(team => team.CurrentProject is { IsReleased: false } work &&
            work.B07RuntimeEngineOwner() == owner);
        if (crew != null) teams = teams.Append(crew);
        int seats = teams.SelectMany(team => team.Members).Distinct().Count();
        return Math.Max(seats, project.IsReleased ? 1 : crew?.Members.Count ?? 1);
    }

    internal B07EngineRenewalQuote B07PreviewGameEngineRenewal(GameProject project)
    {
        var owner = project?.B07RuntimeEngineOwner();
        return owner?.ExternalEngine.Terms?.Model != EngineBizModel.Subscription ? new(GameMonth, 0, 0, null) :
            B07PreviewEngineRenewal(owner.ExternalEngine, GameMonth, B07GameEngineSeats(owner, project, null), null);
    }

    internal bool B07EnsureGameEngine(GameProject project, Team crew = null)
    {
        var owner = project?.B07RuntimeEngineOwner();
        if (owner?.ExternalEngine.Terms?.Model != EngineBizModel.Subscription) return true;
        var deal = owner.ExternalEngine;
        if (!B07RenewEngine(ref deal, GameMonth, B07GameEngineSeats(owner, project, crew), project.Name, null, out long paid)) return false;
        owner.ExternalEngine = deal;
        if (!project.IsReleased) project.DevelopmentCost += paid;
        return true;
    }

    internal B07EngineRenewalQuote B07PreviewSoftwareEngineRenewal(SoftwareProject project) =>
        B07PreviewEngineRenewal(project.ProductLine?.F07EngineDeal, GameMonth,
            project.ProductLine?.F07EngineDeal?.Terms?.PerSeat == true ? SoftwareDeliveryStaff().Count() : 1, null);

    internal static bool B07SoftwareDistributionAllowed(SoftwareRelease release, int month) =>
        release.Plan.ProductLine?.F07EngineDeal is not { Terms.Model: EngineBizModel.Subscription } deal || deal.PaidThrough >= month;

    internal bool B07EnsureSoftwareEngine(SoftwareProject project, int month, int seats, AIStudio buyer = null)
    {
        var line = project.ProductLine;
        var deal = line?.F07EngineDeal;
        if (deal?.Terms?.Model != EngineBizModel.Subscription) return true;
        if (!B07RenewEngine(ref deal, month, seats, project.Name, buyer, out _)) return false;
        line.F07EngineDeal = deal;
        return true;
    }
}

public partial class CompetitorAI
{
    private int B07RivalGameSeats(AIStudio studio, int concurrentTitles)
    {
        var labor = _gm.RivalGameLabor(studio, concurrentTitles);
        return Math.Max(1, (int)Math.Ceiling(labor.Workers));
    }

    private bool B07EnsureRivalGameEngine(AIStudio studio, ref AIStudio.AIGameRelease game, int month, int seats, bool production)
    {
        var deal = game.ExternalEngine;
        if (deal?.Terms?.Model != EngineBizModel.Subscription) return true;
        if (!_gm.B07RenewEngine(ref deal, month, seats, game.Name, studio, out long paid)) return false;
        game.ExternalEngine = deal;
        if (production && paid > 0) game.ProductionCost = (game.ProductionCost ?? 0) + paid;
        return true;
    }
}
