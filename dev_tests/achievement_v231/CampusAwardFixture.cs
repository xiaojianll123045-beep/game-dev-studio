using System;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;

public partial class GameManager
{
    // The headless career skips desktop creation. Mount the actual card controls under a hidden root.
    private void MountAwardTestDesktop()
    {
        if (_uiLayer != null) return;
        _uiLayer = new Control { Visible = false };
        AddChild(_uiLayer);
    }

    internal void AssertCampusFeeFile()
    {
        var fee = RuntimeFeeReceipt;
        if (fee is not { Published: true, CommercialVerified: true }) throw new InvalidOperationException("Expected the posted Runtime Fee");
        MountAwardTestDesktop();
        OpenCampusExhibit("award/ach_runtime_betrayal");
        var button = _openPanels.Peek().FindChildren("*", "Button", true, false).OfType<Button>()
            .Single(b => b.Text == Loc.Tr("industry.runtime_fee.event_title"));
        button.EmitSignal(BaseButton.SignalName.Pressed);
        var expected = Loc.TrF("industry.runtime_fee.event_detail", fee.AffectedCompanyIds.Length, fee.ActiveInstalls, fee.Amount);
        if (!_openPanels.Peek().FindChildren("*", "Label", true, false).OfType<Label>().Any(label => label.Text == expected))
            throw new InvalidOperationException("Campus fee file did not display the signed receipt");
        CloseAll();
        GD.Print("CAMPUS_AWARD_FEE_PASS amount=" + fee.Amount);
    }

    // Invoked in an isolated account by the achievement suite. Click the production exhibit buttons.
    internal void AssertCampusAwardFiles()
    {
        MountAwardTestDesktop();
        const string deviceAward = "ach_one_core_working", gameAward = "ach_new_folder", milestoneAward = "ach_y2k_savior";
        const string oldSlot = "user://campus-award-B.json", earnedSlot = "user://campus-award-A.json";
        static void Check(bool pass, string why) { if (!pass) throw new InvalidOperationException("Campus award: " + why); }
        Panel AwardWindow(string id) { OpenCampusExhibit("award/" + id); return _openPanels.Peek(); }
        static Button Source(Node node, string name) => node.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == name);
        static bool Text(Node node, string text) => node.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text.Contains(text, StringComparison.Ordinal));
        Panel OpenSource(string id, string name) {
            Source(AwardWindow(id), name).EmitSignal(BaseButton.SignalName.Pressed);
            return _openPanels.Peek();
        }
        void Waterfall(string id, string name, double net) {
            var sheet = OpenSource(id, name);
            Check(sheet.FindChild("WaterfallPlot", true, false) is IndustryPostMortemOverview graph && graph.Rows[^1].After == net,
                "wrong archived waterfall for " + name);
        }
        IndustryHardwareProduct Ship(int id, string name, int arch, int gross) {
            var sale = new IndustryHardwareSale { Month = GameMonth, Units = 7, Orders = 7, HardwareGross = gross, ProductionCost = 102, SoftwareNet = 4 };
            var p = new IndustryHardwareProduct { Id = id, Name = name, Blueprint = new() { Architecture = arch }, ShippedUnits = 7, FirstSale = sale, LastSale = sale };
            Hardware.Products.Add(p); RecordIndustryArchiveHardware(p, null); return p;
        }
        const string device = "QA carrier", title = "QA delayed release";
        const int number = 301;
        Check(SaveGame(oldSlot), "write independent career B");
        var carrier = Ship(number, device, 3, 73);
        var later = Ship(number + 1, "QA unrelated launch", 1, 999);
        var project = new GameProject { Name = title, DesktopId = "qa-award-edition", IsReleased = true, DelayCount = 3,
            OriginalReleaseMonth = GameMonth, PublishedReviewScore = 82, Market = new() };
        var first = new GameSalesReceipt(GameMonth, 0, 1, 1, 1, 0, 1, 1, 1, 1, 7, 120, 53, "", 0);
        project.Market.Receipts.Add(first);
        _devMgr.CompletedProjects.Add(project); RecordIndustryArchiveRelease(project);
        RecordIndustryMilestone("y2k-gold", "industry.crisis.gold_done");
        CollectIndustryAchievements();
        Check(Industry.AwardEvidence[deviceAward].Archives.SequenceEqual(["device/301"]) &&
            Industry.AwardEvidence[gameAward].Archives.SequenceEqual(["game/qa-award-edition"]) &&
            Industry.AwardEvidence[milestoneAward].Archives.SequenceEqual(["event/y2k-gold"]), "unlock uses the exact witnesses");
        // The physical archive outlives the live records; subsequent reads must resolve its immutable receipts.
        Hardware.Products.Remove(carrier); Hardware.Products.Remove(later); _devMgr.CompletedProjects.Remove(project);
        Check(SaveGame(earnedSlot) && LoadGame(earnedSlot), "round-trip career A");
        Waterfall(deviceAward, device, -25); Waterfall(gameAward, title, 53);
        var milestone = OpenSource(milestoneAward, Loc.Tr("industry.crisis.gold_done"));
        Check(Text(milestone, Loc.Tr("industry.crisis.gold_done")) && milestone.FindChild("WaterfallPlot", true, false) == null,
            "noncommercial milestone opens dated chronicle without invented cash");
        var json = JsonNode.Parse(BuildSaveJson()).AsObject();
        string withEvidence = IndustryReplayWorld.Hash(json.ToJsonString());
        Check(json["industryCampaign"].AsObject().Remove(CampusAwardEvidence.SaveKey) && withEvidence == IndustryReplayWorld.Hash(json.ToJsonString()),
            "career evidence is saved and excluded from the canonical hash");
        // Feed the loader a pre-feature save, then satisfy the same predicates using the same local IDs.
        var oldPath = ProjectSettings.GlobalizePath(oldSlot);
        using var savedSlot = SaveFileIO.Read(oldSlot);
        var legacy = JsonObject.Create(savedSlot.RootElement);
        legacy["industryCampaign"].AsObject().Remove(CampusAwardEvidence.SaveKey);
        System.IO.File.WriteAllText(oldPath, legacy.ToJsonString());
        CloseAll(); Check(LoadGame(oldSlot), "load legacy career B");
        Ship(number, "QA career B carrier", 3, 800);
        _devMgr.CompletedProjects.Add(new() { Name = "QA career B game", DesktopId = "qa-award-edition", IsReleased = true, DelayCount = 3 });
        RecordIndustryMilestone("y2k-gold", "industry.crisis.gold_done"); CollectIndustryAchievements();
        foreach (var id in new[] { deviceAward, gameAward, milestoneAward }) {
            var file = AwardWindow(id);
            Check(_achMgr.Unlocked.Contains(id) && !Industry.AwardEvidence.ContainsKey(id) && Text(file, Loc.Tr("campus.archive.award_receipt")),
                "global unlock must stay unattributed in B: " + id);
        }
        CloseAll(); Check(LoadGame(earnedSlot), "return to career A");
        Waterfall(deviceAward, device, -25); Waterfall(gameAward, title, 53);
        CloseAll(); Check(LoadGame(oldSlot), "restore initial career for remaining suite");
        GD.Print("CAMPUS_AWARD_FILES_PASS device_net=-25 game_net=53 milestone=y2k-gold same_ids_in_two_slots=true hash_equal=true");
    }
}
