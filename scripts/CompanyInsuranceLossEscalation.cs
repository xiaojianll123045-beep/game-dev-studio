using System;
using System.Collections.Generic;
using System.Linq;

public sealed record InsuranceFireFollowup(int Site, int Room);

public partial class IndustryCampaignData
{
    public Dictionary<string, InsuranceFireFollowup> PendingFireMitigation { get; set; } = new();
}

public partial class GameManager
{
    private void AdvanceLossEscalation()
    {
        if (!HasIndustryCampaign) return;
        var rules = InsuranceRiskData.Current;
        foreach (var (id, where) in Industry.PendingFireMitigation.ToArray())
        {
            var site = Estate.Sites().FirstOrDefault(s => s.Id == where.Site && s.Available);
            var room = site?.Facts.Rooms.FirstOrDefault(r => r.Id == where.Room);
            if (room == null || InsuredRoomFire(site, room) || !_insurance.Incidents.TryGetValue(id, out var incident) ||
                BusinessDay - incident.Facts.Day > rules.MitigationGraceDays + rules.MitigationMaxDays)
            {
                Industry.PendingFireMitigation.Remove(id);
                continue;
            }
            var original = incident.Facts.Lines[0];
            PostMitigationDay(incident.Facts, original.ObjectId, original.Kind, original.Amount, incident.Policies, incident.Coverage);
        }
        if (_computers == null) return;
        foreach (var asset in Computers.Seats.Values.Select(s => s.Active).Concat(Computers.Hosts.Values).Where(a =>
            a is { Broken: true, Disposed: false, Owner: null, InsuranceFailure.Day: not null }).DistinctBy(a => a.Id))
        {
            var origin = asset.InsuranceFailure;
            if (origin.Month is not int month || RepairPrice(asset) is not (> 0 and <= 1e12)) continue;
            var facts = new InsuranceOccurrence(origin.Id, origin.SiteId, null, month, origin.Day.Value, "breakdown", false, false, false, []);
            PostMitigationDay(facts, FormattableString.Invariant($"computer/{asset.Id}"), "computer", (decimal)RepairPrice(asset), origin.Policies, origin.Coverage);
        }
    }

    private void PostMitigationDay(InsuranceOccurrence facts, string objectId, string kind, decimal baseLoss,
        string[] policies, Dictionary<string, InsuranceQuote> coverage)
    {
        var rules = InsuranceRiskData.Current;
        int late = BusinessDay - facts.Day - rules.MitigationGraceDays;
        if (late <= 0 || late > rules.MitigationMaxDays) return;
        string dayKey = FormattableString.Invariant($"mitigation/{BusinessDay}"), voucher = facts.Id + "/" + dayKey;
        bool hasParent = _insurance.Incidents.TryGetValue(facts.Id, out var parent);
        if (hasParent && (parent.Facts.Lines.Any(l => l.Id == voucher) || _insurance.Incidents.ContainsKey(facts.Id + "/voucher/" + dayKey))) return;
        decimal charge = decimal.Round(baseLoss * rules.MitigationDailyRate, 2);
        if (charge <= 0) return;
        bool settled = PayCampusExpense((double)charge, "maintenance", voucher, out double debit) && debit > 0;
        decimal incurred = settled ? decimal.Round((decimal)debit, 2) : charge;
        if (incurred <= 0) return;
        string evidence = settled ? voucher : voucher + "/payable";
        var line = new InsuranceLossLine(voucher, objectId, kind, incurred, incurred, evidence, voucher);
        bool recorded = hasParent ? RecordInsuranceSupplement(facts.Id, dayKey, [line]) :
            AcceptInsuranceOccurrence(facts with { Lines = [line] }, null, policies, coverage);
        if (recorded && !settled) Empire.Arrears += (double)incurred;
    }
}
