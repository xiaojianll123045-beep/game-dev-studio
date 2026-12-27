internal static partial class Program
{
    private const string Seat = "primary";
    private static DmCohortLayer Layer(string id, long count, long wallet) =>
        new() { Id = id, Count = count, WalletMinor = wallet, TimeMinutes = 180, Attention = 15 };
    private static DmCohortGroup Group(string id, params DmCohortLayer[] layers) =>
        new() { Id = id, EconomyId = "US", ClassId = "middle", PurposeId = "fun", CurrencyId = "USD", Layers = [..layers] };
    private static void Grant(DmCohortLayer layer, string scope) =>
        layer.Entitlements.Add(scope, new(scope, scope, Seat, "order-" + scope, 0));

    private static void Capacity()
    {
        var poor = Layer("poor", 50, 1000);
        var rich = Layer("rich", 50, 19000);
        Grant(poor, "A"); Grant(poor, "B");
        var state = new DmCohortState { Groups = [Group("a", poor), Group("b", rich)] };
        var policy = new DmCohortCapacityPolicy(2, 2, 1);
        var report = DmCohortService.Compact(state, "US", 0, policy, pendingBranches: 1, optionalWork: 7);
        Equal(1, report.GroupsAfter, "groups merge at capacity");
        Equal(2, report.ExactLayers, "precise layers survive");
        Equal(7L, report.DeferredOptional, "optional work deferred");
        Check(DmCohortService.WorkBatches(state, "US", policy).All(x => !x.AllowOptional && x.Layers.Length == 1), "bounded batches retain branch reserve");
        var layers = state.Groups.Single().Layers;
        Equal(100L, layers.Sum(x => x.Count), "population conserved");
        Equal(1_000_000L, layers.Sum(x => x.Count * x.WalletMinor), "wallet conserved");
        Equal(50L, layers.Where(x => DmCohortService.CheckAction(x, new(9000, 0), 0) == DmCohortEligibility.Yes).Sum(x => x.Count), "only rich half qualifies");
        long Joint() => layers.Where(x => DmCohortService.HasJointLicenses(x, ["A", "B"], Seat, 0) == DmCohortEligibility.Yes).Sum(x => x.Count);
        Equal(50L, Joint(), "overlap proven");
        poor.Entitlements.Remove("B"); Grant(rich, "B");
        Equal(0L, Joint(), "same marginals are mutually exclusive");
        DmCohortService.Validate(state, 0);
    }

    private static void History()
    {
        var layer = Layer("catalog", 100, 12_000);
        layer.History["65-copy"] = 65;
        layer.HistoryClusters.Add(new("A/B", [new("joint", 25, ["A", "B"]), new("b", 25, ["B"])]));
        var evidence = new DmCohortSplitEvidence { ByCluster = { ["A/B"] = new() { ["joint"] = new(20, DmCohortHistoryEvidenceKind.ExplicitEligibility) } } };
        var split = DmCohortService.Split(layer, 40, 0x139, 2, "choice", 0, "purchase", evidence);
        var replay = DmCohortService.Split(Reload(layer), 40, 0x139, 2, "choice", 0, "purchase", evidence);
        Equal(Hash(split.Selected), Hash(replay.Selected), "history selected branch replay");
        Equal(Hash(split.Remainder), Hash(replay.Remainder), "history remaining branch replay");
        Equal(40L, split.Selected.Count, "selected count");
        Equal(60L, split.Remainder.Count, "remainder count");
        long Hold(DmCohortLayer l, string sku) => DmCohortService.HistoricalHolders(l, sku);
        Equal(65L, Hold(split.Selected, "65-copy") + Hold(split.Remainder, "65-copy"), "65 copies conserved");
        Check(Hold(split.Selected, "65-copy") is >= 5 and <= 40, "historical overlap feasible");
        Equal(20L, Hold(split.Selected, "A"), "verified overlap used");
        Equal(5L, Hold(split.Remainder, "A"), "verified remainder");
        Equal(50L, Hold(split.Selected, "B") + Hold(split.Remainder, "B"), "other marginal conserved");
        Equal(DmCohortEligibility.Unknown, DmCohortService.HasJointLicenses(split.Selected, ["A", "B"], Seat, 2), "historical association is not exact ownership");
        DmCohortService.Validate(new() { Groups = [Group("a", split.Selected, split.Remainder)] }, 2);
        Reject<ArgumentException>(() => DmCohortService.Split(layer, 40, 1, 2, "choice", 0, "purchase", new() { BySku = { ["65-copy"] = new(4, DmCohortHistoryEvidenceKind.ExactAssociation) } }), "impossible lower bound");
    }

    private static void Memory()
    {
        var layer = Layer("memory", 100, 12_000);
        Grant(layer, "owned");
        layer.Categories["game"] = new() { Exposure = .9, Liking = .7, Seeking = .6 };
        DmCohortService.RecordUse(layer, "game", "owned", "series", 0, 90, .8);
        foreach (var (month, stage) in new[] { (6, DmCohortMemoryStage.Active), (7, DmCohortMemoryStage.Cooling),
            (24, DmCohortMemoryStage.Cooling), (25, DmCohortMemoryStage.LongTerm), (60, DmCohortMemoryStage.LongTerm) })
        {
            DmCohortService.AgeMemory(layer, month);
            Equal(stage, layer.Products["owned"].Stage, $"memory stage at {month}");
            Equal(DmCohortEligibility.Yes, DmCohortService.HasLicense(layer, "owned", Seat, month), "right remains eligible");
        }
        Near(.9 * Math.Pow(.97, 60), layer.Categories["game"].Exposure, "soft exposure decay");
        Near(.375 * Math.Pow(.85, 60), layer.Categories["game"].Fatigue, "fatigue decay");
        Equal(60L, layer.Products["owned"].UseMinutes, "long term compresses use minutes");
        Near(0, DmCohortService.Recall(layer, "game", "series"), "summary absent before dormant");
        DmCohortService.AgeMemory(layer, 61);
        Check(!layer.Products.ContainsKey("owned") && !layer.Categories.ContainsKey("game"), "dormant detail compressed");
        Near(.8, DmCohortService.Recall(layer, "game", "series"), "dormant summary recall");
        Equal(DmCohortEligibility.Yes, DmCohortService.HasLicense(layer, "owned", Seat, 61), "dormant use does not revoke right");
        Equal(true, DmCohortService.RevokeOrderRights(layer, "order-owned", 61), "original order revoked");
        Equal(DmCohortEligibility.No, DmCohortService.HasLicense(layer, "owned", Seat, 61), "revocation boundary");
    }

    private static void Shortage()
    {
        const ulong seed = 8; // Fixed fixture, calibrated once against the production selection substream.
        var layer = Layer("shortage", 10, 3000);
        var offer = Game("short", "short", null, 2000) with { UseMinutes = 60 };
        var listing = new DmExposureListing(offer, "US", DmExposureSource.Advertisement);
        var buyer = new DmExposureBuyer(layer.Id, "US", layer.Count, layer.WalletMinor, layer.TimeMinutes)
            { KnowsProduct = _ => true, Fit = _ => 1 };
        DmExposureResult Decide() => DmExposureDecision.Decide(DmExposurePools.Freeze(seed, 0, [listing]), buyer, 0,
            _ => DmExposureEligibility.Allowed, [new("other", DmExposureActionKind.OtherActivity, .25, 30)],
            null);
        var choice = Decide();
        long selected = choice.Actions.Where(x => x.Kind == DmExposureActionKind.Purchase).Sum(x => x.Count);
        Equal(7L, selected, "fixed exposure substream purchase selection");
        Equal(3L, choice.Actions.Where(x => x.Kind != DmExposureActionKind.Purchase).Sum(x => x.Count), "other actions retained");
        var action = new DmCohortAction(2000, 60, Grant: new("right", "short", Seat, "sold", 0));
        DmCohortFulfilment Deliver(DmCohortLayer input) => DmCohortService.PlanFulfilment(input, selected, 4, action, seed, 0, "choice", 0, "buy");
        var result = Deliver(layer);
        Equal(4L, result.Units, "stock limits delivery");
        Equal(8000L, result.TotalPaidMinor, "four paid exactly once");
        Equal(4L, result.Delivered.Count, "delivered branch");
        Equal(3L, result.Blocked.Count, "blocked branch");
        Equal(3L, result.Unselected.Count, "other branch");
        Equal(1000L, result.Delivered.WalletMinor, "after payment");
        Equal(120, result.Delivered.TimeMinutes, "one hour deducted");
        foreach (var untouched in new[] { result.Blocked, result.Unselected, layer })
        {
            Equal(3000L, untouched.WalletMinor, "no debit outside delivery");
            Equal(180, untouched.TimeMinutes, "no time charge outside delivery");
            Equal(0, untouched.Entitlements.Count, "no new license outside delivery");
        }
        Equal(DmCohortEligibility.Yes, DmCohortService.HasLicense(result.Delivered, "short", Seat, 0), "four new rights");
        Equal(Hash(result), Hash(Deliver(Reload(layer))), "proposal replay");
        Equal(Hash(choice), Hash(Decide()), "choice replay");
        Console.WriteLine($"  seed={seed} selection={selected} shortage_sha256={Hash(result)}");
    }

    private static void MonthReplay()
    {
        var initial = new DmCohortState { Groups = [Group("group", Layer("monthly", 50, 100))] };
        var continuous = Reload(initial);
        var checkpointed = Reload(initial);
        for (int month = 0; month < 12; month++)
        {
            void Open(DmCohortState s) => DmCohortService.OpenMonth(s, month, (_, _) => new(50, 180, 15));
            Open(continuous); Open(checkpointed);
            var before = Hash(checkpointed);
            Open(checkpointed);
            Equal(before, Hash(checkpointed), "opening retry does not duplicate resources");
            checkpointed = Reload(checkpointed);
            Equal(Hash(continuous), Hash(checkpointed), $"month {month} replay hash");
        }
        Equal(700L, continuous.Groups.Single().Layers.Single().WalletMinor, "12 monthly increments");
        var stream = new IndustryReplayState { Seed = 0xA10 };
        stream.Get("orders").NextInt64(77);
        var restored = Reload(stream);
        restored.Get("read-only-probe").NextInt64(77);
        Equal(stream.Get("orders").NextInt64(77), restored.Get("orders").NextInt64(77), "independent stream cannot perturb orders");
        Equal(stream.Positions["orders"], restored.Positions["orders"], "positions survive checkpoint");
        Console.WriteLine($"  monthly_cohort_sha256={Hash(continuous)}");
    }

    private static void CombinedResources()
    {
        var layer = Layer("a02", 1, 3000);
        var action = new DmCohortAction(2000, 60, Grant: new("a02", "title", Seat, "order-a02", 0));
        var ok = DmCohortService.PlanFulfilment(layer, 1, 1, action, 2, 0, "plan", 0, "buy/play");
        Equal(1000L, ok.Delivered.WalletMinor, "10 yuan remain");
        Equal(120, ok.Delivered.TimeMinutes, "two hours remain");
        layer.TimeMinutes = 59;
        Equal(DmCohortEligibility.No, DmCohortService.CheckAction(layer, action, 0), "59 minutes excludes action");
        var blocked = DmCohortService.PlanFulfilment(layer, 1, 1, action, 2, 0, "plan", 0, "buy/play");
        Equal(0L, blocked.Units, "short time blocks checkout");
        Equal(3000L, blocked.Blocked.WalletMinor, "short time preserves funds");
    }
}
