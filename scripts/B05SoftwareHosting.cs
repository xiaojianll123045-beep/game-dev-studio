using System;

internal sealed partial record SoftwareBusinessRules
{
    public double B05FullCreditShortfall { get; init; } = 0.10;
    public double B05PastDueCapacity { get; init; } = 0.5;
    public int B05SuspensionAfterCloses { get; init; } = 2;
}

internal sealed partial class SoftwareRelease
{
    public long B05HostingBilled { get; set; }
    public long B05HostingPaid { get; set; }
    public int B05UnpaidHostingCloses { get; set; }
    public double B05HostingCarry { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    internal double B05HostingCapacity => B05UnpaidHostingCloses == 0 ? 1 :
        B05UnpaidHostingCloses >= FixF09SoftwareBusiness.Rules.B05SuspensionAfterCloses ? 0 : FixF09SoftwareBusiness.Rules.B05PastDueCapacity;

    internal long B05RecordServiceBill(SoftwareServiceForecast costs, ref double supportCarry)
    {
        double hosting = costs.HostingCost + B05HostingCarry;
        long hostingBill = checked((long)Math.Floor(hosting));
        B05HostingCarry = hosting - hostingBill;
        B05HostingBilled += hostingBill;
        double support = costs.SupportCost + costs.DeploymentCost + supportCarry;
        long supportBill = checked((long)Math.Floor(support));
        supportCarry = support - supportBill;
        return hostingBill + supportBill;
    }

    internal void B05SettleServiceBill(long payment)
    {
        ServicePaid += payment;
        B05HostingPaid += Math.Min(payment, B05HostingBilled - B05HostingPaid);
        B05UnpaidHostingCloses = B05HostingPaid == B05HostingBilled ? 0 :
            Math.Min(B05UnpaidHostingCloses + 1, FixF09SoftwareBusiness.Rules.B05SuspensionAfterCloses);
    }

    internal bool B05ValidHostingDebt() => B05HostingPaid >= 0 && B05HostingPaid <= ServicePaid &&
        B05HostingBilled >= B05HostingPaid && B05HostingBilled <= ServiceCosts &&
        B05HostingBilled - B05HostingPaid <= ServiceCosts - ServicePaid &&
        B05UnpaidHostingCloses >= 0 && B05HostingCarry is >= 0 and < 1;
}
