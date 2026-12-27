using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class IPSystemEx : Node
{
    private GameManager _gm => Services.GameManager;
    private IPUniverse _ipMgr => Services.GameManager?.GetNodeOrNull<IPUniverse>("IPManager");

    public void MonthlyTick()
    {
        if (_ipMgr == null) return;
        foreach (var kv in IPManager.AllIPs)
        {
            var ip = kv.Value;
            ProcessMerch(ip);
            ProcessAdaptations(ip);
        }
    }

    // ── 衍生品商店 ──
    private void ProcessMerch(IPUniverse ip)
    {
        foreach (var m in ip.MerchProducts.Where(m => m.IsActive))
        {
            float baseSales = ip.FanCount * 0.001f;
            float revenue = baseSales * m.UnitPrice * (1 + (ip.HeatLevel - 1) * 0.1f);
            _gm.ResMgr.AddCashDuringPlay(revenue, "merch_sales", ip.Name);
            m.MonthsOnShelf++;
        }
    }

    public void CreateMerchProduct(IPUniverse ip, string productId)
    {
        var product = new MerchandiseProduct
        {
            ProductId = productId,
            NameKey = productId,
            DevCost = productId switch { "t_shirt" => 5000f, "figure" => 30000f, "artbook" => 15000f, "soundtrack" => 8000f, _ => 10000f },
            UnitPrice = productId switch { "t_shirt" => 25f, "figure" => 120f, "artbook" => 45f, "soundtrack" => 15f, _ => 30f },
            Quality = 0.5f,
            IsActive = true
        };
        ip.MerchProducts.Add(product);
        _gm.ResMgr.SpendMoney(product.DevCost, "merch_dev");
    }

    // ── 跨媒体改编 ──
    private void ProcessAdaptations(IPUniverse ip)
    {
        if (ip.HeatLevel < 5 || ip.FanCount <= 100 || ip.LastAdaptationMonth > 0 && _gm.GameMonth - ip.LastAdaptationMonth < 24 ||
            !Services.GameDevManager.CompletedProjects.Any(game => GameManager.StoryEventPaidAudience(game) &&
                _gm.GameMonth - game.OriginalReleaseMonth >= 6 && ip.GameTitles.Contains(game.Name))) return;

        string[] mediaTypes = { "anime", "manga", "novel" };
        if (ip.HeatLevel >= 8) mediaTypes = new[] { "anime", "manga", "novel", "film", "tv_series" };

        if (IndustryReplay.For("ip").NextDouble() < 0.02f)
        {
            var type = mediaTypes[IndustryReplay.For("ip").Next(mediaTypes.Length)];
            float quality = 40f + ip.HeatLevel * 5f + (float)IndustryReplay.For("ip").NextDouble() * 20f;
            float revenue = type switch { "film" => 500000f, "tv_series" => 300000f, "anime" => 100000f, _ => 50000f };
            revenue *= quality / 100f;

            ip.Adaptations.Add(new MediaAdaptation
            {
                MediaType = type,
                Title = Loc.TrF("sim.ip.adaptation", ip.Name, Loc.Tr("sim.media." + type)),
                Quality = quality,
                Revenue = revenue,
                FanBoost = quality > 75 ? (int)(ip.FanCount * 0.3f) : (int)(ip.FanCount * 0.05f),
                IsHit = quality > 75,
                ReleaseMonth = _gm.GameMonth
            });

            ip.FanCount += ip.Adaptations.Last().FanBoost;
            _gm.ResMgr.AddCashDuringPlay(revenue, "adaptation", ip.Name);
            ip.LastAdaptationMonth = _gm.GameMonth;
            _gm.ShowToast("🎬", Loc.TrF("sim.ip.hit", ip.Name, Loc.Tr("sim.media." + type), revenue), Colors.Gold);
        }
    }

    // ── 玩家共创 ──
    private Dictionary<string, List<string>> _communityContent = new();

    public void GenerateFanContent(string ipName)
    {
        if (!_communityContent.ContainsKey(ipName))
            _communityContent[ipName] = new List<string>();

        string[] types = { Loc.Tr("sim.ip.fan_art"), Loc.Tr("sim.ip.fan_fiction"), "MMD", Loc.Tr("sim.ip.guide"), Loc.Tr("sim.ip.speedrun") };
        string content = $"{types[IndustryReplay.For("ip").Next(types.Length)]} - {GetRandomTitle()}";
        _communityContent[ipName].Add(content);
    }

    private string GetRandomTitle()
    {
        string[] titles = { Loc.Tr("sim.ip.creations"), Loc.Tr("sim.ip.event"), Loc.Tr("sim.ip.poll"), Loc.Tr("sim.ip.showcase") };
        return titles[IndustryReplay.For("ip").Next(titles.Length)];
    }
}

// ── IPUniverse 扩展 ──
public partial class IPUniverse
{
    public List<MerchandiseProduct> MerchProducts { get; set; } = new();
    public float MerchRevenue { get; set; }
    public List<MediaAdaptation> Adaptations { get; set; } = new();
    public int LastAdaptationMonth { get; set; }
    public float CommunityVitality { get; set; }
    public int FanArtCount { get; set; }
    public float FanSentiment { get; set; } = 0.5f;
    public float LoreDepth { get; set; }
    public int ConnectedEntries { get; set; }
}
