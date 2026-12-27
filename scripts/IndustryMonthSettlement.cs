using System;

internal interface IIndustryMonthHost
{
    bool HasIndustryCampaign { get; }
    bool IndustryKernelHalted { get; }
    int GameMonth { get; }
    int LastSettledMonth { get; set; }
    IndustryKernelState Kernel { get; }
    IndustryKernelRules KernelRules { get; }
    IndustryKernelPhase? KernelPhase { set; }
    void CloseStudioMonthTransaction();
    void PauseAfterInterruption();
    void SettleMacro(bool skippedMonths);
    void SettleProduction();
    long SettleMarket(int? lastObservedBeforeGap);
    void SettleFinance();
    void SettleOrganization();
    void SettleRivals();
    void SettleChronicle(long priorRivalShipments);
    void CloseVentureDemand();
}

internal static class IndustryMonthSettlement
{
    internal static bool Step<THost>(THost host) where THost : IIndustryMonthHost
    {
        if (!host.HasIndustryCampaign || host.IndustryKernelHalted) return false;
        int previous = host.GameMonth;
        host.CloseStudioMonthTransaction();
        return host.GameMonth == previous + 1 && host.Kernel.Month == host.GameMonth && !host.Kernel.InFlight.HasValue && !host.Kernel.Interrupted;
    }

    // The host owns rollback and publications. The constrained call permits a struct
    // adapter without allocating a host object or phase delegates on each close.
    internal static void Run<THost>(THost host) where THost : IIndustryMonthHost
    {
        if (!host.HasIndustryCampaign || host.GameMonth <= host.LastSettledMonth) return;
        if (host.Kernel.InFlight.HasValue) throw new InvalidOperationException("Restore the last complete save after the interrupted industry close");
        host.Kernel.InFlight = host.GameMonth;
        try
        {
            int? lastObservedBeforeGap = null;
            if (host.GameMonth > host.Kernel.Month + 1) {
                lastObservedBeforeGap = host.Kernel.Month;
                host.Kernel.SkipUnobserved(host.GameMonth - 1, host.KernelRules);
            }

            host.KernelPhase = IndustryKernelPhase.Macro;
            host.SettleMacro(lastObservedBeforeGap.HasValue);
            host.KernelPhase = IndustryKernelPhase.Production;
            host.SettleProduction();
            host.KernelPhase = IndustryKernelPhase.Market;
            long priorRivalShipments = host.SettleMarket(lastObservedBeforeGap);
            host.KernelPhase = IndustryKernelPhase.Finance;
            host.SettleFinance();
            host.KernelPhase = IndustryKernelPhase.Organization;
            host.SettleOrganization();
            host.KernelPhase = IndustryKernelPhase.Rivals;
            host.SettleRivals();
            host.KernelPhase = IndustryKernelPhase.Chronicle;
            host.SettleChronicle(priorRivalShipments);
            host.CloseVentureDemand();
            host.Kernel.Month = host.GameMonth;
        }
        catch
        {
            host.Kernel.Interrupted = true;
            host.PauseAfterInterruption();
            throw;
        }
        finally { host.KernelPhase = null; }
        host.Kernel.InFlight = null;
        host.LastSettledMonth = host.GameMonth;
    }
}
