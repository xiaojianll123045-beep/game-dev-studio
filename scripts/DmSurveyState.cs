using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class DmSurveyState : IJsonOnDeserialized
{
    public int LastClosedMonth { get; set; } = -1;
    public Dictionary<string, DmSurveyDepartment> Departments { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmSurveyContract> Contracts { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmSurveyReport> Reports { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmSurveyListing> Listings { get; set; } = new(StringComparer.Ordinal);
    public List<DmSurveyGrant> Grants { get; set; } = [];
    public List<DmSurveySample> RecentSamples { get; set; } = [];
    public Dictionary<string, DmUnitSurveyResponse> CheckoutResponses { get; set; } = new(StringComparer.Ordinal);
    public long CheckoutResponseSequence { get; set; }
    public List<DmUnitSurveyContact> CheckoutContacts { get; set; } = [];
    public Dictionary<string, DmSurveyLedgerEntry> Ledger { get; set; } = new(StringComparer.Ordinal);

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (LastClosedMonth < -1 || Departments == null || Contracts == null || Reports == null || Listings == null || Grants == null || Ledger == null || RecentSamples == null ||
            Departments.Any(x => x.Value == null || x.Value.Plan == null || x.Value.InternalSamples == null) ||
            Reports.Any(x => x.Value?.View?.Id != x.Key || x.Value.Samples == null) ||
            Listings.Any(x => x.Value?.Id != x.Key || x.Value.Price <= 0 || !Reports.ContainsKey(x.Value.ReportId)) ||
            Grants.Any(x => x == null || x.ReportId == null || !Reports.ContainsKey(x.ReportId)) ||
            Ledger.Any(x => x.Value?.Id != x.Key || x.Value.ExternalCosts < 0 || x.Value.AcceptedPrice < 0 || x.Value.Penalty < 0 ||
                (decimal)x.Value.BuyerCash + x.Value.SupplierCash + x.Value.BuyerEscrow + x.Value.SupplierEscrow + x.Value.ExternalCosts != 0))
            throw new JsonException("Invalid survey market state");
        var escrowByPeriod = Ledger.Values.Where(x => x.Period >= 0).GroupBy(x => (x.ContractId, x.Period)).ToDictionary(
            g => g.Key, g => (Buyer: g.Sum(x => (decimal)x.BuyerEscrow), Supplier: g.Sum(x => (decimal)x.SupplierEscrow)));
        foreach (var (id, contract) in Contracts)
        {
            if (contract?.Id != id || contract.Periods == null || contract.Periods.Count == 0 || contract.Buyer == contract.Supplier ||
                contract.RequestedTerms == null || !Enum.IsDefined(contract.Status) ||
                contract.Periods.Where((p, i) => p == null || p.Index != i || p.Version < 1 || p.Terms == null ||
                    p.Samples == null || p.History == null || p.WorkLog == null || p.Reservations == null || !Enum.IsDefined(p.Status) ||
                    p.Escrow < 0 || p.Guarantee < 0 || p.DirectCost < 0 || p.ReportId != null && !Reports.ContainsKey(p.ReportId)).Any())
                throw new JsonException("Invalid survey contract state");
            foreach (var period in contract.Periods)
            {
                var balance = escrowByPeriod.GetValueOrDefault((id, period.Index));
                escrowByPeriod.Remove((id, period.Index));
                if (balance.Buyer != period.Escrow || balance.Supplier != period.Guarantee)
                    throw new JsonException("Unreconciled survey escrow");
            }
        }
        if (escrowByPeriod.Count != 0) throw new JsonException("Unknown survey period in ledger");
        if (!DmUnitSurveyConsent.Valid(this) || !DmUnitSurveyContacts.Valid(this))
            throw new JsonException("Invalid household checkout consent state");
    }
}

public sealed class DmSurveyDepartment
{
    public DmSurveyDepartmentPlan Plan { get; set; }
    public int SuccessfulPeriods { get; set; }
    public int FailedPeriods { get; set; }
    public bool Suspended { get; set; }
    public int? OpenedMonth { get; set; }
    public int? ClosedMonth { get; set; }
    public int? InternalCycle { get; set; }
    public int InternalLastMonth { get; set; } = -1;
    public DmSurveyWork InternalCompleted { get; set; }
    public List<DmSurveySample> InternalSamples { get; set; } = [];
    public Dictionary<string, DmSurveyDeviceChannel> DeviceChannels { get; set; } = new(StringComparer.Ordinal);
}

public sealed class DmSurveyContract
{
    public string Id { get; set; }
    public string Buyer { get; set; }
    public string Supplier { get; set; }
    public int QuoteVersion { get; set; }
    public DmSurveyContractStatus Status { get; set; }
    public bool BuyerConfirmed { get; set; }
    public bool SupplierConfirmed { get; set; }
    public bool AutoRenew { get; set; }
    public int RenewalCadence { get; set; }
    public long RenewalBudget { get; set; }
    public int RenewalEndMonth { get; set; }
    public List<DmSurveyPeriod> Periods { get; set; } = [];
    public DmSurveyTerms[] RequestedTerms { get; set; } = [];
    public bool SupplierRenewalConsent { get; set; }
}

public sealed class DmSurveyPeriod
{
    public int Index { get; set; }
    public int Version { get; set; } = 1;
    public DmSurveyTerms Terms { get; set; }
    public DmSurveyPeriodStatus Status { get; set; }
    public long Escrow { get; set; }
    public long Guarantee { get; set; }
    public long DirectCost { get; set; }
    public int LastWorkMonth { get; set; } = -1;
    public DmSurveyWork Completed { get; set; }
    public string ReportId { get; set; }
    public int? SubmittedMonth { get; set; }
    public int? SettledMonth { get; set; }
    public string Reason { get; set; }
    public DmSurveyWarning Warning { get; set; }
    public DmSurveyAmendment Amendment { get; set; }
    public DmSurveyAmendmentAuthority BuyerAuthority { get; set; }
    public DmSurveyAmendmentAuthority SupplierAuthority { get; set; }
    public List<DmSurveyVersion> History { get; set; } = [];
    public List<DmSurveyWorkEntry> WorkLog { get; set; } = [];
    public List<DmSurveySample> Samples { get; set; } = [];
    public Dictionary<int, DmSurveyWork> Reservations { get; set; } = [];
    public DmSurveyFrameAudit FrameAudit { get; set; }
    [JsonIgnore] internal bool Terminal => Status is DmSurveyPeriodStatus.Accepted or DmSurveyPeriodStatus.Refunded or DmSurveyPeriodStatus.Cancelled;
}

public sealed record DmSurveyWorkEntry(int Month, int Version, DmSurveyWork Hours, long DirectCost, int Captured, string Risk);
public sealed record DmSurveyVersion(int Version, int EffectiveMonth, DmSurveyTerms Terms, string ClearanceId,
    string BuyerAuthorization, string SupplierAuthorization);
public sealed class DmSurveyAmendment
{
    public string Id { get; set; }
    public int OldVersion { get; set; }
    public int NewVersion { get; set; }
    public int ExpiresMonth { get; set; }
    public DmSurveyTerms[] Candidates { get; set; }
    public int? BuyerCandidate { get; set; }
    public int? SupplierCandidate { get; set; }
    public string BuyerAuthorization { get; set; }
    public string SupplierAuthorization { get; set; }
    public string Result { get; set; }
}

public sealed record DmSurveyReport(DmSurveyReportView View, string Owner, bool Publishable, bool Resellable,
    bool Accepted, DmSurveySample[] Samples);
public sealed record DmSurveyListing(string Id, string ReportId, string Supplier, long Price, int ListedMonth, bool Resellable);
public sealed record DmSurveyGrant(string ReportId, string Company, string[] Departments, int GrantedMonth,
    int? RevokedMonth, bool CanResell, string SourceId);
