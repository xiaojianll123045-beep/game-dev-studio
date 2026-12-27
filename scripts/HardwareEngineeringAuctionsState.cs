using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public enum EquipmentBidResult { Pending, Outbid, NoSupply, Unfunded, Ineligible, Sanctioned, InTransit, Delivered, Installed }

public sealed class HardwareEquipmentBid
{
    public string Buyer { get; set; }
    // Buyer identifies the original bid and payment. Successor takes delivery after a settled acquisition.
    public string Successor { get; set; }
    public int InstalledLineId { get; set; }
    internal string Recipient => Successor ?? Buyer;
    public string Region { get; set; }
    public int Tier { get; set; }
    public string SourceRegion { get; set; }
    public bool ExportPermit { get; set; }
    public int CompanyId { get; set; } = -1;
    public double Deposit { get; set; }
    public string ReleasedTo { get; set; }
    public double Frozen { get; set; }
    public double RefundDue { get; set; }
    public double Released { get; set; }
    public double HistoricalShare { get; set; }
    public double SanctionPenalty { get; set; }
    public double EffectiveBid { get; set; }
    public bool DivisionOrder { get; set; }
    public double Price { get; set; }
    public EquipmentBidResult Result { get; set; }
    public int Lead { get; set; }
    public int Due { get; set; } = -1;
    public int Arrival { get; set; } = -1;
    public int Installed { get; set; } = -1;
    public double Paid { get; set; }
    public double InstallationPaid { get; set; }
    internal bool Awarded => Result is EquipmentBidResult.InTransit or EquipmentBidResult.Delivered or EquipmentBidResult.Installed;
    internal bool Outstanding => Result is EquipmentBidResult.InTransit or EquipmentBidResult.Delivered;
}

public sealed class HardwareEquipmentAuction
{
    public bool Sealed { get; set; }
    public int Year { get; set; }
    public int Close { get; set; }
    public int Supply { get; set; }
    public int Cleared { get; set; } = -1;
    public List<HardwareEquipmentBid> Bids { get; set; } = new();
}

public sealed partial class HardwareEngineeringState
{
    public List<HardwareEquipmentAuction> EquipmentAuctions { get; set; } = new();
    public int EquipmentMonth { get; set; } = -1;

    partial void ValidateEquipmentAuctions()
    {
        if (EquipmentDue < -1 || EquipmentMonth < -1 || EquipmentAuctions == null || EquipmentAuctions.Any(a => a == null) ||
            !EquipmentAuctions.Select(a => a.Year).SequenceEqual(EquipmentAuctions.Select(a => a.Year).Distinct().Order()))
            throw new JsonException("Invalid equipment auction calendar");
        var outstanding = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in EquipmentAuctions) {
            if (a.Year <= 0 || a.Close < 0 || a.Close % 12 != 11 || a.Supply < 0 || a.Cleared != -1 && (a.Cleared < a.Close || a.Cleared > EquipmentMonth) ||
                a.Bids == null || a.Bids.Any(b => b == null) || a.Bids.Select(b => b.Buyer).Distinct(StringComparer.Ordinal).Count() != a.Bids.Count || a.Bids.Count(b => b.Awarded) > a.Supply)
                throw new JsonException("Invalid annual equipment supply or clearing");
            if (a.Sealed && a.Bids.Select(b => b.CompanyId).Distinct().Count() != a.Bids.Count) throw new JsonException("Duplicate company in equipment book");
            foreach (var b in a.Bids) {
                if (a.Sealed && (b.CompanyId < 0 || (b.CompanyId == 0) != (b.Buyer == "@player") ||
                    !double.IsFinite(b.Frozen + b.Released + b.EffectiveBid + b.HistoricalShare + b.SanctionPenalty) ||
                    !double.IsFinite(b.Deposit) || b.Deposit <= 0 || b.RefundDue < 0 || b.Deposit != b.Frozen + b.Paid + b.Released + b.RefundDue ||
                    (b.Released + b.RefundDue > 0 ? string.IsNullOrWhiteSpace(b.ReleasedTo) : b.ReleasedTo != null) ||
                    b.HistoricalShare is < 0 or > 1 || b.SanctionPenalty is < 0 or > 1 || b.EffectiveBid < 0 || b.Frozen < 0 || b.Released < 0 ||
                    (b.Result == EquipmentBidResult.Pending ? b.Frozen <= 0 || b.Released != 0 : b.Frozen != 0 || (b.Awarded ? b.Released + b.RefundDue != 0 : b.Released + b.RefundDue <= 0))))
                    throw new JsonException("Invalid sealed equipment deposit or score");
                if (b.Successor != null && (!b.Awarded || string.IsNullOrWhiteSpace(b.Successor) || b.DivisionOrder) ||
                    b.InstalledLineId < 0 || b.InstalledLineId > 0 && b.Result != EquipmentBidResult.Installed ||
                    b.Outstanding && b.Successor == null && !outstanding.Add(b.Buyer) || b.DivisionOrder && b.Buyer != "@player" || string.IsNullOrWhiteSpace(b.Buyer) || string.IsNullOrWhiteSpace(b.Region) || (b.Tier < (a.Sealed ? 1 : 2) || b.Tier > 3) || !double.IsFinite(b.Price) || b.Price <= 0 ||
                    !Enum.IsDefined(b.Result) || (a.Cleared < 0 ? b.Result != EquipmentBidResult.Pending && !(a.Sealed && b.Result == EquipmentBidResult.Ineligible) : b.Result == EquipmentBidResult.Pending) || !double.IsFinite(b.Paid) || !double.IsFinite(b.InstallationPaid) ||
                    (b.Awarded ? b.Paid <= 0 || b.Lead is < 12 or > 24 || b.Due < (long)a.Cleared + b.Lead : b.Paid != 0 || b.Lead != 0 || b.Due != -1) ||
                    (b.Result is EquipmentBidResult.Delivered or EquipmentBidResult.Installed ? b.Arrival < b.Due || b.Arrival > EquipmentMonth : b.Arrival != -1) ||
                    (b.Result == EquipmentBidResult.Installed ? b.Installed < b.Arrival || b.Installed > EquipmentMonth || b.InstallationPaid <= 0 : b.Installed != -1 || b.InstallationPaid != 0))
                    throw new JsonException("Invalid equipment bid or delivery receipt");
            }
        }
    }
}

public sealed partial record EmpireTransferredHolding
{
    // Earlier divestiture receipts did not record the address of the purchased fab.
    public string FabRegion { get; init; }
}
