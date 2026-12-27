#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public partial class DmBusinessProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            string profile = System.Environment.GetEnvironmentVariable("DM_BUSINESS_PROFILE");
            string userDirectory = System.IO.Path.GetFullPath(OS.GetUserDataDir());
            if (string.IsNullOrEmpty(profile) || !userDirectory.StartsWith(System.IO.Path.GetFullPath(profile) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Procurement probe requires the isolated workspace profile configured by run.ps1");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.TutorialCompleted = true;
            GD.Seed(20261215);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(20261215);
            game.Founder.HasCreated = true;
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.Paused = true;
            GD.Print($"DM BUSINESS START mvid={typeof(GameManager).Assembly.ManifestModule.ModuleVersionId} user={OS.GetUserDataDir()}");
            game.DmBusinessRunProbe();
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void DmBusinessRunProbe()
    {
        const string productId = "dm-business-probe-office";
        const string metric = "dm.survey.metric.service";
        const string surveyId = "dm-business-probe-survey";
        int assertions = 0;
        void Check(bool condition, string detail)
        {
            if (!condition) throw new InvalidOperationException($"DM BUSINESS m{GameMonth}: {detail}");
            assertions++;
        }
        Check(HasIndustryCampaign, "industry career fixture");
        var state = DynamicMarket.Business;
        var vendor = _competitor.OperatingStudios.First();
        string vendorId = RivalTechCompany(vendor.Name);
        var roster = new Dictionary<string, AIStudio> { [vendorId] = vendor };
        var system = new SoftwareSystemSupport("dm-business-probe-os", 1);
        var buyer = new DmBusinessBuyer(PlayerTechCompany, HomeRegion, HomeEconomy, MarketBuyer.SmallBusiness,
            60, [new(system, 60, 100, 100)]);
        var release = new SoftwareRelease
        {
            Rating = 95,
            Plan = new()
            {
                DesktopId = productId, Name = "Procurement probe", Year = 2000, Genre = (int)SoftwareCategory.Office,
                Mode = SoftwareMode.Subscription, MonthlyPrice = 10, F09Hosting = SoftwareHostingModel.Managed,
                ProductLine = new() { Targets = [system] }
            },
            ProductLine = new() { SupportedSystems = [system] }
        };
        _rivalProductResearch.SoftwareLibrary.Add(new(CompetitorAI.IndustryStudioId(vendor), release));
        var listing = new SoftwareMarketProduct(release, 100, 1, 95, 90, 1, 1, 0, 0, 1, RegionalPriceTier.Parity);
        var offer = new DmBusinessOffer(listing, vendorId, false);
        int first = Math.Max(1, GameMonth + 1);
        void Open(int month)
        {
            GameMonth = month;
            DynamicMarketMonth = new(month, 20261215);
            DmBusinessOpenMonth();
        }
        decimal Cash() => _res.AvailableForBank(decimal.MaxValue);
        _res.Money = 100_000;
        Open(first);
        _res.OpenMonthlyLedger();
        decimal openingCash = Cash(), openingVendor = vendor.Wallet.Available;
        float expenseBeforeFunding = _res.MonthlyExpense, capitalBeforeFunding = _res.MonthlyCapitalOutflow;
        double recognizedBeforeFunding = Kernel.Finance.Pending.DmBusinessExpense;
        decimal Restricted() => DmCoreRestrictedAssets(PlayerTechCompany);
        (decimal Restricted, double Nav, double Book, double Credit) Assets()
        {
            int month = GameMonth;
            try
            {
                GameMonth = first; // Hold the appraisal date steady across the procurement milestones.
                return (Restricted(), CapitalDivisionValuation().Nav, ReadCompanyValuation(0, null).BookEquity, CapitalQuote(0).Credit);
            }
            finally { GameMonth = month; }
        }
        IndustryKernelStatement Statement()
        {
            var finance = JsonSerializer.Deserialize<IndustryKernelFinance>(JsonSerializer.Serialize(Kernel.Finance));
            return finance.Close(KernelRules, first, (double)Cash(), IndustryCompanyDebt, 0, restrictedAssets: Restricted());
        }
        static bool Near(double found, double expected) => Math.Abs(found - expected) < .001;
        var openingAssets = Assets();
        var openingStatement = Statement();
        var mandate = new DmBusinessMandate(PlayerTechCompany, nameof(SoftwareCategory.Office), 5_000_000, 60);
        DmBusinessTender(state, buyer, SoftwareCategory.Office, mandate, null, [offer], roster, first);
        var row = state.Licenses.Values.Single();
        long funded = row.Quote.PriceCents;
        Check(row.Quote.Seats == 60 && row.StartMonth == first + 2 && row.SeatsActive == 0, "purchase locks seats pending staged deployment");
        Check(row.EscrowCents == funded && openingCash - Cash() == funded / 100m, "exact buyer wallet debit and matching escrow");
        Check(_res.MonthlyExpense - expenseBeforeFunding == funded / 100f && _res.MonthlyCapitalOutflow - capitalBeforeFunding == funded / 100f,
            "cash expense subtotal and capital outflow at funding");
        Check(vendor.Wallet.Available == openingVendor && Kernel.Finance.Pending.DmBusinessExpense == recognizedBeforeFunding, "funding is neither vendor revenue nor operating expense");
        var lockedAssets = Assets();
        var lockedStatement = Statement();
        Check(lockedAssets.Restricted - openingAssets.Restricted == funded / 100m && DmCoreRestrictedAssets(vendorId) == 0,
            "only buyer owns the restricted balance");
        Check(Near(lockedAssets.Nav, openingAssets.Nav) && Near(lockedAssets.Book, openingAssets.Book),
            "funding preserves live division NAV and company book equity");
        Check(openingAssets.Credit > 0 && lockedAssets.Credit < openingAssets.Credit && lockedStatement.Credit < openingStatement.Credit,
            "escrow is excluded from live and statement borrowing capacity");
        Check(lockedStatement.RestrictedAssets == lockedAssets.Restricted && Near(lockedStatement.Assets - openingStatement.Assets, funded / 100d) &&
            Near(lockedStatement.OperatingExpense, openingStatement.OperatingExpense) && Near(lockedStatement.Profit, openingStatement.Profit),
            "funding changes the asset classification and preserves operating expense and profit");
        DmBusinessTender(state, buyer, SoftwareCategory.Office, mandate, null, [offer], roster, first);
        Check(state.Ledger.Count == 1 && Cash() == openingCash - funded / 100m, "repeated tender does not debit");
        GD.Print($"DM BUSINESS FUND cash={Cash()} escrow_cents={funded} vendor_delta={vendor.Wallet.Available - openingVendor}");

        int start = row.StartMonth;
        var scope = new DmSurveyScope(metric, [HomeEconomy], nameof(SoftwareCategory.Office), "Computer", "organization");
        var terms = new DmSurveyTerms(scope, DmSurveyMethod.Convenience, start, start + 1, start, start + 1, start + 2, start + 3, start + 3, 1, 1, 0, 1, 0);
        var survey = new DmSurveyContract { Id = surveyId, Buyer = PlayerTechCompany, Supplier = vendorId,
            BuyerConfirmed = true, SupplierConfirmed = true, Status = DmSurveyContractStatus.Signed, Periods = [new() { Terms = terms }] };
        DynamicMarket.Survey.Contracts.Add(surveyId, survey);
        Check(!DmBusinessAuthorizeInterview(surveyId, metric, start + 2), "interview authorization rejects out-of-window date");
        Check(DmBusinessAuthorizeInterview(surveyId, metric, start + 1), "signed contract allows explicit interview authorization");
        Open(start);
        float expenseBeforeService = _res.MonthlyExpense;
        DmBusinessSettle(state, row, buyer, offer, roster, start);
        long firstPaid = row.PaidCents;
        Check(row.SeatsActive == 30 && firstPaid > 0 && firstPaid < funded / row.Quote.TermMonths, "first tranche pays only accepted seats");
        Check(release.ProductLine.ContractReceipts * 100 == firstPaid && vendor.Wallet.Available - openingVendor == firstPaid / 100m,
            "supplier ledger, wallet, and buyer settlement agree");
        Check(Cash() == openingCash - funded / 100m && _res.MonthlyExpense == expenseBeforeService &&
            Kernel.Finance.Pending.DmBusinessExpense - recognizedBeforeFunding == firstPaid / 100d, "service recognizes expense without repeating cash debit");
        Check(release.ProductLine.Contracts.Count == 0 && release.ProductLine.RetailOrders == 0 && release.ProductLine.ActiveRetailUsers == 0,
            "new seats do not feed legacy B05 or retail tallies");
        var acceptedAssets = Assets();
        var acceptedStatement = Statement();
        Check(lockedAssets.Restricted - acceptedAssets.Restricted == firstPaid / 100m &&
            Near(lockedAssets.Nav - acceptedAssets.Nav, firstPaid / 100d) && Near(lockedAssets.Book - acceptedAssets.Book, firstPaid / 100d),
            "paid tranche reduces restricted assets and equity by actual cost");
        Check(Near(acceptedStatement.OperatingExpense - lockedStatement.OperatingExpense, firstPaid / 100d) &&
            Near(lockedStatement.Profit - acceptedStatement.Profit, firstPaid / 100d) &&
            Near(acceptedAssets.Credit, lockedAssets.Credit) && acceptedStatement.Credit <= lockedStatement.Credit + .001,
            "paid service costs post once and remaining escrow does not raise credit");
        var samples = DynamicMarketMonth.PermittedSurveySamples.ToArray();
        Check(samples is [{ AuthorizedContract: surveyId, MayPublish: false, Positive: true }], "observed SLA sample has specific private authorization");
        DmSurveySample[] Draw(string provider, string contract, bool publish = false) =>
            DmSurveySampling.Draw(samples, [], terms, provider, surveyId, start, 20261215, 10, publish, contract);
        Check(Draw(vendorId, surveyId).Length == 1 && Draw(vendorId, "other").Length == 0 && Draw("other", surveyId).Length == 0 &&
            Draw(vendorId, surveyId, true).Length == 0, "same-provider sibling, other provider, and publication cannot draw sample");
        Check(DmBusinessRevokeInterview(surveyId) && !DmSurveySampleConsent(samples.Single()), "withdrawal invalidates already captured sample");
        GD.Print($"DM BUSINESS ACCEPT seats={row.SeatsActive} paid_cents={firstPaid} restricted_samples={samples.Length}");

        // Persist the production DTO and read it back, then replay the already posted installment.
        const string save = "user://dm-business-ledger.json";
        string saved = JsonSerializer.Serialize(state);
        using (var file = Godot.FileAccess.Open(save, Godot.FileAccess.ModeFlags.Write))
        {
            Check(file != null, "open isolated procurement ledger save");
            file.StoreString(saved);
        }
        state = JsonSerializer.Deserialize<DmBusinessState>(Godot.FileAccess.GetFileAsString(save));
        Check(state.IsValid() && JsonSerializer.Serialize(state) == saved, "serialized ledger round trip");
        DynamicMarket.Business = state;
        row = state.Licenses.Values.Single();
        long serviceBeforeReplay = release.ServiceCosts;
        DmBusinessSettle(state, row, buyer, offer, roster, start);
        Check(JsonSerializer.Serialize(state) == saved && release.ServiceCosts == serviceBeforeReplay &&
            vendor.Wallet.Available - openingVendor == firstPaid / 100m, "same month after load does not repeat settlement or deployment cost");

        Check(Assets() == acceptedAssets && Near(Statement().OperatingExpense, acceptedStatement.OperatingExpense),
            "load and installment replay preserve valuation and expense");
        Open(start + 1);
        release.B05UnpaidHostingCloses = 1;
        DmBusinessSettle(state, row, buyer, offer, roster, start + 1);
        Check(row.SeatsActive == 60 && row.PaidCents == firstPaid &&
            state.Ledger.Last() is { Outcome: DmBusinessOutcome.ServicePaid, Cents: 0, Cause: "service_credit" }, "SLA miss zeroes payment after full seat acceptance");
        Check(DynamicMarketMonth.PermittedSurveySamples.Count == 0 && vendor.Wallet.Available - openingVendor == firstPaid / 100m,
            "revoked interview remains silent and discounted installment does not pay seller");
        Check(Assets() == acceptedAssets && Near(Statement().OperatingExpense, acceptedStatement.OperatingExpense),
            "fully credited installment preserves valuation and expense");
        Open(start + 2);
        release.F09ServiceEnded = true;
        DmBusinessSettle(state, row, buyer, null, roster, start + 2);
        Check(row.End == DmBusinessEnd.VendorUnavailable && row.SeatsActive == 0 && row.EscrowCents == 0 &&
            row.RefundedCents + firstPaid == funded && Cash() == openingCash - firstPaid / 100m && state.IsValid(), "refund reconciles exact wallet and terminates seats");
        var refundedAssets = Assets();
        var refundedStatement = Statement();
        Check(refundedAssets.Restricted == openingAssets.Restricted && refundedStatement.RestrictedAssets == openingStatement.RestrictedAssets &&
            Near(refundedAssets.Nav, acceptedAssets.Nav) && Near(refundedAssets.Book, acceptedAssets.Book),
            "refund converts remaining restricted assets to cash while preserving equity");
        Check(Near(refundedStatement.OperatingExpense, acceptedStatement.OperatingExpense) && Near(refundedStatement.Profit, acceptedStatement.Profit),
            "escrow refund has no effect on expense or profit");
        Check(refundedAssets.Credit > lockedAssets.Credit && refundedAssets.Credit < openingAssets.Credit &&
            refundedStatement.Credit < openingStatement.Credit, "refund restores only cash collateral and credit stays below baseline");
        var refundCash = Cash();
        int entries = state.Ledger.Count;
        DmBusinessSettle(state, row, buyer, null, roster, start + 2);
        Check(Cash() == refundCash && state.Ledger.Count == entries, "refund replay produces no cash or ledger entry");
        Check(DmBusinessCloseMonth([]) && DmBusinessCloseMonth([]) && state.ClosedMonth == start + 2 && state.Ledger.Count == entries,
            "top-level close replay remains idempotent");
        GD.Print($"DM BUSINESS REFUND cents={row.RefundedCents} buyer_net_cents={(openingCash - Cash()) * 100m} vendor_net_cents={(vendor.Wallet.Available - openingVendor) * 100m}");
        Check(Assets() == refundedAssets && Near(Statement().OperatingExpense, refundedStatement.OperatingExpense),
            "refund and close replay preserve valuation and expense");
        GD.Print(FormattableString.Invariant($"DM BUSINESS ASSETS restricted={openingAssets.Restricted}->{lockedAssets.Restricted}->{acceptedAssets.Restricted}->{refundedAssets.Restricted} nav={openingAssets.Nav:F2}->{lockedAssets.Nav:F2}->{acceptedAssets.Nav:F2}->{refundedAssets.Nav:F2} credit={openingAssets.Credit:F2}->{lockedAssets.Credit:F2}->{acceptedAssets.Credit:F2}->{refundedAssets.Credit:F2} operating_delta={refundedStatement.OperatingExpense - openingStatement.OperatingExpense:F2}"));
        GD.Print($"DM BUSINESS PASS assertions={assertions}");
    }
}
#endif
