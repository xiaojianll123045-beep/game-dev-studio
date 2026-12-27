using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private sealed record StudioPack(string Id, string Zh, string En, string ContentsZh, string ContentsEn, int Revenue, int Price, string Color);

    private static readonly StudioPack[] StudioPacks = {
        new("lottery", "周末票亭", "Weekend ticket booth", "刮刮乐、选号、票夹与兑奖。", "Scratch cards, number draws, a ticket binder and prize claims.", 25000, 5000, "855333"),
        new("software", "软件工作室", "Software workshop", "软件立项、并行团队、发行与售后维护。", "Plan software, run parallel teams, publish and maintain your catalog.", 50000, 15000, "21675f"),
        new("voice", "声音实验室", "Sound lab", "签约歌手、制作歌声合成声库并收取授权费。", "Work with singers, produce voice banks and earn license fees.", 150000, 35000, "715073"),
        new("exchange", "交易席位", "Trading desk", "股票行情、买卖委托与衍生品交易。", "Market quotes, stock orders and derivatives trading.", 350000, 75000, "355a7b")
    };

    private readonly HashSet<string> _ownedStudioPacks = new(StringComparer.Ordinal);
    private bool HasStudioPack(string id) => _ownedStudioPacks.Contains(id);

    private string StudioPackProgress(StudioPack pack)
    {
        if (_res.PackRevenue < pack.Revenue)
            return Loc.TrF(MoneyGuide + "need_revenue", _res.PackRevenue, Math.Ceiling(pack.Revenue - _res.PackRevenue), pack.Revenue);
        if (_res.Money < pack.Price)
            return Loc.TrF(MoneyGuide + "need_cash", Math.Ceiling(pack.Price - (double)_res.Money));
        return Loc.Tr(MoneyGuide + "can_buy");
    }

    private bool TryBuyStudioPack(string id)
    {
        var pack = Array.Find(StudioPacks, p => p.Id == id);
        if (pack == null || _res.PackRevenue < pack.Revenue || !_ownedStudioPacks.Add(id)) return false;
        if (_res.SpendMoney(pack.Price, "studio_pack")) return true;
        _ownedStudioPacks.Remove(id);
        return false;
    }

    private string SaveStudioPacks() => JsonSerializer.Serialize(new {
        earned = _res.PackRevenue, owned = StudioPacks.Where(p => HasStudioPack(p.Id)).Select(p => p.Id).ToArray()
    });

    private static (double revenue, string[] owned) ReadStudioPacks(JsonElement block)
    {
        double revenue = block.GetProperty("earned").GetDouble();
        string[] owned = block.GetProperty("owned").Deserialize<string[]>();
        if (!double.IsFinite(revenue) || revenue < 0 || owned == null ||
            owned.Any(id => !StudioPacks.Any(p => p.Id == id)) || owned.Distinct().Count() != owned.Length)
            throw new JsonException("Invalid studio pack ledger");
        return (revenue, owned);
    }

    private void RestoreStudioPacks(JsonElement root)
    {
        _ownedStudioPacks.Clear();
        if (root.TryGetProperty("business", out var business) && business.TryGetProperty("packs", out var block))
        {
            var saved = ReadStudioPacks(block);
            _res.PackRevenue = saved.revenue;
            _ownedStudioPacks.UnionWith(saved.owned);
        }
        else
        {
            // Existing slots already had access to these desks, including open orders and active projects.
            _ownedStudioPacks.UnionWith(StudioPacks.Select(pack => pack.Id));
            // Legacy ledgers did not distinguish all financing from sales. Only carry verified game/software receipts.
            _res.PackRevenue = Math.Max(0, _devMgr.TotalRevenue);
        }
    }

    private bool EnterStudioPack(string id)
    {
        if (HasStudioPack(id)) return true;
        ShowStudioPackShelf(id);
        return false;
    }

    private void OpenPackDesk(string id)
    {
        switch (id)
        {
            case "software": ShowSoftwareDesk(); break;
            case "voice": ShowVoiceDesk(); break;
            case "lottery": ShowLotteryDesk(); break;
            case "exchange": ShowExchangeDesk(); break;
        }
    }

    private void ShowBusinessPacks() => ShowStudioPackShelf(null);

    private void ShowStudioPackShelf(string featured)
    {
        var page = BusinessPage("经营礼包", "Studio packs", BusinessSection.Packs, featured);
        RegisterLesson(page, "studio_packs", "page.packs");
        var balance = BusinessLabel(page, "", "");
        Theme.ApplyLabel(balance, 20, DeskTeal);
        BusinessLabel(page, "游戏销售、外包和授权等经营收入计入进度。达到门槛后，用公司资金购买，当前存档永久解锁。",
            "Sales, contracts and licensing count toward milestones. Buy a pack with company cash to unlock it permanently in this save.");
        var grid = new GridContainer();
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 10);
        page.AddChild(grid);
        void Fit() => grid.Columns = page.Size.X >= 595 ? 2 : 1;
        page.Resized += Fit;
        Fit();
        Action refresh = () => balance.Text = BusinessText($"累计经营收入  ¥{_res.PackRevenue:N0}", Loc.InlineFormat($"Lifetime operating revenue  ¥{_res.PackRevenue:N0}"));
        foreach (var pack in StudioPacks.Where(p => EraShowsApp(p.Id == "exchange" ? "market" : p.Id)).OrderByDescending(p => p.Id == featured))
        {
            var card = new PanelContainer { Name = "Pack_" + pack.Id, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            var surface = BusinessSurface(new Color("f0efe5"), 13, 10);
            var accent = new Color(pack.Color);
            surface.BorderColor = accent;
            surface.BorderWidthLeft = 4;
            card.AddThemeStyleboxOverride("panel", surface);
            grid.AddChild(card);
            var body = new VBoxContainer();
            body.AddThemeConstantOverride("separation", 6);
            card.AddChild(body);
            var title = BusinessLabel(body, pack.Zh, pack.En);
            Theme.ApplyLabel(title, 18, accent);
            var detail = BusinessLabel(body, pack.ContentsZh, pack.ContentsEn);
            detail.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            var progress = new ProgressBar { MaxValue = pack.Revenue, ShowPercentage = false, CustomMinimumSize = new(0, 5) };
            progress.AddThemeStyleboxOverride("background", BusinessSurface(new Color("d5d9d1"), 0, 0, 2));
            progress.AddThemeStyleboxOverride("fill", BusinessSurface(accent, 0, 0, 2));
            body.AddChild(progress);
            var status = BusinessLabel(body, "", "");
            Theme.ApplyLabel(status, 14, DeskMuted);
            var action = BusinessButton(body, "", "", () => {
                if (HasStudioPack(pack.Id)) { OpenPackDesk(pack.Id); return; }
                if (TryBuyStudioPack(pack.Id))
                {
                    ShowToast(BusinessText("礼包已解锁", "Pack unlocked"), BusinessText(pack.Zh, pack.En), DeskTeal);
                    // Replace the old buy button so a queued second click cannot make a second purchase.
                    ShowStudioPackShelf(pack.Id);
                }
            });
            BusinessButtonColors(action, accent, Colors.White);
            refresh += () => {
                bool owned = HasStudioPack(pack.Id), eligible = _res.PackRevenue >= pack.Revenue;
                progress.Value = _res.PackRevenue;
                progress.Visible = !owned;
                status.Text = owned ? BusinessText("已永久解锁", "Permanently unlocked") : StudioPackProgress(pack);
                action.Text = owned ? BusinessText("进入功能", "Open desk") : BusinessText($"购买礼包　¥{pack.Price:N0}", Loc.InlineFormat($"Buy pack  ¥{pack.Price:N0}"));
                action.Disabled = !owned && (!eligible || _res.Money < pack.Price);
            };
        }
        refresh();
        var header = _refreshBusinessHeader;
        (double revenue, float cash) last = (_res.PackRevenue, _res.Money);
        _refreshBusinessHeader = () => {
            header();
            if (last == (_res.PackRevenue, _res.Money)) return;
            last = (_res.PackRevenue, _res.Money);
            refresh();
        };
    }
}
