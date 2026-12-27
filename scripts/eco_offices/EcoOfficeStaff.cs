using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void PruneEcoOfficeOffers(EcoOfficeBook book)
    {
        foreach (long id in book.Offers.Keys.Where(id => !EcoHireLive(id)).ToArray()) book.Offers.Remove(id);
    }

    internal bool TryEcoOfficeHire(string area, EcoHireQuote quote, bool remote, out string reason)
    {
        reason = "invalid";
        if (!HasIndustryCampaign || quote == null || quote.Region != area || !OfficeAreas.Contains(area) ||
            quote.PoolRegion != OfficeRegion(area) || quote.ApplicantId <= 0) return false;
        if (_gameOver) { reason = "unavailable"; return false; }
        if (EcoHireLive(quote.ApplicantId)) { reason = "pending"; return false; }
        var book = Industry.OfficeNetwork ?? new EcoOfficeBook();
        PruneEcoOfficeOffers(book);
        if (!remote) {
            if (!book.Offices.TryGetValue(area, out var lease)) { reason = "closed"; return false; }
            if (book.Staff.Values.Concat(book.Offers.Values).Count(p => !p.Remote && p.Area == area) >= lease.Seats)
                { reason = "full"; return false; }
        }
        if (_res.Money < (long)quote.Salary + quote.Fees + quote.Benefits) { reason = "cash"; return false; }
        if (!TryEcoHire(quote)) { reason = "stale"; return false; }
        book.Offers.Add(quote.ApplicantId, new(area, remote));
        Industry.OfficeNetwork = book;
        reason = "";
        return true;
    }

    internal bool EcoOfficeHasOffer(long applicantId) => applicantId > 0 && HasIndustryCampaign &&
        Industry.OfficeNetwork?.Offers.ContainsKey(applicantId) == true;

    private void EcoOfficeOnHire(Employee employee, long applicantId)
    {
        if (Industry.OfficeNetwork is not {} book || !book.Offers.Remove(applicantId, out var posting)) return;
        book.Staff[employee.Id] = posting;
        WorkplaceInventoryChanged();
    }

    private EcoPosting OfficePosting(int id) => HasIndustryCampaign ? Industry.OfficeNetwork?.Staff.GetValueOrDefault(id) : null;
    internal string EcoOfficeEmployeeRegion(int employeeId) => OfficePosting(employeeId) is {} p ? OfficeRegion(p.Area) : null;

    internal IEnumerable<(string Region,int Count)> EcoOfficeEmployment()
    {
        if (_empMgr != null)
            foreach (var g in _empMgr.Employees.GroupBy(TalentWorkRegion)) yield return (g.Key, g.Count());
        foreach (var d in Empire.Divisions)
            foreach (var (site,count) in WorkplaceDivisionSplit(d))
                yield return (site == 0 ? d.Hub ?? HomeRegion : WorkRegion(site), count);
    }

    // These keys only exist in the collaboration index, never in the campus inventory.
    private const int OfficeLinkBase = int.MinValue + 1;
    private int OfficeTeamSite(int id, WorkplaceAssignment a) => OfficePosting(id) is {} p
        ? OfficeLinkBase + Array.IndexOf(OfficeAreas, p.Area) : a.Campus;
    private static bool OfficeTeamKey(int site) => site >= OfficeLinkBase && site < OfficeLinkBase + OfficeAreas.Length;
    private string OfficeTeamRegion(int site) => OfficeTeamKey(site)
        ? OfficeRegion(OfficeAreas[site - OfficeLinkBase]) : WorkRegion(site);
    private double OfficeLink(string first, string second) => first == second ? CR.ParkConnectivity : CR.RemoteConnectivity;
    private double OfficeWorkRate(int id, WorkplaceAssignment a, EcoPosting posting)
    {
        int site = OfficeTeamSite(id, a);
        double link = a.Team != null && _workTeamSites.TryGetValue(a.Team, out var peers) && peers.Values.Sum() > 1
            ? peers.Sum(pair => pair.Value * WorkplaceLink(site, pair.Key)) / peers.Values.Sum()
            : OfficeLink(OfficeRegion(posting.Area), HomeRegion);
        return link * (posting.Remote ? WorkRules.Value.HomeCommunication : 1);
    }
}
