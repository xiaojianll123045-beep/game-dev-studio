internal static partial class Program
{
    private static readonly DmTrustContext Market = new("middle", "US", "game");
    private static readonly DmTrustIdentity Vendor = new(DmTrustSubjectKind.Company, "vendor");
    private static void Evidence(DmTrustState state, string id, string work, DmTrustAxis axis,
        double value = 0, double weight = 1, int observed = 0, DmTrustPromise promise = null, int delay = 1, double representation = 1)
    {
        Check(DmTrust.Enqueue(state, new()
        {
            Id = id, WorkId = work, SourceEconomyId = "US", ObservedMonth = observed, Weight = weight,
            Representativeness = representation, Quality = axis == DmTrustAxis.Q ? value : null,
            Service = axis == DmTrustAxis.S ? value : null, Affinity = axis == DmTrustAxis.A ? value : null,
            Promise = promise, Attributions = [new(Vendor.Kind, Vendor.Id, axis)]
        }, [new(Market, "press", "press-1", delay)]), $"accepted evidence {id}");
    }

    private static void QualityPromise()
    {
        var config = new DmTrustRules { AlphaPerWeight = .20, MonthlyAlphaLimit = .30, PromiseTolerance = 0 };
        var highClaim = new DmTrustState();
        Evidence(highClaim, "quality", "flagship", DmTrustAxis.Q, .55);
        Evidence(highClaim, "promise", "flagship", DmTrustAxis.T, promise: new("official", .90, .55));
        var result = DmTrust.Freeze(highClaim, 1, config with { MonthlyQualityWeightPerWork = 1 }).Impression(Market, Vendor);
        Near(.51, result.Q.Score, "actual execution updates Q");
        Near(.395, result.T.Score, "reacts to official gap with monthly cap");
        Console.WriteLine($"  blowhigh Q={result.Q.Score:R} T={result.T.Score:R}");
        var honest = new DmTrustState();
        Evidence(honest, "actual", "indie", DmTrustAxis.Q, .70, representation: .5);
        Evidence(honest, "outcome", "indie", DmTrustAxis.T, promise: new("store", .65, .70));
        var honestResult = DmTrust.Freeze(honest, 1, config with { Prior = .85 }).Impression(Market, Vendor);
        Near(.835, honestResult.Q.Score, "small work has lower representativeness");
        Near(.85, honestResult.T.Score, "ordinary honest delivery leaves old T");
        var spam = new DmTrustState();
        Evidence(spam, "negative", "flagship", DmTrustAxis.T, promise: new("official", .90, .55));
        Near(.395, DmTrust.Freeze(spam, 1, config).Impression(Market, Vendor).T.Score, "spam baseline");
        for (int i = 0; i < 12; i++)
            Evidence(spam, "low-" + i, "small", DmTrustAxis.T, observed: 1, promise: new("same-claim", .1, .9));
        var spamResult = DmTrust.Freeze(spam, 2, config).Impression(Market, Vendor);
        // Compare a same-month control so normal evidence decay cannot mimic spam influence.
        var control = new DmTrustState();
        Evidence(control, "negative", "flagship", DmTrustAxis.T, promise: new("official", .90, .55));
        Near(DmTrust.Freeze(control, 2, config).Impression(Market, Vendor).T.Score.Value, spamResult.T.Score, "neutral repeated delivery gives zero improvement");
        Equal(2, spamResult.T.Samples, "identical promise observations deduplicate");
        var mass = new DmTrustState();
        for (int i = 0; i < 12; i++)
            Evidence(mass, "breach-" + i, "flagship", DmTrustAxis.T, promise: new("claim-" + i, .9, .55));
        Near(.395, DmTrust.Freeze(mass, 1, config).Impression(Market, Vendor).T.Score, "independent negative events still capped");
    }

    private static void MediaAndDelay()
    {
        var state = new DmTrustState();
        Evidence(state, "quality", "work", DmTrustAxis.Q, .7);
        var control = Reload(state);
        Check(DmTrust.PublishSignal(state, new("media", Market, "work", DmTrustSignalKind.MediaExpectation, 1, .9)), "publish media signal");
        var expected = DmTrust.Freeze(state, 1).Expect(Market, [Vendor], workId: "work");
        var plain = DmTrust.Freeze(control, 1).Expect(Market, [Vendor], workId: "work");
        Check(expected.ExpectedQuality > plain.ExpectedQuality, "media raises expectations");
        Check(expected.Disappointment(.55) > plain.Disappointment(.55), "media increases perceived let-down");
        Equal(plain.Impression.Q, expected.Impression.Q, "identical actual quality");
        Check(expected.OfficialTarget == null && expected.Impression.T.Score == null, "media supplies no formal promise");
        Evidence(state, "bad-review", "work", DmTrustAxis.Q, .1, observed: 1, delay: 2);
        Check(!DmTrust.Enqueue(state, new() { Id = "bad-review", WorkId = "work", SourceEconomyId = "US", Quality = 0, Attributions = [new(Vendor.Kind, Vendor.Id, DmTrustAxis.Q)] },
            [new(Market, "another-paper", "new-source")]), "duplicate evidence rejected");
        var before = DmTrust.Freeze(state, 2).Expect(Market, [Vendor], workId: "work");
        var controlBefore = DmTrust.Freeze(control, 2).Expect(Market, [Vendor], workId: "work");
        Equal(controlBefore.Impression.Q, before.Impression.Q, "pending negative review does not change present Q");
        var resumed = Reload(state);
        Equal(before, DmTrust.Freeze(resumed, 2).Expect(Market, [Vendor], workId: "work"), "same frozen month on reload");
        var arrived = DmTrust.Freeze(state, 3).Expect(Market, [Vendor], workId: "work");
        Equal(arrived, DmTrust.Freeze(resumed, 3).Expect(Market, [Vendor], workId: "work"), "due propagation replay");
        Check(arrived.Impression.Q.Score < DmTrust.Freeze(control, 3).Impression(Market, Vendor).Q.Score, "Q falls after review arrival");
    }

    private static void StabilityServiceAffinity()
    {
        var state = new DmTrustState();
        var rules = new DmTrustRules { MonthlyQualityWeightPerWork = 3, WindowQualityWeightPerWork = 3, StabilityWeightPerWork = 2 };
        // Inject the specified old S as the prior to isolate the update from age/decay.
        var service = new DmTrustState();
        Evidence(service, "s-new", "support", DmTrustAxis.S, .9, .8, 1);
        var serviceScore = DmTrust.Freeze(service, 2, rules with { Prior = .60 }).Impression(Market, Vendor).S.Score;
        Evidence(state, "affinity", "work", DmTrustAxis.A, .30, observed: 1);
        Evidence(state, "qa", "a", DmTrustAxis.Q, .60, observed: 1);
        Evidence(state, "qb1", "b", DmTrustAxis.Q, .80, observed: 1);
        Evidence(state, "qb2", "b", DmTrustAxis.Q, .80, observed: 1);
        var fewer = Reload(state);
        Evidence(state, "qc", "c", DmTrustAxis.Q, 1, observed: 1);
        var result = DmTrust.Freeze(state, 2, rules).Impression(Market, Vendor);
        Near(.80, result.V.Score, "three distinct weighted works");
        Equal(3, result.V.Samples, "two independent experiences with b still count as one work");
        Near(.66, serviceScore, "service fixed point");
        Near(.45, result.A.Score, "affinity fixed point");
        var reduced = DmTrust.Freeze(fewer, 2, rules).Impression(Market, Vendor).V;
        Check(reduced.Score == null && reduced.Samples == 2, "V unknown below comparable work threshold");
        Console.WriteLine($"  V={result.V.Score:R} S={serviceScore:R} A={result.A.Score:R} reduced_V=unknown");
    }

    private static void PriceAlternatives()
    {
        var state = new DmTrustState();
        Evidence(state, "experience", "work", DmTrustAxis.Q, .8);
        var q = DmTrust.Freeze(state, 1).Impression(Market, Vendor).Q;
        var buyer = Buyer(25_000);
        double Choice(long price, bool competing)
        {
            var rows = new List<DmExposureListing> { List(Game("a", "a", null, price)) };
            if (competing) rows.Add(List(Game("b", "b", null, 5000)));
            var result = DmExposureDecision.Decide(DmExposurePools.Freeze(29, 1, rows), buyer, 0, Allow);
            return result.Actions.Single(a => a.Target?.ScopeId == "a").Probability;
        }
        double low = Choice(5000, false), high = Choice(15_000, false), withAlternative = Choice(5000, true);
        Check(low > high, $"price changes choice: {low:R} vs {high:R}");
        Check(low > withAlternative, $"substitute changes choice: {low:R} vs {withAlternative:R}");
        Equal(q, DmTrust.Freeze(state, 1).Impression(Market, Vendor).Q, "price and substitutes do not rewrite Q");
    }
}
