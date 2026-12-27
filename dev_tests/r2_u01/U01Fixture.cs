using Godot;
using System.Linq;
using System.Reflection;

// Registers projects in an isolated running career so the actual project, pricing and contract desks can open.
public partial class U01Fixture : Node
{
    private GameManager game;
    private GameProject candidate, published, developing;

    public void U01Prepare(GameManager manager)
    {
        game = manager;
        var vendor = game.GetNode<CompetitorAI>("CompetitorAI").Studios.First(s => s.IsOperating);
        string owner = GameManager.RivalTechCompany(vendor.Name);
        const string id = "U01OS";
        game.TechAvailability.PublishSystem(owner, id);
        game.OsProjects.Products.Add(new OsProduct { Id = id, CompanyId = owner, Name = "Orion OS", Architecture = OsArchitecture.Monitor,
            License = new(OsLicensePolicy.Retail, 20), Versions = [new() { Major = 2, ReleasedMonth = game.GameMonth,
                Hardware = [new("u01-board", OsHardwareKind.HomeComputer, 32, 268435456, true)],
                Quality = new(60, 60, 60, 60, 60), Maintenance = new(.001, 120000, .15, 10) }] });
        var development = game.GetNode<GameDevManager>("GameDevManager");
        candidate = new() { Name = "Orion", Phase = DevPhase.ReadyToRelease, DevProgress = 1, BugCount = 12, Platform = Platform.PC };
        published = new() { Name = "Orion I", Phase = DevPhase.ReadyToRelease, IsReleased = true, Platform = Platform.PC, SuggestedPrice = 19.90f };
        developing = new() { Name = "Orion II", Phase = DevPhase.Developing, DevProgress = .2f, Platform = Platform.PC };
        development.Projects.AddRange([candidate, published, developing]);
        development.CompletedProjects.Add(published);
    }

    private GameProject port;
    public void U01Certification()
    {
        port ??= game.U01ReviewPort(published);
        if (port != null) game.OpenProjectWorkspace(port);
    }
    public void U01Revise() { if (port != null) { port.StabilityScore += 1; game.OpenProjectWorkspace(port); } }
    public void U01MediaStock()
    {
        published.Market ??= new() { UnitValue = published.OriginalListPrice, LastMonth = game.GameMonth };
        published.Market.TradeInventory ??= new();
        published.Market.TradeInventory.MoveStock(new(Platform.PC, false, IndustryMedium.Disc), 30);
        published.Market.TradeInventory.Dealers.Add(new(new(Platform.PC, false, IndustryMedium.Disc), "EU", "Orion Retail", 20, game.GameMonth, 19.9, .7));
    }
    public void U01Announce()
    {
        var rivals = game.GetNode<CompetitorAI>("CompetitorAI");
        var studio = rivals.Studios.First(x => x.IsOperating);
        rivals.UpcomingReleases.Add((studio, new() { Name = "Horizon", Genre = candidate.Genre, ReleaseMonth = game.GameMonth,
            F04Launch = new(game.GameMonth, game.GameMonth, 0, GameAdAudience.Automatic, null) }, 1));
    }
    public void U01ConfigureWizard(Node node)
    {
        var wizard = (NewGameWizard)node;
        var type = typeof(NewGameWizard);
        var draft = (NewGameDraft)type.GetField("draft", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(wizard);
        game.TechAvailability.RecordSystemDeployment(GameManager.PlayerTechCompany, "DOS");
        if (!game.TechAvailability.IsLanguageDeployedBy(GameManager.PlayerTechCompany, "C"))
            typeof(TechAvailabilityState).GetMethod("AddLanguageDeployment", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(game.TechAvailability, [GameManager.PlayerTechCompany, "C", game.GameMonth]);
        draft.LanguageId = "C";
        draft.SystemIds.Clear();
        draft.SystemIds.Add("DOS");
        draft.EngineId = null;
        type.GetMethod("RefreshTechnology", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(wizard, ["systems"]);
    }
    public void U01Followups()
    {
        published.WizardPlan = new() { LanguageId = "C", SystemIds = ["DOS"], BaseMonths = 12 };
        new DevMenu(game).OpenDesktopFollowup(published, PostReleaseType.Port);
    }
    public void U01Delay()
    {
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        dev.TryApplyPlaytest(candidate, PlaytestChoice.Keep);
        game.OpenReleaseDelayDialog(candidate, null);
    }
    public void U01Settle() => typeof(GameManager).GetMethod("CloseIndustryHeadlessMonth", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(game, null);
    public void U01Status() => game.OpenProjectWorkspace(candidate);
    public void U01Price() => typeof(GameManager).GetMethod("OpenReleasePricing", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(game, [published]);
    public void U01Orders() => new DevMenu(game).RenderOutsource();
    public string U01Values() => $"stock={published.Market?.TradeInventory?.Stock.Sum(x => x.Units)} audience={candidate.F04AdAudience} licensed={game.GetNode<GameDevManager>("GameDevManager").Projects.Count(p => p.WizardPlan?.MiddlewareIds.Length > 0)} month={game.GameMonth} onHand={candidate.TradeInventoryBeforeRelease?.Stock.Sum(x => x.Units)} cert={port?.F05Certificate?.Build} mix={candidate.TradeInventoryBeforeRelease?.Mix} auto={candidate.TradeInventoryBeforeRelease?.AutoReorder} cash={game.GetNode<ResourceManager>("ResourceManager").Money} found={candidate.QAWorksheet?.Found} fixed={candidate.QAWorksheet?.Fixed} scheduled={candidate.F06QAFixesScheduled} batches={candidate.TradeInventoryBeforeRelease?.Orders.Count} commissions={developing.Commissions.Count} lang={developing.Commissions.FirstOrDefault(o => o.Localization != null)?.Localization?.Scope.Language} audio={developing.Commissions.Any(o => o.AudioScope > 0)} nextPrice={game.GetNode<GameDevManager>("GameDevManager").GetReleasePricing(published)?.NextSettlement.ListPrice}";
}
