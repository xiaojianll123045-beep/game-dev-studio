#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class ResearchNetworkLogic : ResearchNetworkCase
{
    private const string Slot = "user://rn.json";
    private string Network() => JsonSerializer.Serialize(new { Game.InternetWorld, Game.InternetMarket });
    private void Tree()
    {
        var nodes = Game.GetAppliedResearch().ToDictionary(r => r.Definition.Id);
        Require(nodes.Count >= 24 && nodes.ContainsKey("applied.net.web"), "incomplete catalog");
        var seen = new HashSet<string>();
        var path = new HashSet<string>();
        void Visit(string id)
        {
            if (seen.Contains(id)) return;
            Require(path.Add(id), "research cycle " + id);
            var parents = WorldTechCatalog.PrerequisitesFor(id);
            Require(parents != null, "unknown dependency " + id);
            foreach (var p in parents) Visit(p);
            path.Remove(id); seen.Add(id);
        }
        foreach (var (id, row) in nodes)
        {
            Visit(id);
            Require(row.RequiredPersonMonths > 0 && row.Definition.Prerequisites.SequenceEqual(WorldTechCatalog.PrerequisitesFor(id)), "inconsistent node " + id);
            if (row.MissingPrerequisites.Any())
                Require(!row.CanPrioritize && !Game.TryPrioritizeAppliedResearch(id, Game.GameMonth), "blocked order accepted " + id);
        }
        var candidate = nodes.Values.First(n => n.CanPrioritize && !n.Prioritized);
        string target = candidate.Definition.Id;
        var cash = Wallet.Money;
        string network = Network();
        Require(!Game.TryPrioritizeAppliedResearch(target, Game.GameMonth + 1), "stale quote accepted");
        Require(Game.TryPrioritizeAppliedResearch(target, Game.GameMonth), "order refused " + target);
        var after = Game.GetAppliedResearch(target);
        Require(after.Prioritized && after.PersonMonths == candidate.PersonMonths && after.CompanyUsable == candidate.CompanyUsable &&
            network == Network() && cash == Wallet.Money, "priority created free technology or billed prematurely");
        GD.Print($"RN TREE nodes={nodes.Count} prerequisites={seen.Count} prioritized={target}");
    }
    private void Rollback(MonthClosePhase point)
    {
        Game.MonthProgress = 0;
        var before = (Game.GameMonth, Wallet.Money, Game.IndustryWorldHash(), Network());
        var fault = new InvalidOperationException("forced " + point);
        void Stop(MonthClosePhase phase)
        {
            if (phase != point) return;
            Require(Game.InternetWorld.LastMonthIndex == before.GameMonth, "fault before network settlement");
            throw fault;
        }
        Game.StudioMonthPhaseCompleted += Stop;
        try { Game.RnCloseMonth(); throw new Exception("missed " + point); }
        catch (Exception e) when (ReferenceEquals(fault, e)) { }
        finally { Game.StudioMonthPhaseCompleted -= Stop; }
        Require(before == (Game.GameMonth, Wallet.Money, Game.IndustryWorldHash(), Network()), "rollback " + point);
    }
    private async Task Reload(string slot)
    {
        Require(Game.ApplySaveSlot(slot, false), "load " + slot);
        Game.Paused = true;
        await Frames(4);
    }
    private async Task Persistence()
    {
        Rollback(MonthClosePhase.TechnologyLifecycle);
        Rollback(MonthClosePhase.MonthlyReport);
        Game.RnCloseMonth();
        Require(Game.GameMonth == 1 && Game.InternetWorld.LastMonthIndex == 0 && Game.InternetMarket.LastMonth == 0, "retry cursor");
        Require(Game.ApplySaveSlot(Slot, true), "save");
        var committed = (Game.GameMonth, Wallet.Money, Network());
        for (int i = 0; i < 2; i++)
        {
            await Reload(Slot);
            Require(committed == (Game.GameMonth, Wallet.Money, Network()), "reload charged or reseeded network");
        }
        string hash = Game.IndustryWorldHash();
        await Reload(Slot);
        Require(Game.IndustryWorldHash() == hash, "unstable world hash");
        var detached = Game.InternetWorld;
        detached.WebProgress++;
        Game.InternetMarket.LastMonth++;
        Require(Network() == committed.Item3 && Game.IndustryWorldHash() == hash, "defensive snapshot leaked state");
        var live = Game.RnLiveInternet();
        int progress = live.WebProgress;
        try
        {
            live.WebProgress = progress == 0 ? 1 : progress - 1;
            Require(Game.IndustryWorldHash() != hash, "hash excludes internet");
        }
        finally { live.WebProgress = progress; }
        const string old = "user://rn-legacy.json";
        foreach (string variant in new[] { "partial", "null", "absent" })
        {
            var data = JsonNode.Parse(FileAccess.GetFileAsString(Slot));
            var campaign = data["industryCampaign"].AsObject();
            Require(campaign.Remove("Internet") && campaign.ContainsKey("InternetMarket"), "missing network save sections");
            if (variant == "null") campaign["Internet"] = campaign["InternetMarket"] = null;
            if (variant == "absent") campaign.Remove("InternetMarket");
            using (var f = FileAccess.Open(old, FileAccess.ModeFlags.Write)) f.StoreString(data.ToJsonString());
            if (variant != "absent")
            {
                Require(!Game.ApplySaveSlot(old, false) && committed == (Game.GameMonth, Wallet.Money, Network()), "invalid network accepted or mutated career: " + variant);
                continue;
            }
            await Reload(old);
            Require(Game.InternetWorld.LastMonthIndex == 0 && Game.InternetMarket.LastMonth == 0 && Wallet.Money == committed.Money,
                "retroactive settlement " + variant);
            Game.RnCloseMonth();
            Require(Game.InternetMarket.LastMonth == 1 && Game.InternetWorld.LastMonthIndex == 1, "legacy first month " + variant);
        }
    }
    protected override async Task Run()
    {
        GameManager.RnClosedStoreTests();
        if (Year == 1980)
        {
            Game.RnCrewTests();
            RivalCrewTests.Run(Game);
        }
        GameManager.RnStandbyTests();
        Tree();
        var original = Game.IndustryWorldHash();
        Game.RnCheckBuildEffect();
        Require(Game.IndustryWorldHash() == original, "isolated effect fixture leaked into career");
        Economy();
        Paths();
        await Persistence();
    }
}

public partial class GameManager
{
    internal InternetState RnLiveInternet() => Industry.Internet;
    internal void RnCloseMonth() => OnMonthEnd();

    // Consumer-only test: use an isolated evidence ledger, never stamp a historical grant
    // or record these controlled inputs in the campaign save or natural-play trace.
    internal void RnCheckBuildEffect()
    {
        var original = Industry.WorldTechnology;
        try
        {
            Industry.WorldTechnology = new(WorldTechCatalog.PrerequisitesFor);
            var game = new GameProject();
            double Speed(int asm) => ApplyResearchToBuild(game, new(asm, 1, 1, 1, GameMonth)).Speed;
            if (Speed(0) != 1) throw new Exception("free build effect");
            void Supply(string id)
            {
                if (WorldTechnology.IsAvailable(id)) return;
                foreach (var dependency in WorldTechCatalog.PrerequisitesFor(id)) Supply(dependency);
                WorldTechnology.Record(new(id, PlayerTechCompany, WorldTechEvidenceKind.Actual, "player_research", GameMonth, "player/research/" + id));
            }
            Supply("applied.compiler.ir");
            if (Math.Abs(Speed(0) - 1.05) > 1e-9 || Speed(100) != 1) throw new Exception("IR speed context");
            Supply("applied.compiler.regalloc");
            if (Math.Abs(Speed(0) - 1.05 * 1.07) > 1e-9) throw new Exception("compiler effects did not compose");
        }
        finally { Industry.WorldTechnology = original; }
    }
}
#endif
