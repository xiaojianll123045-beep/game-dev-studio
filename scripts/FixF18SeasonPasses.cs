using System;
using System.Collections.Generic;
using System.Linq;

public enum FixF18PassKind { Content, Progress }

public sealed class FixF18Pass
{
    public SeasonDefinition Season { get; set; }
    public int StartMonth { get; set; }
    public int Price { get; set; }
    public long Budget { get; set; }
    public long Spent { get; set; }
    public int Buyers { get; set; }
    public long Held { get; set; }
    public long Recognized { get; set; }
    public long Refunded { get; set; }
    public int DeliveredMonths { get; set; }
    public bool Sold { get; set; }
    public Dictionary<string, long> EcoReceipts { get; set; }
}

public sealed class FixF18PassBook
{
    public FixF18Pass Content { get; set; }
    public FixF18Pass Progress { get; set; }

    internal FixF18Pass Get(FixF18PassKind kind) => kind == FixF18PassKind.Content ? Content : Progress;
    internal void Put(FixF18PassKind kind, FixF18Pass pass)
    {
        if (kind == FixF18PassKind.Content) Content = pass;
        else Progress = pass;
    }
}

internal static partial class FixF18Rules
{
    internal static void ClosePass(FixF18Pass pass, FixF18PassKind kind, int month, bool online, double audience,
        Func<long, bool> pay, Action<long> recognize, bool cancel = false, GameManager manager = null, GameProject game = null)
    {
        if (pass?.Season is not { IsActive: true } season || !cancel && month <= pass.StartMonth) return;
        int elapsed = Math.Clamp(month - pass.StartMonth, 0, season.DurationMonths);
        if (elapsed <= season.ActiveMonths && !cancel) return;
        bool available = kind == FixF18PassKind.Content || online;
        string key = manager?.HasIndustryCampaign == true && game != null
            ? $"pass/{game.DesktopId}/{kind}/{pass.StartMonth}/{season.SeasonNumber}" : null;
        if (available && !cancel)
        {
            if (!pass.Sold)
            {
                pass.Buyers = (int)Math.Clamp(Math.Floor(audience * Rules.PassTakeRate), 0, int.MaxValue);
                if (key != null)
                    pass.Buyers = manager.EcoServiceSales(game, pass.Buyers, pass.Price, key, pass.EcoReceipts = new());
                pass.Held = (long)pass.Buyers * pass.Price;
                pass.Sold = true;
            }
            long installment = pass.Budget * elapsed / season.DurationMonths - pass.Budget * (elapsed - 1) / season.DurationMonths;
            if (pay(installment))
            {
                pass.Spent += installment;
                pass.DeliveredMonths++;
                if (kind == FixF18PassKind.Progress)
                {
                    long earned = (long)pass.Buyers * pass.Price * pass.DeliveredMonths / season.DurationMonths - pass.Recognized;
                    pass.Held -= earned;
                    pass.Recognized += earned;
                    if (earned > 0) recognize(earned);
                }
            }
        }
        season.ActiveMonths = elapsed;
        season.ContentQuality = (float)pass.DeliveredMonths / season.DurationMonths;
        if (!cancel && elapsed < season.DurationMonths) return;
        season.IsActive = false;
        if (!cancel && kind == FixF18PassKind.Content && pass.DeliveredMonths == season.DurationMonths)
        {
            if (pass.Held > 0) recognize(pass.Held);
            pass.Recognized += pass.Held;
        }
        else
        {
            pass.Refunded += pass.Held;
            if (key != null && pass.EcoReceipts != null && pass.Held > 0)
            {
                long left = checked(pass.Held * 100);
                long basis = pass.EcoReceipts.Values.Sum();
                foreach (var (region, paid) in pass.EcoReceipts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    long credit = basis == 0 ? 0 : (long)decimal.Floor((decimal)left * paid / basis);
                    if (credit > 0) manager.RefundHousehold(region, month, HouseholdUse.Services, $"{key}/refund", credit);
                    left -= credit;
                    basis -= paid;
                }
            }
        }
        pass.Held = 0;
    }
}

public partial class LiveOpsSystem
{
    internal sealed record PassPreview(FixF18PassKind Kind, int StartMonth, int DueMonth, int Price, long ProductionBudget,
        int EstimatedBuyers, long EstimatedGross, string Reason);

    internal PassPreview PreviewSeasonPass(GameProject game, FixF18PassKind kind)
    {
        int start = _gm.GameMonth;
        var rules = FixF18Rules.Rules;
        var key = Catalogue().FirstOrDefault(pair => pair.Value == game).Key;
        var m = key == null ? null : GameMetrics.GetValueOrDefault(key) ?? InitialMetrics(game);
        bool progress = kind == FixF18PassKind.Progress;
        int duration = progress ? rules.ProgressPassMonths : rules.ContentPassMonths;
        int price = progress ? rules.ProgressPassPrice : rules.ContentPassPrice;
        long budget = progress ? rules.ProgressBudget : rules.ContentBudget;
        string reason = !Enum.IsDefined(kind) || m == null || !_gm.F18SeasonPassReady(progress) ||
            !ModAPI.IsFeatureEnabled(ModAPI.Features.LiveOpsSystem) || !OnSale(game) || progress && (!Hosted(game) || m.Paused) ||
            m.F18Passes.Get(kind)?.Season is { IsActive: true } ? Loc.Tr("fix.f18.unavailable") : null;
        double audience = reason != null ? 0 : progress ? Forecast(game, m).Mau : Math.Max(m.MAU, game.Sales * .25);
        int buyers = (int)Math.Floor(audience * rules.PassTakeRate);
        return new(kind, start, start + duration, price, budget, buyers, (long)price * buyers, reason);
    }

    internal bool StartSeasonPass(GameProject game, PassPreview preview)
    {
        if (preview == null || preview.Reason != null || preview != PreviewSeasonPass(game, preview.Kind)) return false;
        string key = Catalogue().First(pair => pair.Value == game).Key;
        var book = MetricsFor(key, game).F18Passes;
        var pass = new FixF18Pass {
            StartMonth = preview.StartMonth, Price = preview.Price, Budget = preview.ProductionBudget,
            Season = new SeasonDefinition {
                GameName = game.Name, SeasonNumber = (book.Get(preview.Kind)?.Season.SeasonNumber ?? 0) + 1,
                DurationMonths = preview.DueMonth - preview.StartMonth, InvestAmount = preview.ProductionBudget,
                IsActive = true, F18Managed = true
            }
        };
        book.Put(preview.Kind, pass);
        if (ModAPI.IsFeatureEnabled("feature.community"))
            _gm.GetNodeOrNull<CommunitySystemEx>("CommunitySystemEx")?.StartSeason(game.Name, pass.Season);
        return true;
    }

    private void CloseF18Passes(GameProject game, LiveOpsMetrics metrics, bool online, float mau, bool cancel = false)
    {
        foreach (var kind in Enum.GetValues<FixF18PassKind>())
        {
            var pass = metrics.F18Passes.Get(kind);
            double audience = kind == FixF18PassKind.Content ? Math.Max(metrics.MAU, game.Sales * .25) : mau;
            bool wasActive = pass?.Season.IsActive == true;
            FixF18Rules.ClosePass(pass, kind, _gm.GameMonth, online, audience,
                cost => _res.SpendMoney(cost, "liveops", game.Name),
                cash => _res.EarnMoney(cash, "liveops", game.Name), cancel, _gm, game);
            if (wasActive && pass.Season.IsActive == false && ModAPI.IsFeatureEnabled("feature.community"))
                _gm.ShowToast("🏁", Loc.TrF("sim.community.season_end", game.Name), Godot.Colors.Gray);
        }
    }
}

public partial class GameManager
{
    internal string[] F18GameRegions(GameProject game) => (game.Market?.Receipts.SelectMany(r => r.RegionalTrades ?? [])
        .Where(trade => trade.Units > 0).Select(trade => trade.Region) ?? Enumerable.Empty<string>())
        .Append(HomeRegion).Distinct(StringComparer.Ordinal).ToArray();

    internal bool F18SeasonPassReady(bool progress) => DigitalStoreAvailable &&
        StoryEventChannelMature("store") && (!progress || EraOnline && StoryEventTechnologyMature("net_v2"));
}
