using System;
using System.Globalization;
using System.Linq;

// Saved on the title only while the flood prevents operations. A written-down terminal
// can still interrupt business, so keep occurrence-time cover even without a property claim.
internal sealed record CampusFloodClosure(string EventId, string SiteId, int Room, int Month, int Day,
    bool Fire, bool Security, bool Operating, string[] Policies, System.Collections.Generic.Dictionary<string,InsuranceQuote> Coverage = null);

public partial class GameManager
{
    // One draw per region-month, independent of campus size, policies and room iteration.
    private CampusFloodClosure AdvanceCampusFlood(CampusTitle site)
    {
        var risk = InsuranceRiskData.Current;
        int returnMonths = risk.FloodMonths(site.Region);
        if (!site.Available || RivalDraw(MarketRivals.Seed, GameMonth, "campus/flood/" + site.Region, returnMonths) != 0)
            return null;
        // Model a single building evacuated for electrical inspection. Only an occupied,
        // wholly company-operated building with equipment at or below grade is exposed.
        if (site.LetLevels.Count != 0 || site.Facts.Floors.Select(f => f.Building).Distinct().Count() != 1 ||
            site.Facts.Rooms.Any(r => r.Staffed && !site.Usable(r))) return null;
        var lowFloors = site.Facts.Floors.Where(f => f.Storey <= 0).Select(f => f.Id).ToHashSet();
        var rooms = site.Facts.Rooms.Where(r => lowFloors.Contains(r.Level) && r.Staffed && r.Capacity > 0).ToDictionary(r => r.Id);
        var targets = site.Layout.Terminals.Where(t => rooms.ContainsKey(t.Space) && t.Kind is
            ("debug_terminal" or "build_rack" or "pen_display" or "projector" or "tv" or "printer" or "copier" or "synth" or "devkit" or "debugkit"))
            .OrderBy(t => t.Space).ThenBy(t => t.Kind, StringComparer.Ordinal).ThenBy(t => t.Tier).ToArray();
        if (targets.Length == 0 || site.Losses.Any(l => l.Month == GameMonth && l.Kind == "natural_disaster")) return null;
        string siteId = InsuranceCampusId(site.Id);
        var terminal = targets[RivalDraw(MarketRivals.Seed, GameMonth, siteId + "/flood/terminal", targets.Length)];
        var room = rooms[terminal.Space];
        string eventId = ConstructionInsuranceEventId(site.Id, room.Id, GameMonth, "natural_disaster");
        var policies = EffectiveInsurance(siteId, GameMonth, BusinessDay);
        var closure = new CampusFloodClosure(eventId, siteId, room.Id, GameMonth, BusinessDay,
            InsuredRoomFire(site, room), InsuredRoomSecurity(room),
            Estate.Floors.Any(f => f.TitleId == site.Id && CampusStaffAt(WorkplaceCampus(f)) > 0),
            policies, FreezeInsuranceQuotes(policies, BusinessDay));
        var plan = site.Layout.Copy();
        plan.Terminals.Remove(terminal);
        if (terminal.Count > 1) plan.Terminals.Add(terminal with { Count = terminal.Count - 1 });
        string batch = Batch($"t/{terminal.Space}/{terminal.Kind}/{terminal.Tier}");
        double TerminalBook() => site.Assets.Where(a => a.Key.StartsWith(batch, StringComparison.Ordinal)).Sum(a => a.Value.Book(GameMonth));
        double before = TerminalBook();
        // Existing towers may no longer pass current plan checks. Only commit a pure write-off.
        try
        {
            if (SubmitConstructionCore(site, site.Layout, plan, true, null, 1) != 0) return null;
        }
        catch (CampusPlanError) { return null; }
        SubmitConstructionCore(site, site.Layout, plan, false, null, 1);
        var loss = new CampusLoss(GameMonth, site.Id, room.Id, "natural_disaster", terminal.Kind, Math.Max(0, before - TerminalBook()));
        site.Losses.Add(loss);
        ReportConstructionLoss(loss);
        ShowToast(InsuranceName("natural_disaster"),
            Loc.TrF("insurance.notice.flood", CampusRegionName(site.Region), site.Id, room.Id), Theme.Warning);
        return closure;
    }

    private bool PayCampusExpense(double charge, string category, string detail, out double debit)
    {
        debit = 0;
        if (!double.IsFinite(charge) || charge < 0 || GovernanceCash < charge) return false;
        int revision = _res.CashbookRevision;
        if (!_res.SpendMoney((float)charge, category, detail)) return false;
        if (_res.CashbookRevision != revision && _res.Cashbook[^1] is { Amount: < 0 } posting &&
            posting.Category == category && posting.Detail == detail) debit = -(double)posting.Amount;
        return true;
    }

    private bool PayCampusClosureExpense(CampusTitle site, CampusFloodClosure closure, double charge, string category, out double debit)
    {
        if (closure == null || !closure.Operating || site.Work != 1 || site.Start != closure.Month || closure.SiteId != InsuranceCampusId(site.Id) ||
            !(category == "rent" && site.Layout.HostLease != null && GameMonth == closure.Month + 1 ||
              category == "construction" && GameMonth == closure.Month)) return PayCampusExpense(charge, category, null, out debit);
        debit = 0;

        string voucher = closure.EventId + (category == "rent" ? "/idle-lease" : "/expedite");
        if (_insurance.Incidents.TryGetValue(closure.EventId, out var parent) &&
            (parent.Facts.Lines.Any(l => l.EvidenceId == voucher) ||
             _insurance.Incidents.ContainsKey(closure.EventId + "/voucher/" + category))) return true;
        if (!PayCampusExpense(charge, category, voucher, out debit)) return false;
        if (debit <= 0 || debit > 1e12) return true;
        // Exact wallets post the round-trip float amount. Legacy receipts carry the float balance delta.
        var posting = _res.Cashbook[^1];
        decimal spent = posting.ExactBalance == null ? (decimal)debit :
            decimal.Parse(OpeningAmount.FromFloat(-posting.Amount).ToString(), CultureInfo.InvariantCulture);
        decimal paid = decimal.Floor(spent * 100) / 100;
        if (paid == 0) return true;
        var line = new InsuranceLossLine(voucher, closure.SiteId, "interruption", paid, 0, voucher);
        if (_insurance.Incidents.ContainsKey(closure.EventId))
            RecordInsuranceSupplement(closure.EventId, category, [line]);
        else
            AcceptInsuranceOccurrence(new(closure.EventId, closure.SiteId, FormattableString.Invariant($"room/{closure.Room}"),
                closure.Month, closure.Day, "natural_disaster", closure.Fire, closure.Security, false, [line]), null, closure.Policies, closure.Coverage);
        return true;
    }
}
