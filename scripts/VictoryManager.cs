using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class VictoryManager : Node
{
    // Persisted under the historical "endings" key for old career compatibility.
    internal sealed class Progress
    {
        public HashSet<string> AiBreakthroughs { get; set; } = new();
        public Dictionary<string, int> RetainedStudios { get; set; } = new();
        public string PendingTakeover { get; set; } = "";
        public float WageArrears { get; set; }
        public string F22CourtLegacy { get; set; }
    }

    private GameManager _game;
    private CompetitorAI _competitors;
    private Progress _progress = new();

    public override void _Ready()
    {
        _game = GetParent<GameManager>();
        _competitors = _game.GetNode<CompetitorAI>("CompetitorAI");
    }

    internal void RecordF22CourtLegacy(string title) => _progress.F22CourtLegacy = title;
    internal string F22CourtLegacy => _progress.F22CourtLegacy;
    internal IReadOnlySet<string> TeamResearchBreakthroughs => _progress.AiBreakthroughs;
    internal string PendingTakeover => _progress.PendingTakeover;

    internal string SerializeState() => JsonSerializer.Serialize(_progress);

    internal static Progress ReadProgress(JsonElement root)
    {
        if (!root.TryGetProperty("endings", out var block) || block.ValueKind != JsonValueKind.Object) return new();
        // Deserialize only live business fields; old Ready/Viewed payloads and IDs are ignored.
        var progress = block.Deserialize<Progress>();
        if (progress == null || progress.AiBreakthroughs == null || progress.RetainedStudios == null ||
            progress.PendingTakeover == null || !float.IsFinite(progress.WageArrears) || progress.WageArrears < 0)
            throw new JsonException("Invalid legacy business state");
        return progress;
    }

    internal void Restore(JsonElement root) => _progress = ReadProgress(root);

    internal void NoteTeamResearch(string id)
    {
        if (TechTreeData.AllTech.TryGetValue(id, out var tech) && tech.Level >= 3)
            _progress.AiBreakthroughs.Add(id);
    }

    internal void SetTakeoverTarget(AIStudio studio) => _progress.PendingTakeover = studio.Name;
    internal bool HasPendingTakeover => _progress.PendingTakeover.Length != 0;

    internal void ShowTakeoverDecision()
    {
        if (!HasPendingTakeover) return;
        _game.ShowChoicePopup(Loc.Tr("ending.takeover_title"), Loc.TrF("ending.takeover_prompt", PendingTakeover),
            Loc.Tr("ending.keep_brand"), Loc.Tr("ending.absorb_brand"),
            () => ResolveTakeover(true), () => ResolveTakeover(false), new Color("378a81"));
    }
    internal bool IsRetained(string studio) => _progress.RetainedStudios.ContainsKey(studio);

    internal void RecordRetainedTakeover(AIStudio studio) => _progress.RetainedStudios[studio.Name] = _game.GameMonth;

    internal void ResolveTakeover(bool retain)
    {
        var studio = _competitors.Studios.Find(candidate => candidate.Name == _progress.PendingTakeover);
        _progress.PendingTakeover = "";
        if (studio == null) return;
        if (_game.HasIndustryTakeoverIssuer(studio))
        {
            var result = _game.PurchaseRivalAcquisition(studio.Name, true);
            if (!result.Success)
                _game.ShowToast(Loc.Tr("ending.takeover_title"), _game.RivalAcquisitionFailureText(studio.Name, result), new Color("aa635a"));
            return;
        }
        if (studio.MarketStatus == StudioMarketStatus.Suspended)
        {
            _game.ShowToast(Loc.Tr("ending.takeover_title"), studio.MarketStatusLabel, new Color("aa635a"));
            return;
        }
        if (retain)
        {
            RecordRetainedTakeover(studio);
            EnsureControl(studio);
        }
        else
        {
            _competitors.RemoveF05ScheduledTitles(owner => owner == studio);
            if (!_game.ArchivePopulationCompany(studio)) _competitors.Studios.Remove(studio);
            _competitors.RemoveStudioIssuerFromPortfolios(studio.Name);
        }
    }

    internal void EnsureControl(AIStudio studio)
    {
        if (!IsRetained(studio.Name) || !studio.IsListed || _game.HasIndustryTakeoverIssuer(studio)) return;
        // Transfer existing shares up to a controlling stake and reconcile any corporate sellers.
        int needed = studio.SharesOutstanding / 2 + 1 - studio.Shareholders.GetValueOrDefault(StudioShares.Player);
        var sellers = studio.Shareholders.Keys.Where(owner => owner != StudioShares.Player)
            .OrderBy(owner => owner == StudioShares.Founder ? 0 : owner == StudioShares.Public ? 1 : 2).ToArray();
        foreach (var seller in sellers)
        {
            if (needed <= 0) break;
            int transfer = Math.Min(needed, studio.Shareholders[seller]);
            if (transfer <= 0) continue;
            StudioShares.Transfer(studio, seller, StudioShares.Player, transfer);
            needed -= transfer;
            var counterparty = _competitors.Studios.Find(candidate => candidate.Name == seller);
            if (counterparty == null) continue;
            int remaining = studio.Shareholders.GetValueOrDefault(seller);
            if (remaining == 0) counterparty.Portfolio.Remove(studio.Name);
            else counterparty.Portfolio[studio.Name] = remaining;
        }
    }
}
