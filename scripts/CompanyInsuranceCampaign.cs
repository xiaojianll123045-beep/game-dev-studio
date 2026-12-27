using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

public partial class GameManager
{
    private CompanyInsuranceBook _insurance = new();
    private int _insuranceRevision;
    private static readonly InsuranceSite GarageInsuranceSite = new("studio", "", false, false, false);
    partial void AddConstructionInsuranceSites(Dictionary<string, InsuranceSite> sites);
    partial void AddComputerInsuranceSites(Dictionary<string, InsuranceSite> sites);

    private IEnumerable<InsuranceSite> InsurableSites()
    {
        var sites = new Dictionary<string, InsuranceSite>(_insurance.Sites);
        sites.TryAdd("studio", GarageInsuranceSite);
        foreach (var retired in _insurance.RetiredSites) sites.Remove(retired);
        AddConstructionInsuranceSites(sites);
        AddComputerInsuranceSites(sites);
        AddCompanyEquipmentInsuranceSites(sites);
        return sites.Values.OrderBy(site => site.Id, StringComparer.Ordinal);
    }

    internal void UpdateInsuranceSite(string siteId, string displayName, bool fireProtection, bool security, bool openNotice)
    {
        if (string.IsNullOrWhiteSpace(siteId)) throw new ArgumentException(nameof(siteId));
        var snapshot = new InsuranceSite(siteId, displayName, fireProtection, security, openNotice);
        _insurance.RetiredSites.Remove(siteId);
        if (_insurance.Sites.GetValueOrDefault(siteId) == snapshot) return;
        _insurance.Sites[siteId] = snapshot;
        _insuranceRevision++;
    }

    internal void RetireInsuranceSite(string siteId)
    {
        if (string.IsNullOrWhiteSpace(siteId) || !_insurance.RetiredSites.Add(siteId)) return;
        _insurance.Sites.Remove(siteId);
        _insuranceRevision++;
    }

    // For scheduled incidents the producer calls this when the exposure is irrevocably locked.
    internal bool LockInsuranceExposure(string eventId, string siteId)
    {
        if (string.IsNullOrWhiteSpace(eventId) || string.IsNullOrWhiteSpace(siteId)) return false;
        if (_insurance.Incidents.TryGetValue(eventId, out var done)) return done.Facts.SiteId == siteId;
        if (_insurance.Locks.TryGetValue(eventId, out var existing)) return existing.SiteId == siteId;
        _insurance.Locks.Add(eventId, new(siteId, BusinessDay, EffectiveInsurance(siteId, GameMonth, BusinessDay))
        { Coverage = FreezeInsuranceQuotes(EffectiveInsurance(siteId, GameMonth, BusinessDay), BusinessDay) });
        return true;
    }

    private string[] EffectiveInsurance(string site, int month, int day)
    {
        if (day == BusinessDay) AdvanceBlanketLocations();
        return _insurance.Policies.Values.Where(p => p.Effective(month, day) &&
            (p.Signed.Site.Id == site || p.Signed.Site.Id == CompanyInsuranceSiteId && p.DeclaredLocations.ContainsKey(site)))
            .OrderBy(p => p.Signed.Site.Id == CompanyInsuranceSiteId).ThenBy(p => p.Id, StringComparer.Ordinal).Select(p => p.Id).ToArray();
    }

    internal bool RecordInsuranceIncident(InsuranceOccurrence occurrence) => AcceptInsuranceOccurrence(occurrence, null);

    // Later invoices belong to the original occurrence and share its cover and deductible.
    internal bool RecordInsuranceSupplement(string parentId, string voucherId, InsuranceLossLine[] lines)
    {
        if (string.IsNullOrWhiteSpace(parentId) || string.IsNullOrWhiteSpace(voucherId) ||
            !_insurance.Incidents.TryGetValue(parentId, out var parent) || parent.ParentId != null) return false;
        return AcceptInsuranceOccurrence(parent.Facts with { Id = parentId + "/voucher/" + voucherId, Lines = lines }, parentId);
    }

    private bool AcceptInsuranceOccurrence(InsuranceOccurrence occurrence, string parentId, string[] frozenPolicies = null, Dictionary<string,InsuranceQuote> frozenCoverage = null)
    {
        if (occurrence?.Lines == null || occurrence.Lines.Length == 0 || string.IsNullOrWhiteSpace(occurrence.Id) ||
            string.IsNullOrWhiteSpace(occurrence.SiteId) || occurrence.Month < 0 || occurrence.Day < 1 ||
            occurrence.Peril is not ("fire" or "theft" or "natural_disaster" or "breakdown" or "workplace_injury") ||
            occurrence.Lines.Any(l => l == null || string.IsNullOrWhiteSpace(l.Id) || string.IsNullOrWhiteSpace(l.ObjectId) ||
                string.IsNullOrWhiteSpace(l.EvidenceId) || l.Kind is not ("property" or "computer" or "cash" or "interruption" or "employee_injury") ||
                l.Amount <= 0 || l.Amount > 1_000_000_000_000m || l.Amount != decimal.Round(l.Amount, 2) ||
                l.AvoidableIncrease > 0 && string.IsNullOrWhiteSpace(l.AggravationEvidenceId) ||
                l.AvoidableIncrease < 0 || l.AvoidableIncrease > l.Amount || l.AvoidableIncrease != decimal.Round(l.AvoidableIncrease, 2)) ||
            occurrence.Lines.DistinctBy(l => l.Id).Count() != occurrence.Lines.Length ||
            occurrence.Lines.DistinctBy(l => (l.EvidenceId, l.ObjectId, l.Kind)).Count() != occurrence.Lines.Length) return false;
        var facts = occurrence with { Lines = occurrence.Lines.OrderBy(l => l.Id, StringComparer.Ordinal).ToArray() };
        if (_insurance.Incidents.TryGetValue(facts.Id, out var prior))
            return prior.ParentId == parentId && (facts with { Lines = prior.Facts.Lines }) == prior.Facts && facts.Lines.SequenceEqual(prior.Facts.Lines);
        if (parentId != null)
        {
            var family = _insurance.Incidents.Values.Where(i => i.AccidentId == parentId).SelectMany(i => i.Facts.Lines).ToArray();
            if (facts.Lines.Any(l => family.Any(old => old.Id == l.Id ||
                (old.EvidenceId, old.ObjectId, old.Kind) == (l.EvidenceId, l.ObjectId, l.Kind)))) return false;
            _insurance.Incidents.Add(facts.Id, new(facts, _insurance.Incidents[parentId].Policies, parentId) { RecordedDay = BusinessDay, LapsedPolicies = _insurance.Incidents[parentId].LapsedPolicies, Coverage = _insurance.Incidents[parentId].Coverage });
            InsuranceMemo("incident", facts.Id, null);
            return true;
        }
        // A delayed producer must have frozen cover before exposing the loss. An ordinary synchronous
        // handoff can occur during month close, when GameMonth still names the service period.
        if (facts.Day > BusinessDay || facts.Month > GameMonth ||
            (facts.Day != BusinessDay || facts.Month != GameMonth) && frozenPolicies == null && !_insurance.Locks.ContainsKey(facts.Id)) return false;
        string[] policies = frozenPolicies ?? EffectiveInsurance(facts.SiteId, facts.Month, facts.Day);
        if (_insurance.Locks.TryGetValue(facts.Id, out var exposure))
        {
            if (exposure.SiteId != facts.SiteId || exposure.Day > facts.Day) return false;
            policies = policies.Intersect(exposure.Policies).ToArray();
        }
        string[] lapse = InsuranceLapsesAtOccurrence(facts, policies);
        _insurance.Incidents.Add(facts.Id, new(facts, policies) { RecordedDay = BusinessDay, LapsedPolicies = lapse,
            Coverage = frozenCoverage ?? exposure?.Coverage ?? FreezeInsuranceQuotes(policies, facts.Day) });
        _insurance.Locks.Remove(facts.Id);
        InsuranceMemo("incident", facts.Id, null);
        return true;
    }

    private string BindInsurance(InsuranceQuote shown, string insurer = null, bool autoRenew = false)
    {
        if (shown == null || ModDecisionReadOnly || !ValidInsuranceAmounts(shown.Limit, shown.Deductible)) return "changed";
        int quoteMonth = _calendar.MonthOf(BusinessDay);
        var current = InsuranceOptions().FirstOrDefault(r => r.InsurerId == (insurer ?? InsuranceRules.Current.InsurerId));
        var product = current?.Products.FirstOrDefault(p => p.Id == shown.Product.Id);
        var site = InsuranceOfferSites().FirstOrDefault(s => s.Id == shown.Site.Id);
        if (product == null || site == null) return "changed";
        var quote = CurrentInsuranceQuote(product, site, shown.Limit, shown.Deductible, quoteMonth, BusinessDay, current)
            with { AutomaticDeclaration = shown.AutomaticDeclaration };
        if (!EquivalentInsuranceQuote(quote, shown)) return "changed";
        if (quoteMonth < _insurance.BlacklistedUntilMonth) return "blacklist";
        if (_insurance.Policies.Values.Any(p => p.Signed.Site.Id == site.Id && p.Signed.Product.Id == product.Id &&
            p.Effective(quoteMonth, BusinessDay))) return "active";
        string id = $"POL-{_insurance.Policies.Count + 1:D6}";
        string posting = _res.PostInsurancePremium(quote.Premium, id);
        if (posting != null) return posting;
        int endMonth = quoteMonth + current.TermMonths;
        int offset = Math.Clamp(BusinessDay - _calendar.Start(quoteMonth), 1, _calendar.MonthLength(endMonth));
        int endDay = _calendar.Start(endMonth) + offset;
        var locations = site.Id == CompanyInsuranceSiteId ? InsurableSites().ToDictionary(s => s.Id, StringComparer.Ordinal)
            : new Dictionary<string,InsuranceSite>(StringComparer.Ordinal) { [site.Id] = site };
        _insurance.Policies.Add(id, new(id, current.InsurerId, IndustryEconomicHistory.Player, current, quote, endMonth + (offset > 1 ? 1 : 0), endDay)
            { AutoRenew = autoRenew, DeclaredLocations = locations });
        _insuranceRevision++;
        return "bound";
    }

    private void FileInsuranceClaim(string eventId, string policyId, bool fabricate)
    {
        if (!_insurance.Incidents.TryGetValue(eventId, out var incident) || IsMitigationOnly(incident) || !incident.Policies.Contains(policyId) ||
            _insurance.Filed(eventId, policyId)) return;
        decimal documented = incident.Facts.Lines.Sum(l => l.Amount);
        _insurance.Claims.Add(new() { PolicyId = policyId, IncidentId = eventId, FiledDay = BusinessDay,
            DeclaredLoss = documented + (fabricate ? Math.Max(1, decimal.Ceiling(documented / 10)) : 0) });
        _insuranceRevision++;
    }

    private void AdvanceInsuranceClaims()
    {
        AdvanceBlanketLocations();
        TrackInsuranceSafeguards();
        AdvanceLossEscalation();
        AdvanceInsuranceRenewals();
        AdvanceAutomaticInsuranceClaims();
        foreach (var claim in _insurance.Claims.Where(c => c.Status == "payable" || c.Status == "submitted" && c.FiledDay < BusinessDay).ToArray())
        {
            var policy = _insurance.Policies[claim.PolicyId];
            if (claim.Status == "submitted")
            {
                _insurance.Review(claim, _insurance.Incidents[claim.IncidentId], policy, BusinessDay);
                bool fraud = claim.Reasons.Contains("fraud");
                if (fraud || claim.Reasons.Contains("disclosure"))
                {
                    policy.VoidReason ??= fraud ? "fraud" : "disclosure";
                    policy.VoidDay ??= BusinessDay;
                    if (fraud && _insurance.SanctionedIncidents.Add(_insurance.Incidents[claim.IncidentId].AccidentId))
                    {
                        _insurance.BlacklistedUntilMonth = Math.Max(_insurance.BlacklistedUntilMonth, GameMonth + policy.Terms.BlacklistMonths);
                        _devMgr.PublisherReputation = Math.Max(0, _devMgr.PublisherReputation - policy.Terms.ReputationPenalty);
                        _devMgr.PlayerTrust = Math.Max(0, _devMgr.PlayerTrust - policy.Terms.ReputationPenalty);
                    }
                }
                InsuranceMemo(claim.Status, claim.IncidentId, policy.Id);
            }
            if (claim.Status != "payable") continue;
            decimal credited = _res.CreditInsurance(claim.Award - claim.Paid, claim.Reference);
            if (credited <= 0) continue;
            claim.Paid += credited;
            _insuranceRevision++;
            if (claim.Paid < claim.Award) continue;
            claim.Status = "paid";
            InsuranceMemo("paid", claim.IncidentId, policy.Id);
        }
    }

    // Match the producer's daily evidence, not every loss that happens to be fully excluded.
    private static bool IsMitigationLine(InsuranceLossLine line) =>
        line.AvoidableIncrease == line.Amount && line.AggravationEvidenceId == line.Id &&
        line.Id.Contains("/mitigation/", StringComparison.Ordinal);

    private static bool IsMitigationOnly(InsuranceIncident incident) =>
        incident.Facts.Lines.Length > 0 && incident.Facts.Lines.All(IsMitigationLine);

    private static bool HideMitigationReport(string kind, InsuranceIncident incident) =>
        kind != "paid" && IsMitigationOnly(incident);

    private void InsuranceMemo(string kind, string incidentId, string policyId)
    {
        _insuranceRevision++;
        if (HideMitigationReport(kind, _insurance.Incidents[incidentId])) return;
        var memo = new InsuranceMemoEntry(BusinessDay, _res.Money, kind, incidentId, policyId);
        _insurance.Memos.Add(memo);
        QueueStudioReport("insurance", kind, GameMonth, System.Text.Json.JsonSerializer.Serialize(new[] { incidentId, policyId }),
            InsuranceName(kind), InsuranceMemoText(memo), kind == "denied" ? Theme.Warning : DeskTeal);
    }

    private IEnumerable<ResourceManager.CashEntry> InsuranceLedgerMemos() => _insurance.Memos
        .Where(m => m.Kind != "paid" && _insurance.Incidents.TryGetValue(m.IncidentId, out var incident) && !HideMitigationReport(m.Kind, incident))
        .Select(m => new ResourceManager.CashEntry(m.Day, 0, m.Balance, "insurance_note", InsuranceMemoText(m)));

    private string InsuranceIncidentLabel(InsuranceOccurrence facts) => string.Join(" · ",
        InsuranceName(facts.Peril), InsuranceLocationName(facts.SiteId), InsuranceDay(facts.Day));

    private string InsuranceClaimLabel(string policyId, InsuranceOccurrence facts) =>
        Loc.TrF("insurance.memo.detail", policyId, InsuranceIncidentLabel(facts));

    private string InsuranceMemoText(InsuranceMemoEntry memo)
    {
        var incident = _insurance.Incidents[memo.IncidentId];
        var facts = incident.Facts;
        if (memo.PolicyId == null)
        {
            string description = Loc.TrF("insurance.memo.incident", InsuranceDay(facts.Day), InsuranceLocationName(facts.SiteId),
                InsuranceName(facts.Peril), facts.Lines.Sum(l => l.Amount));
            return incident.Policies.Length == 0
                ? Loc.TrF("insurance.memo.detail", description, Loc.Tr("insurance.claim.no_policy")) : description;
        }
        var claim = _insurance.Claims.FirstOrDefault(c => c.PolicyId == memo.PolicyId && c.IncidentId == facts.Id);
        string result = Loc.TrF("insurance.memo.claim", InsuranceClaimLabel(memo.PolicyId, facts), InsuranceName(memo.Kind),
            (memo.Kind == "paid" ? claim?.Paid : claim?.Award) ?? 0m);
        return claim == null || claim.Reasons.Length == 0 ? result :
            Loc.TrF("insurance.memo.detail", result, string.Join(" / ", claim.Reasons.Select(InsuranceName)));
    }
}

internal sealed record InsuranceMemoEntry(int Day, float Balance, string Kind, string IncidentId, string PolicyId);

public partial class ResourceManager
{
    internal decimal CreditInsurance(decimal due, string reference)
    {
        if (due <= 0 || !float.IsFinite(Money)) return 0;
        if (_wallet.HasValue)
        {
            // Post the receipt to the exact wallet. Use the same decimal representation as the cash ledger.
            float posting = (float)due;
            decimal credited = decimal.Parse(posting.ToString("R", CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture);
            if (credited > due)
            {
                posting = MathF.BitDecrement(posting);
                credited = decimal.Parse(posting.ToString("R", CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture);
            }
            OpenMonthlyLedger();
            RecordCashChange(Money, "insurance_recovery", reference, posting: posting);
            MonthlyIncome += posting;
            return credited;
        }
        // Retain amounts the legacy binary32 wallet cannot credit without exceeding the award.
        float balance = (float)((double)Money + (double)due);
        if (!float.IsFinite(balance) || balance <= Money) return 0;
        double delta = Math.Round((double)balance - Money, 2, MidpointRounding.ToEven);
        if (delta > (double)due)
        {
            balance = MathF.BitDecrement(balance);
            delta = Math.Round((double)balance - Money, 2, MidpointRounding.ToEven);
        }
        if (delta <= 0 || delta > (double)due) return 0;
        OpenMonthlyLedger();
        float change = balance - Money;
        RecordCashChange(balance, "insurance_recovery", reference);
        MonthlyIncome += change;
        return (decimal)delta;
    }
}
