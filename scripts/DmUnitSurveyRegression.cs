#if DEBUG
using System;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    internal void VerifyDmCheckoutFollowUpRegression()
    {
        int month = GameMonth;
        const string economy = "USA", vendor = "retail-vendor", product = "retail-pc", currency = "legacy-market-cent";
        const string project = "checkout-regression", reportId = "checkout-regression-report";
        string region = EconomicRegionCatalog.ForEconomy(economy);
        string supplier = PlayerTechCompany;
        var terms = new DmSurveyTerms(new(DmUnitSurveyClassification.Stockout, [economy], "hardware", nameof(Platform.PC), "household"),
            DmSurveyMethod.Convenience, month, month, month, month, month, month, month, 8, 1, 0, 100, 0);
        var period = new DmSurveyPeriod { Terms = terms, Escrow = 100 };
        var contract = new DmSurveyContract { Id = project, Buyer = "checkout-buyer", Supplier = supplier,
            Status = DmSurveyContractStatus.Signed, BuyerConfirmed = true, SupplierConfirmed = true, Periods = [period] };
        var quote = new DmUnitMarketQuote(economy, region, product, currency, 100, vendor);
        var span = new DmCountryHouseholdSpan("checkout-source", 0, 100_000_000);
        var rows = new DmUnitSurveyMarketEvent[] { new(quote, DmUnitMarketOutcome.Stockout, span, month),
            new(quote with { UnitMinor = 120 }, DmUnitMarketOutcome.Purchased, span, month) };
        var reordered = rows.Reverse().SelectMany(row => new[] { row with { Households = span with { Count = 50_000_000 } },
            row with { Households = span with { Start = 50_000_000, Count = 50_000_000 } }, row }).ToArray();
        var single = DmUnitSurveyCollection.Invite(rows, contract, period, month, 42, 96);
        var first = DmUnitSurveyCollection.Invite(reordered, contract, period, month, 42, 32);
        var rest = DmUnitSurveyCollection.Invite(reordered, contract, period, month, 42, 64, 32);
        Check(single.Invited == 96 && single.Refused == first.Refused + rest.Refused && single.Silent == first.Silent + rest.Silent &&
            single.Responses.SequenceEqual(first.Responses.Concat(rest.Responses)) &&
            single.Contacts.SequenceEqual(first.Contacts.Concat(rest.Contacts)) &&
            single.Responses.Length == single.Invited - single.Refused - single.Silent &&
            single.Refused > 0 && single.Silent > 0 && single.Responses.All(r => !r.Positive),
            "Checkout replies changed with batching or a paid purchase did not resolve shortage");
        var multiSku = rows.Append(new(quote with { ProductId = "second-pc", VendorId = "second-vendor" },
            DmUnitMarketOutcome.Stockout, span with { Count = 1 }, month)).ToArray();
        var ranks = DmUnitSurveySampling.Draw(rows, 42, "household-union", 0, 96);
        Check(ranks.Distinct().Count() == 96 && ranks.SequenceEqual(DmUnitSurveySampling.Draw(multiSku, 42, "household-union", 0, 96)) &&
            DmUnitSurveySampling.Match(multiSku, [new(span.SourceId, 0)]).Single().Value.Length == 2,
            "A second SKU added a household to the invitation frame or was lost during matching");
        Check(DmUnitSurveyCollection.Invite(rows, null, period, month, 42, 96).Invited == 0 &&
            DmUnitSurveyCollection.Invite(rows.Select(r => r with { Month = month + 1 }).ToArray(), contract, period, month, 42, 96).Invited == 0 &&
            DmUnitSurveyCollection.Invite([new(quote, DmUnitMarketOutcome.Purchased, span)], contract, period, month, 42, 96).Invited == 0,
            "Uncontracted or incorrectly dated retail evidence opened an invitation");
        var retail = new DmCoreMonth(month, 42) { Retail = new DmRetailMonth { Closed = true, Offers = new() } };
        retail.Retail.Offers.Add(product, new(region, product, "hardware", DmExposureProductKind.Hardware, quote.UnitMinor)
            { PlatformId = nameof(Platform.PC), VendorId = vendor });
        retail.UnitMarketEvidence.Record(quote, DmUnitMarketOutcome.Stockout, span);
        retail.UnitMarketEvidence.Record(quote with { VendorId = "unverified-vendor" }, DmUnitMarketOutcome.Purchased, span);
        var signedRuns = ReadCheckoutRuns(retail, contract, period, period.Version, supplier, null, 96);
        Check(signedRuns.Count == 1 && signedRuns[0].Month == month && signedRuns[0].Quote.VendorId == vendor &&
            ReadCheckoutRuns(retail, null, period, period.Version, supplier, null, 96).Count == 0 &&
            ReadCheckoutRuns(retail, contract, period, period.Version + 1, supplier, null, 96).Count == 0,
            "Retail evidence ignored contract, month, version, or verified vendor scope");

        var book = DmSurveyBook;
        book.Contracts.Add(project, contract);
        long previousSequence = book.CheckoutResponseSequence;
        var source = single.Responses[0];
        var household = new DmUnitSurveyHousehold(source.HouseholdSource, source.HouseholdSlot);
        const string path = "user://dm-checkout-regression.json";
        try
        {
            var sample = DmUnitSurveyConsent.Record(book, [source]).Single();
            Check(DmUnitSurveyConsent.Record(book, [source]).Length == 0 &&
                !DmUnitSurveyConsent.Allows(sample, new DmSurveyState().CheckoutResponses),
                "Replayed or unsigned household evidence was accepted");
            var view = DmSurveySampling.Summarize(reportId, terms, [sample], month);
            book.Reports.Add(reportId, new(view, supplier, false, false, true, [sample]));
            Check(view.Sources.SequenceEqual(new[] { DmUnitSurveyConsent.Source }) &&
                GetDmSurveyReportsFor(supplier, null, month).Any(r => r.Id == reportId) &&
                !GetDmSurveyReportsFor("checkout-outsider", null, month).Any(r => r.Id == reportId),
                "Checkout evidence leaked its token or escaped company authorization");
            var old = book.CheckoutResponses.Values.Single(r => r.ContractId == project);
            Check(!DmUnitSurveyConsent.Revoke(book, household with { Slot = household.Slot + 1 }, old.EvidenceId, month) &&
                DmUnitSurveyConsent.Revoke(book, household, old.EvidenceId, month) && !DmSurveySampleConsent(sample) &&
                !GetDmSurveyReportsFor(supplier, null, month).Any(r => r.Id == reportId), "Revoked report remained readable");
            Check(DmUnitSurveyConsent.Record(book, [source]).Length == 0, "A replayed reply restored withdrawn consent");
            Check(DmUnitSurveyConsent.Record(book, [source with { InvitationAttempt = 1 }], voluntary: true).Length == 0,
                "Same-period voluntary reauthorization added a second sample");
            var renewed = book.CheckoutResponses.Values.Single(r => r.ContractId == project && !r.Revoked);
            Check(renewed.ConsentOnly && renewed.EvidenceId != old.EvidenceId &&
                !DmSurveySampleConsent(DmUnitSurveyConsent.ToSample(renewed)) && !DmSurveySampleConsent(sample),
                "Same-month opt-in reactivated a revoked sample");
            VerifyCheckoutContactHistory(book, contract, period, rows[0], household);
            contract.Status = DmSurveyContractStatus.Closed;
            period.Status = DmSurveyPeriodStatus.Refunded;
            period.Escrow = 0;
            period.SettledMonth = month;
            SaveFileIO.WriteAtomic(path, BuildSaveJson());
            long sequence = book.CheckoutResponseSequence;
            Check(SaveFileIO.TryGetSummary(path, out _) && SaveFileIO.TryGetSummary(path, out _) &&
                book.CheckoutResponseSequence == sequence, "Save preview changed authorization state");
            using var save = SaveFileIO.Read(path);
            SaveFileIO.LoadRoot(save.RootElement, out _, out var loaded);
            var restored = loaded.Kernel.DynamicMarket.Survey;
            Check(restored.CheckoutResponseSequence == sequence && restored.CheckoutResponses[renewed.EvidenceId] == renewed &&
                restored.CheckoutContacts.SequenceEqual(book.CheckoutContacts) &&
                !DmUnitSurveyConsent.Allows(DmUnitSurveyConsent.ToSample(renewed), restored.CheckoutResponses) &&
                !DmUnitSurveyConsent.Allows(sample, restored.CheckoutResponses) &&
                restored.Reports[reportId].View.Sources.SequenceEqual(view.Sources), "Formal save load changed household consent or report");
            var restoredContract = restored.Contracts[project];
            Check(DmUnitSurveyContacts.Excluded(restored, restoredContract, restoredContract.Periods[0], month + 3)
                .Contains(new DmUnitSurveyHousehold("checkout-history", 2)), "Reload reopened the completed silent retry");
            restored.CheckoutResponses.Clear();
            Check(!DmUnitSurveyConsent.Allows(sample, restored.CheckoutResponses), "Missing consent authorized a retained sample");
        }
        finally
        {
            book.Reports.Remove(reportId);
            book.Contracts.Remove(project);
            book.CheckoutContacts.RemoveAll(c => c.Contract == project);
            foreach (var key in book.CheckoutResponses.Where(r => r.Value.ContractId == project).Select(r => r.Key).ToArray())
                book.CheckoutResponses.Remove(key);
            book.CheckoutResponseSequence = previousSequence;
        }

        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }

    private static void VerifyCheckoutContactHistory(DmSurveyState book, DmSurveyContract contract, DmSurveyPeriod period,
        DmUnitSurveyMarketEvent example, DmUnitSurveyHousehold withdrawn)
    {
        int month = example.Month;
        string metric = period.Terms.Scope.Metric;
        var originalTerms = period.Terms;
        var answered = new DmUnitSurveyHousehold("checkout-history", 0);
        var refused = answered with { Slot = 1 };
        var silent = answered with { Slot = 2 };
        book.CheckoutContacts.AddRange([
            new(contract.Id, period.Index, metric, month, answered.Source, answered.Slot, DmUnitSurveyReply.Agreed),
            new(contract.Id, period.Index, metric, month, refused.Source, refused.Slot, DmUnitSurveyReply.Refused),
            new(contract.Id, period.Index, metric, month, silent.Source, silent.Slot, DmUnitSurveyReply.Silent)]);
        if (DmUnitSurveyContacts.Excluded(book, contract, period, month + 1).Intersect(new[] { answered, refused, silent, withdrawn }).Count() != 4)
            throw new InvalidOperationException("Prior contacts did not block invitations during the next full month");
        var laterPeriod = new DmSurveyPeriod { Index = period.Index + 1, Terms = period.Terms };
        if (!DmUnitSurveyContacts.Excluded(book, contract, laterPeriod, month + 1).Contains(withdrawn))
            throw new InvalidOperationException("A new contract period bypassed household withdrawal");
        period.Terms = originalTerms with { ObserveThrough = month + 2 };
        period.Version++;
        try
        {
            var rows = new[] { example with { Month = month + 2, Households = new(answered.Source, 0, 3) },
                example with { Month = month + 2, Households = new(withdrawn.Source, withdrawn.Slot, 1) } };
            var retry = DmUnitSurveyCollection.Invite(rows, contract, period, month + 2, 42, 10,
                excluded: DmUnitSurveyContacts.Excluded(book, contract, period, month + 2));
            if (retry.Contacts is not [{ } contact] || contact.Source != silent.Source || contact.Slot != silent.Slot ||
                DmUnitSurveyContacts.Cost(retry.Contacts, 7) != 7 || DmUnitSurveyContacts.Cost(null, 7) != 0)
                throw new InvalidOperationException("A revised period charged for blocked households or missed the one silent retry");
            book.CheckoutContacts.Add(contact);
            var replay = DmUnitSurveyCollection.Invite(rows, contract, period, month + 2, 42, 10,
                excluded: DmUnitSurveyContacts.Excluded(book, contract, period, month + 2));
            var outside = DmUnitSurveyCollection.Invite(rows.Select(row => row with { Month = month + 3 }).ToArray(),
                contract, period, month + 3, 42, 10);
            if (replay.Invited != 0 || DmUnitSurveyContacts.Cost(replay.Contacts, 7) != 0 || outside.Invited != 0)
                throw new InvalidOperationException("Repeated or out-of-window invitations were chargeable");
        }
        finally { period.Version--; period.Terms = originalTerms; }
    }
}
#endif
