#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

public partial class JointCareer
{
    private const string PriceAbWork = "a908ad9e253448e8a0a0f046eb918c72";
    private const GameGenre PriceAbGenre = GameGenre.RPG;

    private async Task ProbePriceAb()
    {
        await Open("price-ab-opening");
        for (int m = 1; m <= 10; m++) await Step(m);
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        var inventory = new GameTradeInventory { Mix = GameTradeMix.PhysicalOnly, AutoReorder = false, GenericPcMedium = IndustryMedium.Disk };
        inventory.MoveStock(game.TradeSkuFor(inventory, Platform.PC, null, 10), 20_000_000);
        // Start with a stocked player title already on the market; month 11 establishes genuine sales before either branch.
        var title = new GameProject { DesktopId = PriceAbWork, PlatformCatalogId = PriceAbWork, Name = "Price A/B Evidence",
            Genre = PriceAbGenre, Theme = GameTheme.Fantasy, Phase = DevPhase.Released, Platform = Platform.PC,
            OriginalReleaseMonth = 10, DesktopLaunchDay = game.BusinessDay, MonthsOnMarket = 1,
            FinalScore = 85, PublishedReviewScore = 85, GameplayScore = 85, GraphicsScore = 85, AudioScore = 85,
            StoryScore = 85, StabilityScore = 85, NetworkScore = 85, SuggestedPrice = 10,
            Market = new GameSalesAccount { Demand = 1_000_000_000, DiscoveryDemand = 1_000_000_000, UnitValue = 10,
                BaseReferencePrice = 40, ReferencePrice = 40, LastMonth = 10, TradeInventory = inventory } };
        title.MarkReleased();
        title.CaptureReleaseFacts();
        dev.Projects.Add(title);
        dev.CompletedProjects.Add(title);
        string start = await Step(11);
        Check(title.Market.Receipts.Single().Trade.Lines.Any(l => l.Region == game.HomeRegion && l.Paid > 0),
            "opening checkpoint has no real local paid trade");
        PriceAbLogOpenOffers();
        byte[] beforeSave = PriceAbWorldSnapshot();
        string slot = Checkpoint("price-ab-checkpoint");
        // Load B first so that the active scene after collecting both witnesses is the untouched A.
        // Neither diagnostic load opens the editor, and both read the same original checkpoint.
        await Open("price-ab-untouched", slot, 11);
        byte[] loadB = PriceAbWorldSnapshot();
        await Open("price-ab-preview", slot, 11);
        byte[] loadA = PriceAbWorldSnapshot();
        string savedHash = PriceAbSnapshotHash(beforeSave);
        string hashA = PriceAbSnapshotHash(loadA), hashB = PriceAbSnapshotHash(loadB);
        Log("price-ab-reload-hashes", new { beforeSave = savedHash, branchALoad = hashA, branchBLoad = hashB });
        PriceAbLogSnapshotDiff("before-save -> branch A load", beforeSave, loadA);
        PriceAbLogSnapshotDiff("before-save -> branch B load", beforeSave, loadB);
        PriceAbLogSnapshotDiff("branch A load -> branch B load", loadA, loadB);
        Check(savedHash == start && hashA == start && hashB == start,
            "M11 world mismatch: both independent loads must match the original pre-save world hash");
        var a = await PriceAbBranch(start, true);
        await Open("price-ab-untouched", slot, 11);
        var b = await PriceAbBranch(start, false);
        Check(a.SequenceEqual(b), "preview and untouched branches produced different settled evidence");
        Log("price-ab-parity", new { opening = start, month12 = a[0], month13 = a[1], exact = true });
    }

    private sealed record PriceAbClose(int Month, string World, string Rng, string Account, string BuyerState,
        double[] IncomeAcquisitions, int Paid, float Revenue, double Cash);

    private async Task<string[]> PriceAbBranch(string start, bool preview)
    {
        State(start);
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        var title = dev.Projects.Single(p => p.ExistingDesktopId == PriceAbWork);
        string region = game.HomeRegion;
        string openingRng = PriceAbRng();
        string openingAccount = PriceAbFingerprint(title.Market);
        string openingBuyers = PriceAbFingerprint(game.GameConsumers);
        var status = dev.GetReleasePricing(title);
        Check(status?.NextSettlement is { Model: PriceModel.BuyToPlay, ListPrice: 10 }, "fixture cannot be repriced at its original paid price");
        var cacheFields = new[] { "_consumerCatalogState", "_consumerCatalogSource", "_consumerCatalogIds" }.Select(name =>
            typeof(GameDevManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException(name)).ToArray();
        var cached = cacheFields.Select(field => field.GetValue(dev)).ToArray();
        string cacheIds = PriceAbFingerprint(new { Ids = (cached[2] as HashSet<string>)?.OrderBy(id => id, StringComparer.Ordinal).ToArray() });
        if (preview)
        {
            var method = typeof(GameManager).GetMethod("OpenReleasePricing", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException("OpenReleasePricing");
            method.Invoke(game, [title]);
        }
        await Frame();
        if (preview)
        {
            var input = (LineEdit)Target("ReleasePriceValue");
            var confirm = (BaseButton)Target("ReleasePriceConfirm");
            string original = input.Text;
            string baseline = ((Label)Target("ReleasePricePreview")).Text;
            string initialAppeal = ((Label)Target("AppealEvidence")).Text;
            Check(confirm.Disabled && !string.IsNullOrWhiteSpace(initialAppeal), "original-price preview was not rendered");
            string previously = initialAppeal;
            foreach (int price in new[] { 5, 20, 60, 120, 20, 5 })
            {
                SetDraft(price.ToString(CultureInfo.InvariantCulture));
                string shown = ((Label)Target("ReleasePricePreview")).Text;
                string appeal = ((Label)Target("AppealEvidence")).Text;
                Check(!confirm.Disabled && shown != baseline && appeal != previously, "trial did not refresh both production previews");
                previously = appeal;
                Log("price-ab-trial", new { price, shown, appeal });
            }
            SetDraft(original);
            Check(confirm.Disabled && ((Label)Target("ReleasePricePreview")).Text == baseline &&
                ((Label)Target("AppealEvidence")).Text == initialAppeal, "restoring the editor's original price did not restore both previews");
            ((BaseButton)Target("ReleasePriceCancel")).EmitSignal(BaseButton.SignalName.Pressed);
            void SetDraft(string value)
            {
                input.Text = value;
                input.EmitSignal(LineEdit.SignalName.TextChanged, value);
            }
        }
        await Frame();
        Check(!VisibleControls().Any(c => c.Name == "ReleasePriceConfirm"), "pricing editor was not closed before the month close");
        Check(cacheFields.Select((field, i) => ReferenceEquals(field.GetValue(dev), cached[i])).All(same => same) &&
            PriceAbFingerprint(new { Ids = (cached[2] as HashSet<string>)?.OrderBy(id => id, StringComparer.Ordinal).ToArray() }) == cacheIds,
            "preview warmed or changed the live settlement cache");
        Check(openingRng == PriceAbRng() && openingAccount == PriceAbFingerprint(title.Market) &&
            openingBuyers == PriceAbFingerprint(game.GameConsumers) && status == dev.GetReleasePricing(title),
            "preview changed RNG, sales account, price terms or buyer state before settlement");
        State(start);
        Log("price-ab-before", new { preview, world = start, rng = openingRng, account = openingAccount, buyers = openingBuyers });

        var evidence = new string[2];
        for (int month = 12; month <= 13; month++)
        {
            var before = ConsumerChoice.RecoverHoldings(game.GameConsumers.Holdings.GetValueOrDefault(region), month);
            string world = await Step(month);
            var receipt = title.Market.Receipts.Single(r => r.Month == month);
            int paid = receipt.Trade.Lines.Where(l => l.Region == region).Sum(l => l.Paid);
            var holding = game.GameConsumers.Holdings[region];
            // Actual acquisitions attributed to regional income bands for this genre, including any other qualifying title.
            var bands = Enumerable.Range(0, 3).Select(band => Enumerable.Range(band * 4, 4).Sum(cohort =>
                holding.Units[ConsumerChoice.HoldingIndex(PriceAbGenre, cohort)] - before[ConsumerChoice.HoldingIndex(PriceAbGenre, cohort)])).ToArray();
            Check(paid > 0 && bands.All(x => x > 0) && holding.Month == month &&
                bands.Sum() >= paid - 1e-6 && title.Market.Posted.CashReceived > 0 && receipt.Pricing.ListPrice == 10,
                "normal month close lacks commercial purchases, price, cash or three-band acquisition evidence");
            var value = new PriceAbClose(month, world, PriceAbRng(), PriceAbFingerprint(title.Market),
                PriceAbFingerprint(game.GameConsumers), bands, paid, title.Revenue, title.Market.Posted.CashReceived);
            Log("price-ab-close", new { preview, region, value });
            evidence[month - 12] = JsonSerializer.Serialize(value);
        }
        return evidence;
    }

    private void PriceAbLogOpenOffers()
    {
        // Match the saver’s open-board projection, retaining any null entry for diagnostics.
        var board = game.OutsourceTaskPool;
        var open = board.Where(task => task == null || !task.Accepted).ToArray();
        int garageCount = open.Count(task => task?.GarageScrolling == true);
        Log("price-ab-open-offers", new { total = open.Length, garageCount,
            acceptedExcluded = board.Count(task => task?.Accepted == true), limit = GameManager.OpenOfferLimit,
            countValid = open.Length <= GameManager.OpenOfferLimit, garageCountValid = garageCount <= 1 });
        for (int i = 0; i < open.Length; i++)
        {
            var task = open[i];
            bool notNull = task != null;
            bool unaccepted = task?.Accepted == false;
            bool nameValid = !string.IsNullOrWhiteSpace(task?.Name);
            bool durationValid = task?.Duration > 0;
            bool remainingValid = task?.Remaining > 0;
            bool rewardFinite = notNull && float.IsFinite(task.Reward);
            bool rewardPositive = task?.Reward > 0;
            bool requiredSkillDefined = notNull && Enum.IsDefined(task.RequiredSkill);
            bool garageDurationValid = task?.Duration == 1;
            bool garageRemainingValid = task?.Remaining == 1;
            bool garageSkillValid = task?.RequiredSkill == SkillType.Program;
            bool garageLevelValid = task?.RequiredLevel == 0;
            bool garageRewardValid = task?.Reward == GameManager.ScrollingContractCash;
            bool garageMonthsSpentValid = task?.MonthsSpent == 0;
            bool garageValid = notNull && (!task.GarageScrolling || (garageDurationValid && garageRemainingValid &&
                garageSkillValid && garageLevelValid && garageRewardValid && garageMonthsSpentValid));
            Log("price-ab-open-offer", new { index = i, Name = task?.Name, Accepted = task?.Accepted,
                Duration = task?.Duration, Remaining = task?.Remaining,
                Reward = rewardFinite ? task?.Reward : null,
                NonFiniteReward = notNull && !rewardFinite ? task.Reward.ToString(CultureInfo.InvariantCulture) : null,
                RequiredSkill = task?.RequiredSkill.ToString(), RequiredLevel = task?.RequiredLevel,
                MonthsSpent = task?.MonthsSpent, IsGarageScrolling = task?.GarageScrolling,
                F17Named = task?.F17Client != null, F17Client = task?.F17Client, F17Title = task?.F17Title,
                F17Work = task?.F17Work, F17OfferMonth = task?.F17OfferMonth, OpeningService = task?.OpeningService,
                predicates = new { notNull, unaccepted, nameValid, durationValid, remainingValid, rewardFinite, rewardPositive,
                    requiredSkillDefined, garageValid, garageDurationValid, garageRemainingValid, garageSkillValid,
                    garageLevelValid, garageRewardValid, garageMonthsSpentValid,
                    valid = notNull && unaccepted && nameValid && durationValid && remainingValid && rewardFinite &&
                        rewardPositive && requiredSkillDefined && garageValid } });
        }
    }

    private byte[] PriceAbWorldSnapshot()
    {
        // Use the same serializer flag and canonical projection as GameManager.IndustryWorldHash.
        var serialize = typeof(GameManager).GetMethod("SerializeSaveJson", BindingFlags.Instance | BindingFlags.NonPublic,
            null, [typeof(bool)], null) ?? throw new MissingMethodException("SerializeSaveJson");
        return IndustryReplayWorld.Canonical((string)serialize.Invoke(game, [false]));
    }

    private static string PriceAbSnapshotHash(byte[] snapshot) => Convert.ToHexString(SHA256.HashData(snapshot));

    private void PriceAbLogSnapshotDiff(string comparison, byte[] before, byte[] after)
    {
        using var left = JsonDocument.Parse(before);
        using var right = JsonDocument.Parse(after);
        var paths = new List<string>();
        string firstBefore = null, firstAfter = null;
        Visit(left.RootElement, right.RootElement, "");
        Log("price-ab-reload-diff", new { comparison, total = paths.Count, exactBytes = before.SequenceEqual(after),
            first = paths.Count == 0 ? null : new { path = paths[0], before = firstBefore, after = firstAfter } });
        // Emit every path, in deterministic chunks, rather than truncating a large difference list.
        for (int i = 0; i < paths.Count; i += 64)
            Log("price-ab-reload-paths", new { comparison, offset = i, paths = paths.Skip(i).Take(64).ToArray() });

        void Visit(JsonElement a, JsonElement b, string path)
        {
            var ak = a.ValueKind;
            var bk = b.ValueKind;
            if (ak == JsonValueKind.Object && bk == JsonValueKind.Object)
            {
                var aa = a.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                var bb = b.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                foreach (string name in aa.Keys.Union(bb.Keys, StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal))
                    Visit(aa.GetValueOrDefault(name), bb.GetValueOrDefault(name), path + "/" + name.Replace("~", "~0").Replace("/", "~1"));
                return;
            }
            if (ak == JsonValueKind.Array && bk == JsonValueKind.Array)
            {
                int an = a.GetArrayLength(), bn = b.GetArrayLength();
                for (int i = 0; i < Math.Max(an, bn); i++)
                    Visit(i < an ? a[i] : default, i < bn ? b[i] : default, path + "/" + i.ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (ak == bk && (ak == JsonValueKind.Undefined || a.GetRawText() == b.GetRawText())) return;
            if (paths.Count == 0)
            {
                firstBefore = ak == JsonValueKind.Undefined ? "<missing>" : a.GetRawText();
                firstAfter = bk == JsonValueKind.Undefined ? "<missing>" : b.GetRawText();
            }
            paths.Add(path);
        }
    }

    private string PriceAbRng() => PriceAbFingerprint(new { game.ReplayStreams.Seed,
        Positions = game.ReplayStreams.Positions.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray() });

    private static string PriceAbFingerprint<T>(T value) => Convert.ToHexString(SHA256.HashData(
        IndustryReplayWorld.Canonical(JsonSerializer.Serialize(value))));
}
#endif
