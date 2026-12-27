using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private IEnumerable<EcoCostOffer> EcoBusinessOffers(string business)
    {
        var offers = business switch {
            "language" => EcoLanguageOffers(business),
            "chip" or "factory" => EcoDeviceOffers(business),
            "engine" or "os" => EcoTechOffers(business),
            "rd" or "server" or "publish" => EcoGroupOffers(business),
            _ => Enumerable.Empty<EcoCostOffer>()
        };
        foreach (var offer in offers)
            yield return business == "language" && offer.Name == "professional" ? offer with { Name = "outsource" } : offer;
        // Only display already negotiated terms. Requesting or checking an offer can mutate the negotiation.
        if (business == "publish" && !_closingMonth)
        {
            foreach (var firm in MarketRivals.Firms)
            {
                if (ActiveRivalAcquisitionOffer(firm) is not {} deal || deal.Month != GameMonth) continue;
                long price = (long)Math.Ceiling(deal.Price + (deal.Integration?.Cost ?? 0));
                yield return new EcoCostOffer("acquire/" + firm.Name, "invest", firm.Name, price, 0, 0, 1,
                    () => AcceptRivalAcquisitionOffer(deal).Success)
                    { Acquisition = true, Purchase = price, Source = "M&A" };
            }
        }
        if (business == "chip")
        {
            foreach (var asset in AvailableChipIp().Where(a => a.SellerId != PlayerTechCompany))
            {
                var preview = PreviewChipIpLicense(asset.SellerId, PlayerTechCompany, asset.Id, asset.Kind, true);
                if (preview.Contract is not {} contract) continue;
                long price = (long)Math.Ceiling(contract.Upfront);
                yield return new EcoCostOffer($"ip:{asset.SellerId}:{asset.Id}:{asset.Kind}", "license", asset.Name,
                    price, 0, 0, 1, () => TryTradePlayerChipIp(contract, true))
                    { Purchase = price, Vendor = asset.SellerId, Reason = preview.Issue == F15ChipIssue.None ? "" : "cash" };
            }
        }
        if (business is not ("rd" or "publish")) yield break;
        var service = business == "rd" ? CommissionService.Art : CommissionService.ConsolePort;
        foreach (var project in CommissionProjects().Where(p => CanCommission(p, service)))
        {
            var quote = PreviewCommissionMarket(project, service);
            if (!string.IsNullOrEmpty(GroupPolicy.PreferredVendor))
            {
                var preferred = PreviewCommissionMarket(project, service, GroupPolicy.PreferredVendor);
                if (preferred.DisabledReason == null) quote = preferred;
            }
            int months = Math.Max(1, quote.Scheduled - quote.Signed);
            string key = project.ExistingDesktopId ?? $"legacy:{CommissionProjects().ToList().IndexOf(project)}";
            var external = new EcoCostOffer($"commission:{key}:{service}", "outsource", project.Name,
                quote.Total, 0, 0, months, () => OrderCommissionMarket(project, quote))
            {
                Purchase = quote.Total, Vendor = quote.Provider ?? "", Deadline = Math.Max(1, quote.Due - quote.Signed),
                RiskPct = Math.Clamp(10 + 15 * (quote.Scheduled - quote.Due), 0, 100),
                Reason = quote.DisabledReason == null ? "" : "unavailable"
            };
            yield return external;
            if (service != CommissionService.Art || GameDevManager.ProductionTeam(project) is not {} crew) continue;
            bool Ready() => !IndustryProjectWorkBlocked && crew.CurrentProject == project && crew.Task == TeamTask.DevelopGame
                && crew.CurrentContract == null && !IndustryTeamOnAuditContract(crew) && crew.Members.Any(GameDevManager.WorkingThisMonth);
            if (!Ready()) continue;
            // Existing crew retains non-visual work. Only the remaining art module is contracted.
            var active = crew.Members.Where(GameDevManager.WorkingThisMonth).ToArray();
            yield return external with { Id = $"mixed:{key}:{crew.DesktopId}", Name = "mixed",
                Detail = project.Name + " · " + crew.Name, Payroll = (long)Math.Ceiling(active.Sum(B11RegularEmployeeCost) * months),
                Execute = () => Ready() && _res.Money >= quote.Total && OrderCommissionMarket(project, quote) };
        }
    }

    private long EcoAlternativeOrder(int months)
    {
        if (_teamMgr == null || OutsourceTaskPool == null || !ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem)) return 0;
        // One team can surrender only one overlapping job. Fixed wages do not reduce its contribution.
        var teams = _teamMgr.Teams.Where(t => t.CurrentContract == null).Take(2).ToArray();
        if (teams.Length != 1) return 0;
        foreach (var task in OutsourceTaskPool.Where(t => !t.Accepted && t.Duration <= months).OrderByDescending(t => t.Reward))
        {
            var q = PreviewOutsourceDelivery(teams[0], task);
            if (q.DisabledReason == null) return (long)Math.Max(0, q.Payment);
        }
        return 0;
    }

    private IEnumerable<EcoCostOffer> EcoStaffOptions(string business, ExecutiveFunds funds, EcoCostOffer contract)
    {
        var domain = business switch {
            "language" => TalentMarketDomain.Languages,
            "chip" or "factory" => TalentMarketDomain.Hardware,
            "engine" => TalentMarketDomain.Software,
            "server" or "os" => TalentMarketDomain.Systems,
            _ => TalentMarketDomain.Games
        };
        var policy = GroupPolicy;
        int months = contract?.Deadline ?? 6;
        int staff = _empMgr.Employees.Count;
        long payroll = (long)Math.Ceiling(_empMgr.Employees.Select(B11RegularEmployeeCost).DefaultIfEmpty().Average());
        long desk = (long)Math.Ceiling((funds.Premises + funds.Systems) / Math.Max(1, staff));
        long lost = EcoAlternativeOrder(months);
        EcoCostOffer hq = new("hq", "hq", HomeRegion, 0, 0, 0, months, null) {
            Payroll = payroll * months, Office = desk * months, LostOrders = lost,
            Reason = staff > 0 ? "preview" : "capacity", RiskPct = staff > 0 ? 5 : 100
        };
        bool assigned = false;
        if (business == "rd" && !IndustryProjectWorkBlocked && ProducerTeam() is {} free && free.CurrentContract == null)
        {
            foreach (var project in _devMgr.Projects.Where(p => !p.IsReleased && !p.IsCancelledAfterProto &&
                GameDevManager.ProductionTeam(p) == null && (p.Phase == DevPhase.Planning || GameDevManager.CanChangeCrew(p))))
            {
                assigned = true;
                string key = project.ExistingDesktopId ?? $"legacy:{_devMgr.Projects.ToList().IndexOf(project)}";
                var active = free.Members.Where(GameDevManager.WorkingThisMonth).ToArray();
                yield return hq with { Id = $"dispatch:{key}:{free.DesktopId}:{project.Phase}", Reason = "",
                    Detail = project.Name + " · " + free.Name, Payroll = (long)Math.Ceiling(active.Sum(B11RegularEmployeeCost) * months),
                    Office = desk * active.Length * months,
                    Execute = () => GameDevManager.ProductionTeam(project) == null && _devMgr.CanTakeProject(free) &&
                        free.CurrentContract == null && free.Members.Any(GameDevManager.WorkingThisMonth) &&
                        !IndustryTeamOnAuditContract(free) && !IndustryProjectWorkBlocked &&
                        (project.Phase == DevPhase.Planning ? _devMgr.StartDevelopment(project, free) : _devMgr.HandOverProject(project, free)) };
            }
        }
        if (!assigned && business != "language") yield return hq;
        EcoHireQuote Candidate(string area)
        {
            var bids = EcoHireQuotes(area, domain, policy.WagePremiumPct);
            return (policy.TalentMode switch {
                1 => bids.OrderByDescending(x => x.Rank),
                2 => bids.OrderBy(x => x.Rank),
                _ => bids.OrderBy(x => x.Salary)
            }).ThenBy(x => x.ApplicantId).FirstOrDefault();
        }
        EcoCostOffer Hire(string area, string name, bool remote, bool branch, long seat)
        {
            var bid = Candidate(area);
            string place = EconomicRegionCatalog.IsActive(area) ? EconomicRegionCatalog.Label(area) : area;
            if (bid == null) return new(name + area, name, place, 0, 0, 0, months, null) { Reason = "capacity", RiskPct = 100 };
            long fee = bid.Fees;
            long salary = bid.Salary + (long)Math.Ceiling(F19SocialInsurance(bid.Salary, bid.PoolRegion, GameMonth));
            return new($"{name}:{area}:{bid.ApplicantId}", name, $"{place} #{bid.ApplicantId}", fee, salary, 0, months,
                () => branch || remote ? TryEcoOfficeHire(area, bid, remote, out _) : TryEcoHire(bid)) {
                Payroll = salary * months, Training = fee + bid.Benefits + payroll / 4, Office = seat * months,
                JoiningBonus = bid.Benefits,
                Reason = _res.Money < fee + bid.Benefits + bid.Salary ? "cash" : "",
                Overseas = branch || remote, Recurring = true, RiskPct = Math.Clamp(100 - bid.Attraction, 5, 95),
                Source = bid.WageSource + "|" + bid.BenefitSource
            };
        }
        if (business == "language")
        {
            yield return Hire(HomeEconomy ?? HomeRegion, "professional", false, false, desk);
            yield break;
        }
        yield return Hire(HomeEconomy ?? HomeRegion, "hire", false, false, desk);
        foreach (var o in EcoOfficeOptions())
        {
            string name = o.Area switch { "NA" => "na", "IND" => "ind", _ => "office" };
            string openName = name == "office" ? "open" : name + "New";
            string id = name == "office" ? "office:" + o.Area : name;
            string place = name == "office" ? EconomicRegionCatalog.Label(o.Region) : o.Area;
            string source = o.WageSource + "|eco.office.rent." + o.RentSource;
            long seat = (long)Math.Ceiling(o.Monthly / o.Seats);
            int time = (int)Math.Ceiling(months / Math.Clamp(o.Collaboration, .25, 1));
            var workers = _empMgr.Employees.Where(e => Industry.OfficeNetwork?.Staff.GetValueOrDefault(e.Id) is { Remote: false } p && p.Area == o.Area);
            long wage = (long)Math.Ceiling(workers.Select(B11RegularEmployeeCost).DefaultIfEmpty().Average());
            yield return new EcoCostOffer(id, name, place, 0, 0, 0, time, null) {
                Payroll = wage * time, Office = seat * time, Overseas = true, Source = source,
                RiskPct = o.Staff > 0 ? Math.Min(100, 10 + 10 * (time - months)) : 100,
                Reason = o.Open && o.Staff > 0 ? "preview" : "capacity"
            };
            if (o.Open && o.Staff + o.Pending < o.Seats) yield return Hire(o.Area, "hire", false, true, seat);
            long setup = (long)o.Setup, rent = (long)o.Monthly;
            yield return new EcoCostOffer(id + "New", openName, place, setup, rent, 0, time,
                () => TryOpenEcoOffice(o, out _)) {
                Office = rent * time, OfficeSetup = setup, Overseas = true, Recurring = true, Source = source, RiskPct = 100,
                Reason = o.CanOpen ? "" : o.Reason == "cash" ? "cash" : "unavailable"
            };
            yield return Hire(o.Area, "remote", true, false, 0);
        }
    }
}
