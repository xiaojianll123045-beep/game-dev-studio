using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record SoftwareBoxInvoice(int DueMonth, long Amount);

internal sealed record SoftwareSystemAccount(SoftwareSystemSupport System, SoftwareRegionLedger Account, MarketDeviceForm? Form = null);

internal sealed class SoftwareRegionLedger
{
    public long Active { get; set; }
    public Dictionary<int, long> PaidLicenses { get; set; }
    public double UpgradeCarry { get; set; }
    public int LastUpgradeMonth { get; set; } = -1;
    public bool CustomerCohortsInitialized { get; set; }
    public Dictionary<string, FixF10SoftwareUsers> UsersBySystem { get; set; } = new(StringComparer.Ordinal);
    public long Subscribers { get; set; }
    public int LastMonth { get; set; } = -1;
    public double LastSubscriptionPrice { get; set; }
    public double PaidCarry { get; set; }
    public double PirateCarry { get; set; }
    public double RefundCarry { get; set; }
    public double LossCarry { get; set; }
    public double BoxCarry { get; set; }
    public double AdCarry { get; set; }
    public double PurchaseCarry { get; set; }
    public double ServiceCarry { get; set; }
    public long Orders { get; set; }
    public long Returns { get; set; }
    public long Renewals { get; set; }
    public long Sales { get; set; }
    public long Refunds { get; set; }
    public long Subscriptions { get; set; }
    public long Ads { get; set; }
    public long Purchases { get; set; }
    public long Fees { get; set; }
    public long PublisherFees { get; set; }
    public long SalesTax { get; set; }
    public long Service { get; set; }
    public double F09HostingCost { get; set; }
    public double F09SupportCost { get; set; }
    public double F09DeploymentCost { get; set; }
    public double F09Availability { get; set; } = 1;
    public double F09AvailabilityTarget { get; set; } = 1;
    public double F09SlaLoss { get; set; }
    public long Received { get; set; }
    public List<SoftwareBoxInvoice> Invoices { get; set; } = new();

    public List<SoftwareSystemAccount> Systems { get; set; } = new();
    public List<SoftwareChannel> PreviousChannels { get; set; } = new();
    public List<SoftwareChannelPosting> LastChannelPostings { get; set; } = new();
    public double PublisherFeeCarry { get; set; }

    internal void InitializeSystems(SoftwareRelease release, Func<SoftwareSystemSupport, bool> viable = null)
    {
        if (Systems.Count != 0 || (Active == 0 && Subscribers == 0 &&
            PaidCarry == 0 && PirateCarry == 0 && RefundCarry == 0 && LossCarry == 0 &&
            BoxCarry == 0 && AdCarry == 0 && PurchaseCarry == 0)) return;
        var targets = release.ProductLine.SupportedSystems;
        var system = targets.FirstOrDefault(target => viable?.Invoke(target) == true) ?? targets.FirstOrDefault();
        if (system == null) return;
        var account = SystemLedger(system, null);
        account.Active = Active;
        account.Subscribers = Subscribers;
        account.LastMonth = LastMonth;
        account.LastSubscriptionPrice = LastSubscriptionPrice;
        account.PaidCarry = PaidCarry;
        account.PirateCarry = PirateCarry;
        account.RefundCarry = RefundCarry;
        account.LossCarry = LossCarry;
        account.BoxCarry = BoxCarry;
        account.AdCarry = AdCarry;
        account.PurchaseCarry = PurchaseCarry;
        double population = UsersBySystem.Values.Sum(group => group.Active);
        double acquired = population > 0 ? UsersBySystem.Values.Sum(group => group.AcquisitionMonthTotal) / population : Math.Max(0, LastMonth);
        account.UsersBySystem[FixF10SoftwareAudience.SystemKey(system)] = new(Active, Active * acquired);
        UsersBySystem.Clear();
    }

    internal SoftwareRegionLedger SystemLedger(SoftwareSystemSupport system, MarketDeviceForm? form)
    {
        var existing = Systems.Find(row => row.System == system && row.Form == form);
        if (existing != null) return existing.Account;
        int legacy = form == null ? -1 : Systems.FindIndex(row => row.System == system && row.Form == null);
        if (legacy >= 0)
        {
            var row = Systems[legacy];
            Systems[legacy] = row with { Form = form };
            return row.Account;
        }
        var account = new SoftwareRegionLedger();
        Systems.Add(new(system, account, form));
        return account;
    }

    internal void SumBalances()
    {
        Active = Systems.Sum(row => row.Account.Active);
        Subscribers = Systems.Sum(row => row.Account.Subscribers);
    }

    internal FixF10SoftwareUsers CustomerGroup(SoftwareSystemSupport system, MarketDeviceForm form) =>
        B04SoftwareAudience.B04SystemAccount(this, system, form)?.UsersBySystem.GetValueOrDefault(FixF10SoftwareAudience.SystemKey(system));

    internal long CloseRegion(SoftwareRelease release, int month, int days, int age, string region,
        IEnumerable<SoftwareRetailReceipt> sales, Func<SoftwareSystemSupport, MarketDeviceForm?, IReadOnlyList<SoftwareChannel>> quote, string owner,
        SoftwareDealTerms contract, double subscriptionPrice, double retiredRetention, Action<string, long> credit,
        out long qualified, Func<MarketDeviceForm?, long, SoftwareHostedSale> host = null, double techGap = 0,
        Func<long, bool, long> salesTax = null, Action<SoftwareSystemSupport, SoftwareChannelPosting> posted = null)
    {
        var feedback = new B04SoftwareFeedback();
        long received = B04CloseRegion(release, month, days, age, region, sales, quote, owner, contract, subscriptionPrice, retiredRetention,
            credit, out qualified, host, techGap, salesTax, posted, null, feedback);
        feedback.B04Publish(release);
        return received;
    }

    internal long B04CloseRegion(SoftwareRelease release, int month, int days, int age, string region,
        IEnumerable<SoftwareRetailReceipt> sales, Func<SoftwareSystemSupport, MarketDeviceForm?, IReadOnlyList<SoftwareChannel>> quote, string owner,
        SoftwareDealTerms contract, double subscriptionPrice, double retiredRetention, Action<string, long> credit,
        out long qualified, Func<MarketDeviceForm?, long, SoftwareHostedSale> host, double techGap,
        Func<long, bool, long> salesTax, Action<SoftwareSystemSupport, SoftwareChannelPosting> posted,
        IReadOnlyDictionary<(SoftwareRelease, string, SoftwareSystemSupport, MarketDeviceForm?), long> duplicates, B04SoftwareFeedback feedback,
        GameManager household = null)
    {
        qualified = 0;
        if (month <= LastMonth) return 0;
        var orders = sales.Where(sale => sale.System != null).ToLookup(sale => (sale.System, sale.Form));
        InitializeSystems(release, system => quote?.Invoke(system, null)?.Count > 0);
        foreach (var key in orders.Select(group => group.Key)) SystemLedger(key.System, key.Form);
        var contracts = release.ProductLine.Contracts.Where(c => c.Status == SoftwareContractStatus.Active &&
            c.Terms.Region == region && c.StartMonth <= month && c.EndMonth > month).ToArray();
        double seats = contracts.Sum(c => (double)c.Terms.Seats);
        double deployed = contracts.Where(c => c.F09DeploymentPending).Sum(c => (double)c.Terms.Seats);
        long expected = Systems.Sum(entry => Whole(entry.Account.PaidCarry +
            orders[(entry.System, entry.Form)].Sum(sale => sale.Order.Units - sale.Order.PiratedUnits), out _));
        var forecast = FixF09SoftwareBusiness.Service(release, release.F09Support, ((double)Active + expected) * days,
            expected, seats, deployed, days);
        var licenses = release.Plan.Mode == SoftwareMode.Buyout ? FixF10SoftwareUpgrades.Licenses(this, release.ProductLine.MajorVersion) : null;
        double userDays = 0;
        long newUsers = 0;
        long received = Invoices.Where(invoice => invoice.DueMonth <= month).Sum(invoice => invoice.Amount);
        Invoices.RemoveAll(invoice => invoice.DueMonth <= month);
        foreach (var entry in Systems)
        {
            var account = entry.Account;
            var salesForSystem = orders[(entry.System, entry.Form)].ToArray();
            var channels = salesForSystem.FirstOrDefault()?.Channels ?? quote?.Invoke(entry.System, entry.Form) ?? [];
            bool unavailable = quote != null && channels.Count == 0;
            if (channels.Count > 0) account.PreviousChannels = channels.ToList();
            Orders -= account.Orders;
            Returns -= account.Returns;
            Renewals -= account.Renewals;
            Sales -= account.Sales;
            Refunds -= account.Refunds;
            Subscriptions -= account.Subscriptions;
            Ads -= account.Ads;
            Purchases -= account.Purchases;
            Fees -= account.Fees;
            PublisherFees -= account.PublisherFees;
            SalesTax -= account.SalesTax;
            long opening = account.Active;
            long before = release.Period.NewUsers;
            // A smaller reachable share limits online sessions and renewals, not the ownership of an offline copy.
            double onlineReach = channels.Count == 0 ? 1 : Math.Clamp(channels.Sum(c => c.Share * c.ReachMultiplier), 0, 1);
            received += account.B04CloseAccount(release, month, days, age, region, salesForSystem.Select(sale => sale.Order).ToArray(),
                ChannelWeights(account.PreviousChannels), owner, contract, subscriptionPrice, retiredRetention, credit, out long entrants,
                host == null ? null : units => host(entry.Form, units), forecast.SlaLoss, techGap, salesTax,
                duplicates?.GetValueOrDefault((release, region, entry.System, entry.Form)) ?? 0, feedback, unavailable, onlineReach,
                household, household == null ? null : FormattableString.Invariant($"b04:{owner}/{release.Plan.DesktopId}/{entry.System.SystemId}/{entry.System.MajorVersion}/{entry.Form}"),
                entry.System, entry.Form);
            long added = release.Period.NewUsers - before;
            newUsers += added;
            userDays += (opening + (double)account.Active) * .5 * days;
            FixF10SoftwareAudience.Track(account, opening, added, month, salesForSystem);
            foreach (var posting in account.LastChannelPostings) posted?.Invoke(entry.System, posting);
            if (release.Plan.Mode == SoftwareMode.Buyout && entrants > 0)
            {
                int major = release.ProductLine.MajorVersion;
                licenses[major] = licenses.GetValueOrDefault(major) + entrants;
            }
            Invoices.AddRange(account.Invoices);
            account.Invoices.Clear();
            qualified += entrants;
            Orders += account.Orders;
            Returns += account.Returns;
            Renewals += account.Renewals;
            Sales += account.Sales;
            Refunds += account.Refunds;
            Subscriptions += account.Subscriptions;
            Ads += account.Ads;
            Purchases += account.Purchases;
            Fees += account.Fees;
            PublisherFees += account.PublisherFees;
            SalesTax += account.SalesTax;
        }
        SumBalances();
        if (!release.F09ServiceEnded && GameManager.B07SoftwareDistributionAllowed(release, month))
        {
            var costs = FixF09SoftwareBusiness.Service(release, release.F09Support, userDays, newUsers, seats, deployed, days);
            F09Availability = costs.ActualAvailability;
            F09AvailabilityTarget = costs.TargetAvailability;
            F09SlaLoss = costs.SlaLoss;
            F09HostingCost += costs.HostingCost;
            F09SupportCost += costs.SupportCost;
            F09DeploymentCost += costs.DeploymentCost;
            double serviceCarry = ServiceCarry;
            long service = release.B05RecordServiceBill(costs, ref serviceCarry);
            ServiceCarry = serviceCarry;
            Service += service;
            release.ServiceCosts += service;
            release.Period.Service += service;
            foreach (var procurement in contracts) procurement.F09DeploymentPending = false;
        }
        Received += received;
        LastMonth = month;
        return received;
    }

    // Offer shares express the fraction of all buyers that can use a channel. Receipts already contain
    // only reachable buyers, so normalize here for remittance and do not give the last outlet the unused market.
    private static IReadOnlyList<SoftwareChannel> ChannelWeights(IReadOnlyList<SoftwareChannel> channels)
    {
        double share = channels.Sum(c => c.Share);
        return share > 0 ? channels.Select(c => c with { Share = c.Share / share }).ToArray() : channels;
    }

    internal long Close(SoftwareRelease release, int month, int days, int age, string region,
        IReadOnlyList<RegionalMarketOrder> orders, IReadOnlyList<SoftwareChannel> channels, string owner,
        SoftwareDealTerms contract, double subscriptionPrice, double retiredRetention, Action<string, long> credit,
        out long qualified, Func<long, SoftwareHostedSale> host = null, double slaLoss = 0, double techGap = 0,
        Func<long, bool, long> salesTax = null)
    {
        return B04CloseAccount(release, month, days, age, region, orders, channels, owner, contract, subscriptionPrice, retiredRetention,
            credit, out qualified, host, slaLoss, techGap, salesTax, 0, null);
    }

    private long B04CloseAccount(SoftwareRelease release, int month, int days, int age, string region,
        IReadOnlyList<RegionalMarketOrder> orders, IReadOnlyList<SoftwareChannel> channels, string owner,
        SoftwareDealTerms contract, double subscriptionPrice, double retiredRetention, Action<string, long> credit,
        out long qualified, Func<long, SoftwareHostedSale> host, double slaLoss, double techGap,
        Func<long, bool, long> salesTax, long duplicates, B04SoftwareFeedback feedback, bool unavailable = false, double onlineReach = 1,
        GameManager household = null, string receipt = null, SoftwareSystemSupport system = null, MarketDeviceForm? form = null)
    {
        qualified = 0;
        if (month <= LastMonth) return 0;
        LastChannelPostings.Clear();
        var plan = release.Plan;
        var line = release.ProductLine;
        bool retired = line.Retired;
        if (unavailable || release.F09ServiceEnded || !GameManager.B07SoftwareDistributionAllowed(release, month))
        {
            long invoicePayments = Invoices.Where(invoice => invoice.DueMonth <= month).Sum(invoice => invoice.Amount);
            Invoices.RemoveAll(invoice => invoice.DueMonth <= month);
            Received += invoicePayments;
            LastMonth = month;
            return invoicePayments;
        }
        double approval = SoftwareMarket.CustomerApproval(release);
        double hostingCapacity = FixF09SoftwareBusiness.HostingWeight(plan) > 0 ? release.B05HostingCapacity : 1;
        string product = GameManager.DmSoftwareSku(release);
        bool managed = household?.DynamicMarketMonth?.Month == month && household.DmRetailManaged(region, product);
        string renewalProduct = GameManager.DmSoftwareRenewal(release);
        string platform = GameManager.DmSoftwarePlatform(form);
        long checkoutUnit = managed ? GameManager.DmSoftwareUnitMinor(plan.Mode == SoftwareMode.Subscription
            ? subscriptionPrice * hostingCapacity : orders.FirstOrDefault()?.Price ?? 0) : 0;
        double expected = orders.Sum(order => order.Units - order.PiratedUnits);
        long entrants = Whole(expected + (managed ? 0 : PaidCarry), out double paidCarry);
        PaidCarry = paidCarry;
        long pirates = Whole(orders.Sum(order => order.PiratedUnits) + (managed ? 0 : PirateCarry), out double pirateCarry);
        PirateCarry = pirateCarry;
        if (managed) entrants = DynamicLimit(product, entrants);
        long revenue = 0, refunds = 0, returned = 0, renewals = 0, lost;
        string dynamicReceipt = managed ? DmExposurePools.Key(receipt, region, DmExposurePools.Number(month)) : null;
        if (plan.Mode == SoftwareMode.Buyout)
        {
            double price = orders.FirstOrDefault()?.Price ?? plan.Price;
            if (household != null && entrants > 0 && price > 0)
            {
                long requested = entrants;
                entrants = EcoTechCheckout.Limit(entrants, household.HouseholdAvailableCents(region, month, HouseholdUse.Software),
                    count => 100m * Whole(count * price, out _));
                if (requested > entrants) household.ObserveHouseholdDenial(region, month, HouseholdUse.Software, receipt,
                    requested - entrants, (long)EcoTechCheckout.RetailCents(1, price));
            }
            returned = Whole(RefundCarry + entrants * (managed && checkoutUnit == 0 ? 0 : SoftwareMarket.RefundRate(release, approval)), out double refundCarry);
            RefundCarry = refundCarry;
            revenue = Whole(entrants * price, out _);
            refunds = Whole(returned * price, out _);
            Orders += entrants;
            Returns += returned;
            Sales += revenue;
            Refunds += refunds;
            release.Orders += entrants;
            release.Refunds += returned;
            release.SalesIncome += revenue;
            release.RefundAmount += refunds;
            line.RetailOrders += entrants;
            line.RetailGross += revenue;
            entrants -= returned;
        }
        if (plan.Mode == SoftwareMode.Subscription)
        {
            double priceIncrease = LastSubscriptionPrice > 0 ? Math.Max(0, subscriptionPrice / LastSubscriptionPrice - 1) : 0;
            double cancel = FixF09SoftwareBusiness.CancelRate(release, approval, priceIncrease, slaLoss, techGap, retired, retiredRetention);
            lost = Whole(managed ? 0 : Subscribers * Math.Clamp(cancel, 0, 1) + LossCarry, out double lossCarry);
            LossCarry = lossCarry;
            long retained = Subscribers - lost;
            renewals = (long)Math.Floor(retained * onlineReach);
            if (managed) renewals = DynamicLimit(renewalProduct, renewals);
            // A duplicate was a checkout without a distinct new account; organization seats are contracted separately.
            entrants = Math.Max(0, entrants - duplicates);
            duplicates = 0;
            if (household != null && renewals + entrants > 0 && subscriptionPrice > 0 && (!managed || checkoutUnit > 0))
            {
                long paid = EcoTechCheckout.Limit(renewals + entrants, household.HouseholdAvailableCents(region, month, HouseholdUse.Services),
                    count => managed ? count * (decimal)checkoutUnit : 100m * Whole(count * subscriptionPrice * hostingCapacity, out _));
                if (paid < renewals + entrants) household.ObserveHouseholdDenial(region, month, HouseholdUse.Services, receipt,
                    renewals + entrants - paid, (long)EcoTechCheckout.RetailCents(1, subscriptionPrice * hostingCapacity));
                var allocation = EcoTechCheckout.Allocate(renewals, entrants, paid);
                renewals = allocation.Renewals;
                entrants = allocation.Entrants;
                lost += allocation.Lost;
                retained -= allocation.Lost;
            }
            if (managed)
            {
                lost = Subscribers - renewals;
                retained = renewals;
            }
            Subscribers = retained + entrants;
            revenue = managed ? checked((renewals + entrants) * (checkoutUnit / 100)) :
                Whole((renewals + entrants) * subscriptionPrice * hostingCapacity, out _);
            LastSubscriptionPrice = subscriptionPrice;
            Subscriptions += revenue;
            Renewals += renewals;
            release.SubscriptionIncome += revenue;
        }
        else
        {
            double retention = Math.Pow(1 - SoftwareMarket.DailyChurn(release, approval), days);
            if (retired) retention *= retiredRetention;
            lost = Whole(Active * (1 - retention) + LossCarry, out double lossCarry);
            LossCarry = lossCarry;
        }
        qualified = entrants;
        entrants = Math.Max(0, entrants + pirates - duplicates);
        feedback?.B04Observe(release, entrants, Math.Max(0, Active - lost), returned, slaLoss);
        Active += entrants - lost;
        line.PirateOrders += pirates;
        release.Users += entrants;
        release.Audience = Math.Max(release.Audience, Math.Max(release.Users, release.Orders));
        release.Period.NewUsers += entrants;
        release.Period.Lost += lost;
        release.Period.Renewals += renewals;

        // Approximate active user-days with the midpoint between opening and closing active users.
        double userDays = (Active - .5 * (entrants - lost)) * days * hostingCapacity * onlineReach;
        long ads = Whole(AdCarry + userDays * SoftwareMarket.AdYield(plan), out double adCarry);
        AdCarry = adCarry;
        long purchases = 9 * Whole(PurchaseCarry + userDays * SoftwareMarket.PurchaseConversion(plan, approval), out double purchaseCarry);
        PurchaseCarry = purchaseCarry;
        // Pay before channel/tax splits. Each next account sees only unspent funds.
        if (household != null)
        {
            if (managed)
            {
                long renewalCents = checked(renewals * checkoutUnit);
                long initialCents = checked(revenue * 100 - renewalCents);
                household.ChargeHousehold(region, month, plan.Mode == SoftwareMode.Subscription ? HouseholdUse.Services : HouseholdUse.Software,
                    dynamicReceipt, initialCents, checked(refunds * 100));
                if (renewalCents > 0) household.ChargeHousehold(region, month, HouseholdUse.Services, dynamicReceipt + "/renewal", renewalCents);
            }
            else if (revenue > 0)
                household.ChargeHousehold(region, month, plan.Mode == SoftwareMode.Buyout ? HouseholdUse.Software : HouseholdUse.Services,
                    receipt, checked(revenue * 100), checked(refunds * 100));
            if (purchases > 0)
            {
                long wanted = purchases / 9;
                purchases = Math.Min(purchases / 9, household.HouseholdAvailableCents(region, month, HouseholdUse.Services) / 900) * 9;
                if (wanted > purchases / 9) household.ObserveHouseholdDenial(region, month, HouseholdUse.Services, receipt + "/iap", wanted - purchases / 9, 900);
                if (purchases > 0) household.ChargeHousehold(region, month, HouseholdUse.Services, receipt + "/iap", purchases * 100);
            }
        }
        Ads += ads;
        Purchases += purchases;
        release.AdIncome += ads;
        release.PurchaseIncome += purchases;
        long charges = revenue - refunds + purchases;
        var balance = FixF08SoftwareTerms.Balance;
        long received = 0, allocated = 0, allocatedRenewal = 0;
        long renewalsGross = plan.Mode == SoftwareMode.Subscription
            ? Math.Min(charges, Whole(renewals * subscriptionPrice * hostingCapacity, out _)) : 0;
        int eligibleDays = contract?.Region == null || contract.Region == region
            ? FixF08SoftwareTerms.ContractDays(age, days, contract?.Days ?? 0) : 0;
        if (channels.Count == 0) channels = [new(SoftwareChannelKind.Direct, null, "payments/" + region,
            balance.DirectRate, balance.DirectRate, 1, 0, 0)];
        for (int i = 0; i < channels.Count; i++)
        {
            var channel = channels[i];
            long gross = charges - allocated;
            if (i < channels.Count - 1)
            {
                gross = Math.Clamp(Whole(charges * channel.Share + BoxCarry, out double carry), 0, charges - allocated);
                BoxCarry = carry;
            }
            allocated += gross;
            // Split the renewal pot by each channel's share of collected charges.
            long cumulativeRenewal = allocated == charges ? renewalsGross :
                (long)decimal.Floor(renewalsGross * ((decimal)allocated / charges));
            long renewalGross = cumulativeRenewal - allocatedRenewal;
            allocatedRenewal = cumulativeRenewal;
            long tax = salesTax?.Invoke(gross, channel.Kind == SoftwareChannelKind.Store) ?? 0;
            SalesTax += tax;
            if (gross > 0) renewalGross -= (long)decimal.Floor(renewalGross * ((decimal)tax / gross));
            gross -= tax;
            renewalGross = Math.Min(renewalGross, gross);
            if (host != null && plan.Mode == SoftwareMode.Buyout && gross > 0 && channel.Kind is SoftwareChannelKind.Direct or SoftwareChannelKind.Store)
            {
                double unitPrice = orders.FirstOrDefault()?.Price ?? plan.Price;
                long offered = unitPrice > 0 ? Math.Min(qualified, (long)Math.Floor(gross / unitPrice)) : 0;
                bool sameOwner = channel.Recipient != null && channel.Recipient == owner;
                var hosted = !sameOwner && unitPrice * channel.Rate > balance.HostedDownloadCost
                    ? host(offered) : new SoftwareHostedSale(0, 0);
                if (hosted.Units > 0)
                {
                    long hostedGross = Math.Min(gross, Whole(hosted.Units * unitPrice, out _));
                    gross -= hostedGross;
                    line.HostingSpend += hosted.Cost;
                    Settle(new(SoftwareChannelKind.Hosted, owner, null, 0, 0, 0, 0, 0), hostedGross, 0, hosted.Units, hosted.Cost);
                }
            }
            Settle(channel, gross, renewalGross);
        }
        if (ads > 0) Settle(new(SoftwareChannelKind.Advertising, null, "ads/" + region, balance.AdRate, balance.AdRate, 1, 0, 0), ads, 0);

        void Settle(SoftwareChannel channel, long gross, long renewalGross, long units = 0, long deliveryCost = 0)
        {
            if (gross <= 0) return;
            bool own = channel.Recipient != null && channel.Recipient == owner;
            long fee = FixF08SoftwareTerms.Fee(gross, renewalGross, own, channel);
            long share = 0;
            if (eligibleDays > 0 && contract.Fee > 0)
            {
                share = Whole(PublisherFeeCarry + (gross - fee) * contract.Fee * eligibleDays / days, out double carry);
                PublisherFeeCarry = carry;
            }
            Fees += fee;
            PublisherFees += share;
            release.PlatformFees += fee;
            release.PublisherFees += share;
            if (fee > 0 && channel.Recipient != null) credit(channel.Recipient, fee);
            if (share > 0 && contract?.Partner != null) credit(contract.Partner, share);
            long net = gross - fee - share;
            int due = month + channel.Term;
            if (channel.Term > 0 && net > 0) Invoices.Add(new(due, net));
            else received += net;
            LastChannelPostings.Add(new(month, channel.Kind, channel.Recipient, channel.ExternalVendor, gross, fee, share,
                due, own ? 0 : channel.Rate, own ? 0 : channel.RenewalRate, units, deliveryCost, channel.VersionStore));
        }
        received += Invoices.Where(invoice => invoice.DueMonth <= month).Sum(invoice => invoice.Amount);
        Invoices.RemoveAll(invoice => invoice.DueMonth <= month);
        Received += received;
        LastMonth = month;
        if (managed)
        {
            if (qualified + returned > 0)
            {
                household.DmRetailDelivered(region, product, dynamicReceipt, checked((int)(qualified + returned)), checkoutUnit,
                    platform, system?.SystemId, system?.MajorVersion ?? 0);
                if (refunds > 0) household.DmRetailRefund(dynamicReceipt, dynamicReceipt + "/refund", checked(refunds * 100), revoke: true);
            }
            if (renewals > 0)
                household.DmRetailDelivered(region, renewalProduct, dynamicReceipt + "/renewal", checked((int)renewals), checkoutUnit,
                    platform, system?.SystemId, system?.MajorVersion ?? 0);
        }
        return received;

        int DynamicLimit(string sku, long requested) => household.DmRetailLimit(region, sku,
            (int)Math.Min(int.MaxValue, requested), checkoutUnit, platform, system?.SystemId, systemMajor: system?.MajorVersion ?? 0);
    }

    private static long Whole(double amount, out double carry)
    {
        long whole = checked((long)Math.Floor(amount));
        carry = amount - whole;
        return whole;
    }
}
