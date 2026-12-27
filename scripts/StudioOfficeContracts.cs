using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    internal const int MaxOfficeOrders = 32;
    internal OfficeBook OfficeLedger => Industry.NetworkCareer;
    internal bool OfficeBoundary => GlobalSettings.MultiplayerCareerSaves && StudioMultiplayer.Instance is { IsHost: true, State.Phase: StudioMatchPhase.Office } &&
        HasIndustryCampaign && Founder?.HasCreated == true && !_closingMonth && !_savingGame && !Kernel.InFlight.HasValue && !Kernel.Interrupted && Kernel.Month == GameMonth && Industry.LastMonth == GameMonth;
    internal bool OfficeNeedsSave { get; private set; }
    internal int OfficeTechnologyCount => WorldTechnology.ToSave().Evidence.Count;
    internal bool OfficeExecuting => _closingMonth && GlobalSettings.MultiplayerCareerSaves && StudioMultiplayer.Instance is { IsHost: true, State.Phase: StudioMatchPhase.Office } && OfficeLedger != null;
    internal bool CheckpointOffice()
    {
        if (!OfficeBoundary) return false;
        bool creating = Industry.NetworkCareer == null;
        var book = Industry.NetworkCareer ??= new();
        OfficeNeedsSave = true;
        long previous = book.Revision;
        book.Revision = checked(previous + 1);
        Dictionary<string,JsonElement> sections = null;
        if (!SaveGame(GlobalSettings.GetAutoSavePath(),() => sections = CaptureOffice())) {
            book.Revision = previous;
            if (creating) Industry.NetworkCareer = null;
            return false;
        }
        StudioMultiplayer.Instance.StageOfficePublication(sections);
        OfficeNeedsSave = false;
        return true;
    }
    internal bool OfficeNameTaken(string name, string except = null)
    {
        bool Same(string other) => string.Equals(other?.Trim(), name?.Trim(), StringComparison.OrdinalIgnoreCase);
        return (except != PlayerTechCompany && Same(Founder?.CompanyName)) ||
            OfficeLedger?.Firms.Values.Any(f => f.Id != except && Same(f.Name)) == true;
    }

    internal string AddOfficeFirm(string name,string steamOwner,string lanOwner = null)
    {
        if (!OfficeBoundary || !StudioCareerPresence.DisplayText(name) || OfficeLedger == null) return null;
        name = name.Trim();
        if (name.Length == 0 || OfficeNameTaken(name)) return null;
        string id = "office/" + Guid.NewGuid().ToString("N");
        long opening = lanOwner == null ? 0 : OpeningAmount.TryRead(OpeningArea?.StandardCash, out var standard) ? standard.WholeShare(1,1) : 500000;
        OfficeLedger.Firms.Add(id,new(id,name) { SteamOwner = steamOwner, LanOwner = lanOwner, OpeningCash = opening, Cash = opening });
        if (CheckpointOffice()) return id;
        OfficeLedger.Firms.Remove(id);
        return null;
    }
    internal bool ClaimOfficeFirm(string id,string steamOwner)
    {
        if (!OfficeBoundary || !OfficeLedger.Firms.TryGetValue(id,out var f) || f.LanOwner != null) return false;
        if (f.SteamOwner != null) return f.SteamOwner == steamOwner;
        if (steamOwner == null) return true;
        if (OfficeLedger.Firms.Values.Any(other => other.SteamOwner == steamOwner)) return false;
        f.SteamOwner = steamOwner;
        if (CheckpointOffice()) return true;
        f.SteamOwner = null;
        return false;
    }
    internal string QueueOffice(string room, string actor, OfficeRequest request,long? acknowledged = null)
    {
        if (!OfficeBoundary || _gameOver || OfficeLedger is not {} book || !book.Party(actor) || request?.Valid != true) return "unavailable";
        string key = OfficeBook.Key(actor,request.Id);
        if (book.Results.TryGetValue(key,out var done)) return done.Order.Request == request ? done.Status : "conflict";
        var batch = _step6ModWrites;
        var prior = batch?.Office?.Find(o => o.Actor == actor && o.Request.Id == request.Id);
        if (prior != null) return prior.Request == request ? "queued" : "conflict";
        if (OfficeNeedsSave || request.Base != book.Revision || acknowledged.HasValue && acknowledged.Value != request.Base) return "stale";
        if (batch?.Office?.Count >= MaxOfficeOrders || batch?.Office?.Count(o => o.Actor == actor) >= 8) return "busy";
        batch = _step6ModWrites ??= new((long)GameMonth + 1,new());
        var order = new OfficeOrder(room,actor,GameMonth,request);
        (batch.Office ??= new()).Add(order);
        if (CheckpointOffice()) return "queued";
        batch.Office.Remove(order);
        if (batch.Office.Count == 0) batch.Office = null;
        if (batch.Office == null && batch.Commands.Count == 0) _step6ModWrites = null;
        return "save_failed";
    }
    private void ExecuteOfficeOrder(OfficeOrder order)
    {
        var book = OfficeLedger;
        if (book == null || !book.Party(order.Actor) || order.Signed + 1 != GameMonth ||
            StudioMultiplayer.Instance is not { IsHost: true, State.Phase: StudioMatchPhase.Office } || !GlobalSettings.MultiplayerCareerSaves)
            throw new InvalidOperationException("A multiplayer decision requires its authoritative career");
        var q = order.Request;
        string key = OfficeBook.Key(order.Actor,q.Id);
        if (book.Results.ContainsKey(key)) return;
        bool applied = q.Verb switch {
            OfficeVerb.ListWork => ListOfficeWork(key,order.Actor,q),
            OfficeVerb.License or OfficeVerb.Joint or OfficeVerb.Bid or OfficeVerb.Acquire => OfferOfficeDeal(key,order.Actor,q),
            OfficeVerb.Accept or OfficeVerb.Decline or OfficeVerb.Withdraw => AnswerOfficeDeal(order.Actor,q),
            OfficeVerb.StartProject => StartOfficeProject(book,order),
            OfficeVerb.PublishProject => PublishOfficeProject(book,order),
            _ => false
        };
        book.Results.Add(key,new(order,GameMonth,applied ? "applied" : "unavailable"));
    }
    private GameProject OfficeSource(string item) => CommissionProjects().FirstOrDefault(p => p.DesktopId == item && CanOrderConsolePort(p));
    private OfficeDeal OfficeListing(string item) => OfficeLedger.Deals.Values.FirstOrDefault(d => d.Kind == OfficeVerb.ListWork && d.Status == "open" && d.Item == item);
    private bool ListOfficeWork(string key,string actor,OfficeRequest q)
    {
        if (actor != PlayerTechCompany || q.Research != null || q.Target != "" || q.Amount != 0 || q.Limit <= 0 || OfficeSource(q.Item) is not {} source || ConsoleCommissionFee(source) > q.Limit || OfficeListing(q.Item) != null) return false;
        OfficeLedger.Deals.Add(key,new(key,q.Verb,actor,actor,q.Item,0,GameMonth) { PriceLimit = q.Limit, OriginalTitle = source.Name });
        return true;
    }
    private string OfficeResearchTarget(string developer,string sponsor) => Cooperation.Value.PortTechnologies.FirstOrDefault(id =>
        !WorldTechnology.CanUse(developer,id) && !WorldTechnology.CanUse(sponsor,id) &&
        WorldTechCatalog.PrerequisitesFor(id) is {} needs && needs.All(WorldTechnology.IsAvailable));
    private bool OfferOfficeDeal(string key,string actor,OfficeRequest q)
    {
        if (!OfficeLedger.Party(q.Target) || actor == q.Target || q.Amount <= 0 || OfficeLedger.Deals.Values.Any(d => d.Status == "open" && d.Kind == q.Verb &&
            d.Developer == actor && d.Sponsor == q.Target && d.Item == q.Item)) return false;
        string tech = null;
        string originalTitle = null;
        if (q.Verb == OfficeVerb.Acquire) {
            if (!OfficeBook.CanAcquire(OfficeLedger.OfficeParents(),actor,q.Target) ||
                (actor == PlayerTechCompany ? _res.Money - StudioDue < q.Amount : OfficeLedger.Firms[actor].Cash < q.Amount)) return false;
        } else if (q.Verb == OfficeVerb.License) {
            if (q.Research != null || q.Limit != 0 || !LicensableTechnology(actor,q.Target).Contains(q.Item) || q.Amount != RivalTechnologyPrice(q.Item)) return false;
        } else {
            if (OfficeListing(q.Item) == null || OfficeSource(q.Item) is not {} source || q.Amount > ConsolePortServiceFee ||
                (q.Verb == OfficeVerb.Bid && q.Target != PlayerTechCompany)) return false;
            tech = OfficeResearchTarget(actor,q.Target);
            if (tech == null || tech != q.Research || q.Limit <= 0 || ConsoleCommissionFee(source) - ConsolePortServiceFee + q.Amount > q.Limit) return false;
            originalTitle = source.Name;
        }
        OfficeLedger.Deals.Add(key,new(key,q.Verb,actor,q.Target,q.Item,q.Amount,GameMonth) { Tech = tech, PriceLimit = q.Limit, OriginalTitle = originalTitle });
        return true;
    }
    private bool AnswerOfficeDeal(string actor,OfficeRequest q)
    {
        if (q.Amount != 0 || q.Target != "" || !OfficeLedger.Deals.TryGetValue(q.Item,out var d) || d.Status != "open") return false;
        if (q.Verb == OfficeVerb.Withdraw && d.Developer == actor || q.Verb == OfficeVerb.Decline && d.Sponsor == actor) {
            FinishOfficeDeal(d,q.Verb == OfficeVerb.Withdraw ? "withdrawn" : "declined");
            if (d.Kind == OfficeVerb.ListWork) ExpireOfficeOffers(d.Item);
            return true;
        }
        if (q.Verb != OfficeVerb.Accept || d.Sponsor != actor) return false;
        if (d.Kind == OfficeVerb.Acquire) {
            var parents = OfficeLedger.OfficeParents();
            if (d.Month >= GameMonth || q.Limit != 0 || q.Research != null || !OfficeBook.CanAcquire(parents,d.Developer,actor) ||
                !OfficeCanCredit(actor,d.Fee) || !OfficeDebit(d.Developer,d.Fee,"acquisition",actor)) return false;
            OfficeCredit(actor,d.Fee,"acquisition",d.Developer);
            FinishOfficeDeal(d,"delivered");
            parents.Add(actor,d.Developer);
            foreach (var offer in OfficeLedger.Deals.Values.Where(x => x.Kind == OfficeVerb.Acquire && x.Status == "open"))
                if (!OfficeBook.CanAcquire(parents,offer.Developer,offer.Sponsor)) FinishOfficeDeal(offer,"expired");
            return true;
        }
        if (d.Kind is not (OfficeVerb.Joint or OfficeVerb.License)) return false;
        if (d.Kind == OfficeVerb.Joint) return StartOfficePort(d);
        if (!LicensableTechnology(d.Developer,d.Sponsor).Contains(d.Item) || RivalTechnologyPrice(d.Item) != d.Fee ||
            !OfficeCanCredit(d.Developer,d.Fee) || !OfficeDebit(d.Sponsor,d.Fee,"engine_license",d.Item)) return false;
        OfficeCredit(d.Developer,d.Fee,"engine_license",d.Item);
        RecordPaidTechnologyLicense(new(d.Item,d.Sponsor,d.Developer,GameMonth,d.Fee));
        FinishOfficeDeal(d,"delivered");
        return true;
    }
    private bool OfficeCanCredit(string party,long fee) => party == PlayerTechCompany ? float.IsFinite(_res.Money + fee) && (double)(_res.Money + fee) - _res.Money == fee : OfficeLedger.Firms[party].Cash <= long.MaxValue - fee;
    private bool OfficeDebit(string party,long amount,string category,string detail)
    {
        if (amount <= 0) return false;
        if (party == PlayerTechCompany) return _res.Money - StudioDue >= amount && (double)_res.Money - (_res.Money - amount) == amount && _res.SpendMoney(amount,category,detail);
        var f = OfficeLedger.Firms[party];
        if (f.Cash < amount) return false;
        f.Cash -= amount;
        return true;
    }
    private void OfficeCredit(string party,long amount,string category,string detail)
    {
        if (party == PlayerTechCompany) _res.EarnMoney(amount,category,detail);
        else {
            var firm = OfficeLedger.Firms[party];
            firm.Cash = checked(firm.Cash + amount);
            EconomicPosting.Credit(party,firm.Name,amount);
        }
    }
    private void FinishOfficeDeal(OfficeDeal d,string status) { d.Status = status; d.Closed = GameMonth; }
    private void ExpireOfficeOffers(string item)
    {
        foreach (var d in OfficeLedger.Deals.Values.Where(d => d.Status == "open" && d.Kind is not (OfficeVerb.License or OfficeVerb.Acquire) && d.Item == item)) FinishOfficeDeal(d,"expired");
    }
    private bool StartOfficePort(OfficeDeal d)
    {
        if (OfficeListing(d.Item) == null || OfficeSource(d.Item) is not {} source || OfficeResearchTarget(d.Developer,d.Sponsor) != d.Tech ||
            d.Fee <= 0 || d.Fee > ConsolePortServiceFee || !OfficeCanCredit(d.Developer,d.Fee)) return false;
        var quote = QuoteCommission(source,CommissionService.ConsolePort,false);
        long price = checked(ConsolePortProductionCost(source) + d.Fee);
        if (price > d.PriceLimit || d.Kind == OfficeVerb.Bid && price > OfficeListing(d.Item).PriceLimit) return false;
        var port = _devMgr.CreateOfficePort(source,price,amount => OfficeDebit(d.Sponsor,amount,"module_outsourcing",source.Name));
        if (port == null) return false;
        port.Commissions.Add(quote with { Fee = price, F17Vendor = null, F17Escrow = 0 });
        port.RecordExternalDevelopment();
        // Only the service component is provider income. The base production cost stays in the project.
        OfficeCredit(d.Developer,d.Fee,"outsource",port.Name);
        d.Project = port.DesktopId; d.Status = "working";
        ExpireOfficeOffers(d.Item);
        return true;
    }
    private void AwardOfficeTenders()
    {
        if (OfficeLedger == null) return;
        SettleOfficeProjectSales();
        foreach (var listing in OfficeLedger.Deals.Values.Where(d => d.Kind == OfficeVerb.ListWork && d.Status == "open").ToArray()) {
            if (OfficeSource(listing.Item) == null) { ExpireOfficeOffers(listing.Item); continue; }
            if (GameMonth < (long)listing.Month + 3) continue;
            foreach (var bid in OfficeLedger.Deals.Values.Where(d => d.Kind == OfficeVerb.Bid && d.Item == listing.Item && d.Status == "open")
                .OrderBy(d => d.Fee).ThenBy(d => d.Month).ThenBy(d => d.Id,StringComparer.Ordinal)) if (StartOfficePort(bid)) break;
            ExpireOfficeOffers(listing.Item);
        }
    }
    private void DeliverOfficePort(GameProject port,CommissionOrder order)
    {
        if (OfficeLedger == null || !order.Delivered || order.WorkMonths <= 0 || port.DevProgress < 1 || port.Platform != Platform.Console || port.PostRelease != PostReleaseType.Port) return;
        var deal = OfficeLedger.Deals.Values.SingleOrDefault(d => d.Status == "working" && d.Project == port.DesktopId);
        if (deal == null) return;
        RecordCooperationResult(WorldTechnology,deal.Tech,"joint_development","office/port/" + port.DesktopId,order.Received,deal.Developer,deal.Sponsor);
        FinishOfficeDeal(deal,"delivered");
    }
}
