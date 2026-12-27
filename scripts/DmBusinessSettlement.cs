using System;
using System.Collections.Generic;
using System.Linq;

public sealed partial class IndustryKernelJournal
{
    public double DmBusinessExpense { get; set; }
}

public partial class GameManager
{
    private void DmBusinessSettle(DmBusinessState state, DmBusinessLicense row, DmBusinessBuyer buyer,
        DmBusinessOffer offer, IReadOnlyDictionary<string, AIStudio> roster, int month)
    {
        if (row.LastProcessedMonth >= month) return;
        var quote = row.Quote;
        var system = new SoftwareSystemSupport(quote.SystemId, quote.SystemMajor);
        var release = offer?.Listing.Release;
        long devices = buyer?.Devices.Where(d => d.System == system && (offer == null || DmBusinessDeviceCompatible(offer, d)))
            .Sum(d => d.Seats) ?? 0;
        long available = buyer?.Economy == quote.EconomyId ? Math.Min(buyer.Jobs, devices) : 0;
        var terms = new SoftwareBatchTerms(row.Id, quote.Region, quote.Seats, quote.TermMonths / 12, 0, 0, system,
            quote.Extension, quote.Compliance, 0, Buyer: buyer?.Kind, RequiredFormat: quote.RequiredFormat,
            MinimumSupport: (SoftwareSupportTier)quote.SupportTier);
        DmBusinessEnd end = month >= row.EndMonth ? DmBusinessEnd.Expired : buyer == null ? DmBusinessEnd.BuyerExit :
            available == 0 ? DmBusinessEnd.BuyerDevicesLost : offer?.Vendor != quote.VendorId ||
            !SoftwareBatchContracts.Qualifies(release, terms, quote.RequiredFormat, SoftwareCanRunOn, month)
            ? DmBusinessEnd.VendorUnavailable : DmBusinessEnd.None;
        if (end != DmBusinessEnd.None)
        {
            DmBusinessFinish(state, row, roster.GetValueOrDefault(row.BuyerId), month, end);
            row.LastProcessedMonth = month;
            return;
        }
        if (month < row.StartMonth || FixF09SoftwareBusiness.HostingWeight(release.Plan) > 0 && release.B05HostingCapacity == 0 && row.SeatsActive == 0)
        {
            row.LastProcessedMonth = month;
            return;
        }

        // Large rollouts have a first acceptance tranche before opening the remaining seats.
        long deliverable = quote.DeploymentMonths > 1 && row.SeatsActive == 0 && month == row.StartMonth
            ? quote.Seats / 2 + quote.Seats % 2 : quote.Seats;
        long accepted = Math.Min(deliverable, available);
        long priorSeats = row.SeatsActive;
        if (quote.DeploymentMonths == 0 && month == row.StartMonth) priorSeats = accepted;
        long installed = Math.Max(0, accepted - priorSeats);
        if (accepted != row.SeatsActive)
        {
            DmBusinessRecord(state, row, month, DmBusinessOutcome.Accepted, accepted, 0,
                quote.DeploymentMonths == 0 && month == row.StartMonth ? "continued" : accepted > row.SeatsActive ? "deployed" : "reduced");
            row.SeatsActive = accepted;
        }
        long totalYuan = quote.PriceCents / 100;
        int elapsed = month - row.StartMonth;
        long due = (long)(decimal.Floor((decimal)totalYuan * (elapsed + 1) / quote.TermMonths) -
            decimal.Floor((decimal)totalYuan * elapsed / quote.TermMonths));
        due = (long)decimal.Floor((decimal)due * accepted / quote.Seats);
        double availability = DmBusinessService(release, row, installed, _calendar.MonthLength(Math.Max(0, month - 1)));
        due -= B05SoftwareContracts.B05ServiceCredit(due, availability, quote.ServiceTarget, FixF09SoftwareBusiness.Rules.B05FullCreditShortfall);
        long paid = due * 100;
        if (paid > row.EscrowCents) throw new InvalidOperationException("Procurement escrow shortfall");
        string clearance = FormattableString.Invariant($"{row.Id}/service/{month}");
        if (due > 0)
        {
            release.ProductLine.ContractReceipts = checked(release.ProductLine.ContractReceipts + due);
            RecordSoftwareLineCash(release, ClosingPostingMonth ?? month, due, offer.Player, "software.line.contract_receipt", clearance);
            DmBusinessRecognizeExpense(buyer, due);
            row.EscrowCents -= paid;
            row.PaidCents += paid;
        }
        DmBusinessRecord(state, row, month, DmBusinessOutcome.ServicePaid, accepted, paid,
            availability < quote.ServiceTarget ? "service_credit" : "served");
        DmBusinessSample(state, row, month, "service", availability >= quote.ServiceTarget);
        row.LastProcessedMonth = month;
    }

    private static double DmBusinessService(SoftwareRelease release, DmBusinessLicense row, long installed, int days)
    {
        var line = release.ProductLine;
        if (!line.Regions.TryGetValue(row.Quote.Region, out var region)) line.Regions.Add(row.Quote.Region, region = new());
        double carry = region.ServiceCarry;
        var costs = FixF09SoftwareBusiness.Service(release, release.F09Support, 0, 0, row.SeatsActive, installed, days);
        long bill = release.B05RecordServiceBill(costs, ref carry);
        region.ServiceCarry = carry;
        region.F09HostingCost += costs.HostingCost;
        region.F09SupportCost += costs.SupportCost;
        region.F09DeploymentCost += costs.DeploymentCost;
        region.Service += bill;
        release.ServiceCosts += bill;
        release.Period.Service += bill;
        return costs.ActualAvailability;
    }

    private void DmBusinessRecognizeExpense(DmBusinessBuyer buyer, long amount)
    {
        if (buyer.Id == PlayerTechCompany)
        {
            // The wallet was debited on funding. Record only the current service expense here.
            Kernel.Finance.Pending.DmBusinessExpense += amount;
        }
        else if (buyer.Studio is { } studio)
        {
            studio.OpenOperatingBooks(StudioPostingMonth);
            studio.FinanceBook.Period(StudioPostingMonth).Cost += amount;
        }
    }

    private void DmBusinessFinish(DmBusinessState state, DmBusinessLicense row, AIStudio studio, int month, DmBusinessEnd reason)
    {
        long refund = row.EscrowCents;
        if (refund > 0)
        {
            if (state.Institutions.TryGetValue(row.BuyerId, out var budget))
            {
                budget.BudgetCents = checked(budget.BudgetCents + refund);
                budget.ReturnedCents = checked(budget.ReturnedCents + refund);
            }
            else if (studio == null && row.BuyerId != PlayerTechCompany)
            {
                row.EstateClaimCents += refund;
                DmBusinessRecord(state, row, month, DmBusinessOutcome.RefundHeld, 0, refund, reason.ToString());
                refund = 0;
            }
            else if (!DmBusinessEscrowCash(row.BuyerId, studio, refund, row.Id + "/refund"))
                throw new InvalidOperationException("Procurement refund failed: " + row.BuyerId);
            row.EscrowCents = 0;
            row.RefundedCents += refund;
            if (refund > 0) DmBusinessRecord(state, row, month, DmBusinessOutcome.Refunded, 0, refund, reason.ToString());
        }
        row.End = reason;
        row.SeatsActive = 0;
        DmBusinessRecord(state, row, month, DmBusinessOutcome.Closed, 0, 0, reason.ToString());
        if (reason == DmBusinessEnd.VendorUnavailable) DmBusinessSample(state, row, month, "service", false);
    }

    private static void DmBusinessRecord(DmBusinessState state, DmBusinessLicense row, int month,
        DmBusinessOutcome outcome, long seats, long cents, string cause) =>
        state.Ledger.Add(new(FormattableString.Invariant($"{row.Id}/{month}/{outcome}"), month, row.BuyerId,
            row.Quote.VendorId, row.Quote.ProductId, row.Quote.EconomyId, row.Quote.Category, outcome, seats, cents, cause));
}
