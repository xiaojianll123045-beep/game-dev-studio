#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private ReverseEngineeringQa _reverseQa;

    private sealed class ReverseEngineeringQa(bool baseline, IEnumerable<string> buyers)
    {
        private readonly HashSet<string> _buyers = buyers.ToHashSet(StringComparer.Ordinal);
        internal bool Baseline { get; } = baseline;
        internal List<WorldTechTeardownOrder> Quotes { get; } = new();
        internal List<(WorldTechTeardownOrder Quote, bool Accepted)> Teardowns { get; } = new();
        internal List<(WorldTechRestorationOrder Quote, bool Accepted)> Restorations { get; } = new();

        internal void ObserveQuotes(string buyer, IEnumerable<WorldTechTeardownOrder> quotes)
        {
            if (_buyers.Contains(buyer)) Quotes.AddRange(quotes);
        }

        internal void ObserveTeardown(WorldTechTeardownOrder quote, bool accepted)
        {
            if (_buyers.Contains(quote.CompanyId)) Teardowns.Add((quote, accepted));
        }
    }

    internal string QaReverseEngineeringQuarter(bool baseline)
    {
        if (!SteamManager.QaIsolationActive || SteamManager.Initialized || Godot.DisplayServer.GetName() != "headless" ||
            Environment.GetEnvironmentVariable("GDT_QA_REVERSE_ENGINEERING_FIXTURE") != "1" ||
            _reverseQa != null || !HasIndustryCampaign || GameMonth > 1)
            throw new InvalidOperationException("Fresh isolated reverse-engineering QA career required");

        GameMonth = 3;
        var funded = SetupBuyer("QA solvent teardown studio", true);
        var unfunded = SetupBuyer("QA cashless teardown studio", false);
        var buyers = new[] { funded, unfunded };
        var before = buyers.Select(studio => (Wallet: studio.Wallet.Available, Count: studio.CashCompany.CashBook.Vouchers.Count)).ToArray();
        var capture = new ReverseEngineeringQa(baseline, buyers.Select(studio => RivalTechCompany(studio.Name)));

        // Use the same evidence writers that archive real player and software shipments.
        var board = new IndustryHardwareBlueprint { Form = IndustryDevice.Home, Medium = IndustryMedium.Cartridge };
        var hardware = new IndustryHardwareProduct { Id = 8921, LaunchMonth = 2, Name = "QA delivered cartridge console",
            Blueprint = board, ShippedUnits = 1, FirstSale = new() { Month = GameMonth, Units = 1, Players = 1 } };
        Hardware.Products.Add(hardware);
        RecordPlayerFirstHardwareShipmentEvidence(WorldTechnology, hardware, GameMonth);
        RecordSoftwareSample(PlayerTechCompany, "qa/shipped-a", new(StringComparer.Ordinal) { ["2d_v1"] = .8 });
        RecordSoftwareSample(PlayerTechCompany, "qa/shipped-b", new(StringComparer.Ordinal) { ["2d_v1"] = .8 });
        if (MarketRivals.Quarter >= RivalQuarter || Industry.LastRivalReverseEngineeringQuarter >= RivalQuarter)
            throw new InvalidOperationException("The fixture must enter an unsettled production quarter");

        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        _reverseQa = capture;
        try { SettleWorldTechReverseEngineering(); }
        finally { _reverseQa = null; }
        Godot.GD.Print(FormattableString.Invariant($"REVERSE QA COST ms={System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:F3}"));

        var entries = buyers.Select((studio, index) => {
            string buyer = RivalTechCompany(studio.Name);
            var quotes = capture.Quotes.Where(q => q.CompanyId == buyer).ToArray();
            var attempts = capture.Teardowns.Where(row => row.Quote.CompanyId == buyer).ToArray();
            var orders = Industry.TeardownOrders.Where(q => q.CompanyId == buyer).ToArray();
            var vouchers = studio.CashCompany.CashBook.Vouchers.Skip(before[index].Count).ToArray();
            decimal after = studio.Wallet.Available;
            if (!quotes.Any(q => q.SourceKind == "software") || !quotes.Any(q => q.SourceKind == "hardware") ||
                attempts.Length == 0 || !attempts.Where(row => row.Accepted).Select(row => row.Quote).SequenceEqual(orders) ||
                before[index].Wallet - after != orders.Sum(order => (decimal)order.Fee) || vouchers.Length != orders.Length ||
                (index == 0 ? orders.Length == 0 : orders.Length != 0 || attempts.All(row => row.Accepted)))
                throw new InvalidOperationException($"Incomplete reverse-engineering fixture or divergent cash for {buyer}");
            var payments = orders.Select((order, i) => {
                string receipt = PaymentId(order);
                var voucher = vouchers[i];
                if (!HasReverseEngineeringPayment(receipt, buyer, order.OrderedMonth, order.Fee) ||
                    voucher.Source != receipt || voucher.ExactAmount != -(decimal)order.Fee || voucher.Kind != StudioCashKind.Expense)
                    throw new InvalidOperationException($"Wrong reverse-engineering voucher on {buyer}/{order.TechId}");
                return new { Receipt = receipt, Payment = Industry.ReverseEngineeringPayments[receipt] };
            }).ToArray();
            var restorations = capture.Restorations.Where(row => row.Quote.CompanyId == buyer).Select(row => new { row.Quote, row.Accepted });
            return new { Buyer = buyer, Quotes = quotes, Attempts = attempts.Select(row => new { row.Quote, row.Accepted }), Restorations = restorations,
                Orders = orders, Before = before[index].Wallet, After = after, Vouchers = vouchers, Payments = payments };
        }).ToArray();
        return JsonSerializer.Serialize(entries);

        AIStudio SetupBuyer(string name, bool solvent)
        {
            var studio = FundPopulationStartup(EmpireKind.Games, null, name, 2, null, 500000, officeRegion: HomeRegion)
                ?? throw new InvalidOperationException($"Failed to create {name}");
            var legal = PopulationCompany(studio.Name);
            studio.EmployeeCount = 32;
            BindTierOne(legal, studio);
            decimal adjustment = (solvent ? 5000000m : 0m) - studio.Wallet.Available;
            studio.PostCash((double)adjustment, adjustment < 0m ? StudioCashKind.Expense : StudioCashKind.Grant,
                "qa-reverse-opening-budget", exact: adjustment);
            if (FreeReverseEngineeringSlots(RivalTechCompany(studio.Name)) <= 0)
                throw new InvalidOperationException($"No laboratory capacity for {name}");
            return studio;
        }
    }
}
#endif
