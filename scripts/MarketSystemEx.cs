using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class MarketSystemEx : Node
{
    private GameManager _gm => Services.GameManager;
    private CompetitorAI _compAI => Services.CompetitorAI;
    private GameDevManager _devMgr => Services.GameDevManager;
    private EmployeeManager _empMgr => Services.EmployeeManager;

    // ── 年度颁奖典礼 ──
    public Dictionary<string, string> AwardHistory { get; set; } = new();

    internal int LastPrizeYear { get; set; } = -1;

    public void HoldAwards(int gameYear) => SettleAnnualAwards(gameYear);

    private (string Name, bool IsPlayer)? GetNomineeWithHighestScore(int year)
    {
        float bestScore = float.NegativeInfinity;
        (string Name, bool IsPlayer)? winner = null;
        foreach (var studio in _compAI.Studios)
        {
            foreach (var release in studio.Releases)
            {
                if (!_gm.ReleasedInYear(release.ReleaseMonth, year) || release.Score <= bestScore) continue;
                bestScore = release.Score;
                winner = (studio.Name, false);
            }
        }
        foreach (var project in _gm.PlayerAwardCandidates(year))
        {
            if (project.FinalScore <= bestScore) continue;
            bestScore = project.FinalScore;
            winner = (_gm.Founder?.CompanyName ?? Loc.Tr("desk.studio_default"), true);
        }
        return winner;
    }

    // ── 工作室排行榜 ──
    public List<(int rank, string name, float score)> GetRankings()
    {
        var list = new List<(string, float)>();
        foreach (var s in _compAI.Studios.Where(s => !s.IsAcquired))
            list.Add((s.Name, s.Reputation + s.Fans / 1000f + s.EmployeeCount * 2));
        var companyName = _gm.Founder?.CompanyName ?? Loc.Tr("desk.studio_default");
        list.Add((companyName, _devMgr.PlayerTrust + _gm.ResMgr.Money / 100000f + _empMgr.Employees.Count * 2));
        return list.OrderByDescending(x => x.Item2).Select((x, i) => (i + 1, x.Item1, x.Item2)).ToList();
    }

    // ── 专利系统 ──
    public Dictionary<string, PatentInfo> Patents { get; set; } = new();

    public bool ApplyPatent(string techId)
    {
        if (_gm.HasIndustryCampaign) return _gm.FileTechnologyPatent(EmpireFrame.Player, techId, _gm.GameMonth);
        if (Patents.ContainsKey(techId)) return false;
        Patents[techId] = new PatentInfo { HolderName = _gm.Founder?.CompanyName ?? Loc.Tr("desk.studio_default"), TechId = techId, GrantedMonth = _gm.GameMonth };
        _gm.ShowToast("📜", Loc.TrF("sim.market.patent", TechTreeData.AllTech.TryGetValue(techId, out var tech) ? tech.Name : techId), Colors.LightBlue);
        return true;
    }

    // ── 人才市场 ──
    public void GenerateGraduateBatch()
    {
        _gm.ShowToast("🎓", Loc.Tr("sim.market.graduation"), Colors.Green);
    }

    // ── CEO人格系统 ──
    public void AssignCEOPersonality(AIStudio studio)
    {
        studio.CEOArchetype = (CEOArchetype)IndustryReplay.For("market").Next(8);
    }

    // ── 行业流言 ──
    public List<Rumor> ActiveRumors { get; set; } = new();

    public void SpreadRumor(string content, float credibility)
    {
        ActiveRumors.Add(new Rumor
        {
            Content = content,
            Credibility = credibility,
            SpawnMonth = _gm.GameMonth,
            ExpireMonth = _gm.GameMonth + 3 + IndustryReplay.For("market").Next(6)
        });
    }

    public void ProcessRumors()
    {
        for (int i = ActiveRumors.Count - 1; i >= 0; i--)
        {
            var r = ActiveRumors[i];
            r.Credibility += (float)(IndustryReplay.For("market").NextDouble() - 0.5) * 0.2f;
            if (_gm.GameMonth >= r.ExpireMonth) ActiveRumors.RemoveAt(i);
            else ActiveRumors[i] = r;
        }
    }
}

// ── AIStudio 扩展 ──
public partial class AIStudio
{
    public CEOArchetype CEOArchetype { get; set; } = CEOArchetype.Balanced;
    public string CEOName { get; set; }
    public int RivalryWithPlayer { get; set; }
}
