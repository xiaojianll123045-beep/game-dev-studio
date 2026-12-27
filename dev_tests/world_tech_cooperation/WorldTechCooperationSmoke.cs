#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class WorldTechCooperationSmoke : Node
{
    public override async void _Ready()
    {
        try {
            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.ReportPopupsEnabled = false;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(198001);
            game.Founder.HasCreated = game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.RunCooperationSmoke();
            GD.Print("WORLD TECH COOPERATION PASS"); GetTree().Quit();
        } catch (Exception e) { GD.PushError(e.ToString()); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    internal void RunCooperationSmoke()
    {
        static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
        GameMonth = Math.Max(0, (2000 - CampaignStartYear) * 12);
        _res.Money = 1_000_000;
        _tutorialMgr.RecordContractDelivery();
        var offer = QuoteInstitutionGrant();
        var before = _res.Money;
        Check(offer != null && offer == QuoteInstitutionGrant(), "Reading a grant quote changed its terms");
        var page = new VBoxContainer();
        AddChild(page);
        AddCommissionOrders(page, () => {});
        Button FindButton(string text) => page.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == text);
        FindButton(CooperationText("sign")).EmitSignal(BaseButton.SignalName.Pressed);
        Check(!SignInstitutionGrant(offer) && _res.Money == before - offer.Fee && Industry.InstitutionGrants.Count == 1, "Grant price or duplicate signing");
        // Use the actual campaign serializer and detached loader for the signed contract.
        using var payload = JsonDocument.Parse(CampusPersistence.WriteCampaign(Industry));
        var saved = CampusPersistence.ReadCampaign(payload.RootElement);
        Industry.InstitutionGrants = saved.InstitutionGrants;
        var grant = Industry.InstitutionGrants.Single();
        Check(grant == offer && !WorldTechnology.HasAcquired(PlayerTechCompany, grant.TechId), "Grant signed terms/early result");

        var original = new GameProject { Name = "Cooperation sample", DesktopId = "cooperation-original", Platform = Platform.PC,
            Phase = DevPhase.Released, IsReleased = true, OriginalReleaseMonth = grant.Signed, Scale = .4f, EstimatedMonths = 4 };
        _devMgr.CompletedProjects.Add(original);
        _competitor.Studios.Add(new AIStudio { Name = "QA port specialist", EmployeeCount = 5, Money = 100_000, FoundedMonth = GameMonth });
        var partner = PortResearchPartners().FirstOrDefault() ?? throw new InvalidOperationException("Missing eligible development studio");
        Check(BuyCurrentConsoleKit(), "Console SDK unavailable for the port");
        var quote = QuoteCommission(original, CommissionService.ConsolePort, named: false);
        var tech = NextCooperationTech(Cooperation.Value.PortTechnologies);
        var terms = new JointPortTerms(tech, RivalTechCompany(partner.Name), PlayerTechCompany);
        float partnerBefore = partner.Money;
        before = _res.Money;
        AddJointPortOption(page, original, quote, () => {});
        FindButton(CooperationText("port.quote", partner.Name, CooperationTechName(tech), quote.Fee, CommissionDate(quote.Scheduled))).EmitSignal(BaseButton.SignalName.Pressed);
        var port = _devMgr.Projects.Single(p => p.BaseProject == original);
        var order = port.Commissions.Single();
        Check(order.JointResearch == terms && order.Fee == quote.Fee && _res.Money == before - quote.Fee &&
            order.JointEscrow && order.JointServiceEscrow == ConsolePortServiceFee && partner.Money == partnerBefore,
            "Port consideration is held in escrow at signing");
        var resumed = new GameProject();
        RestoreProjectContinuation(JsonSerializer.SerializeToElement(new { continuation = SaveProjectContinuation(port) }), resumed);
        port.Commissions = resumed.Commissions;
        GameMonth = quote.Scheduled - 1;
        SettleCommissionOrders();
        Check(!port.Commissions.Single().Delivered && !WorldTechnology.HasAcquired(PlayerTechCompany, tech), "Port granted early");
        GameMonth++;
        SettleCommissionOrders(); SettleCommissionOrders();
        Check(port.Commissions.Single().Delivered && WorldTechnology.HasAcquired(terms.LeadOwner, tech) && WorldTechnology.HasAcquired(terms.CoOwner, tech) &&
            WorldTechnology.ToSave().Evidence.Count(r => r.Source == "joint_development") == 2 &&
            partner.Money == (float)((double)partnerBefore + ConsolePortServiceFee), "Port delivery releases the service fee and grants each owner rights once");

        GameProject Release(string id, int month, bool sprint, float ratio) {
            var p = new GameProject { DesktopId = id, Name = id, Phase = DevPhase.Planning, Platform = Platform.PC, OriginalReleaseMonth = month };
            p.SignProductionPerformance(this);
            p.PerformanceSprintCompleted = sprint;
            p.MemoryCardAdjustment += p.PlatformMemoryLimit * ratio - p.MemoryUsage;
            p.MarkReleased(); p.Phase = DevPhase.Released; _devMgr.CompletedProjects.Add(p); return p;
        }
        Release("before-signing", grant.Signed, true, .5f);
        Release("unverified", grant.FirstReview, false, .5f);
        Release("over-budget", grant.FirstReview, true, 1.1f);
        GameMonth = grant.FirstReview; SettleCommissionOrders();
        Check(!grant.Closed.HasValue && !WorldTechnology.HasAcquired(grant.CoOwner, grant.TechId), "Unqualified samples published a study");
        GameMonth++;
        var qualifying = Release("qualified", GameMonth, true, .5f);
        SettleCommissionOrders(); SettleCommissionOrders();
        Check(grant.Result?.ProjectId == qualifying.DesktopId && grant.Result.WorkingSetGB == qualifying.MemoryUsage && grant.Closed == GameMonth &&
            WorldTechnology.HasAcquired(grant.CoOwner, grant.TechId) && WorldTechnology.HasAcquired(grant.LeadOwner, grant.TechId), "Missing measured publication and shared rights");
        var evidence = WorldTechnology.ToSave();
        Check(WorldTechState.FromSave(JsonSerializer.SerializeToElement(evidence), WorldTechCatalog.PrerequisitesFor).ToSave().Evidence.SequenceEqual(evidence.Evidence), "Receipts failed to restore");
        var second = QuoteInstitutionGrant();
        Check(SignInstitutionGrant(second), "Follow-up grant unavailable");
        GameMonth = second.End + 1; SettleCommissionOrders();
        Check(second.Closed == GameMonth && second.Result == null && !WorldTechnology.HasAcquired(second.CoOwner, second.TechId) &&
            WorldTechnology.ToSave().Evidence.Count(r => r.Source == "institution_research") == 2, "Grant expiration invented a result");
        ValidateWorldTechCooperation(Industry, WorldTechnology, GameMonth);
        try {
            ValidateWorldTechCooperation(new IndustryCampaignData(), WorldTechnology, GameMonth);
            throw new InvalidOperationException("Accepted an unfunded institution result");
        } catch (JsonException) { }
        var physicsTask = new OutsourceTask { PhysicsBrief = true };
        WorldTechnology.Record(new("physics_v1", "studio/other", WorldTechEvidenceKind.Actual, "ai_research", GameMonth, "fixture/physics"));
        DeliverPhysicsBrief(physicsTask); GameMonth++; DeliverPhysicsBrief(physicsTask);
        Check(WorldTechnology.HasAcquired(PlayerTechCompany, "physics_v1") && Industry.Milestones.Count(m => m.Id == "contract:physics") == 1,
            "Signed brief lost the player's rights after a competing discovery");
        page.QueueFree();
    }
}
#endif
