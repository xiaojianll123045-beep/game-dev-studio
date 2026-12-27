using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

public partial class U03Window
{
    private static T U03Visible<T>(Node node, string pattern = "*") where T : Control =>
        node.FindChildren(pattern, owned: false).OfType<T>().First(c => c.IsVisibleInTree() && !c.IsQueuedForDeletion());

    private static void U03Press(Button button)
    {
        if (button.Disabled) throw new InvalidOperationException("Disabled: " + button.Text);
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private static void U03Select(OptionButton picker, int index)
    {
        if (index < 0 || index >= picker.ItemCount) throw new InvalidOperationException("Missing selection");
        picker.Select(index);
        picker.EmitSignal(OptionButton.SignalName.ItemSelected, index);
    }

    private static void U03Check(bool pass, string description)
    {
        if (!pass) throw new InvalidOperationException(description);
        GD.Print("U03 PASS " + description);
    }

    private async Task U03Actions(GameManager gm, GameEngine engine, DevMenu menu, GameProject project)
    {
        var ai = gm.GetNode<CompetitorAI>("CompetitorAI");
        var dev = gm.GetNode<GameDevManager>("GameDevManager");
        var res = gm.GetNode<ResourceManager>("ResourceManager");
        var teams = gm.GetNode<TeamManager>("TeamManager");
        var industry = (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", PrivateInstance).GetValue(gm);
        industry.Empire.TalentPool = 100;
        res.SetCashDuringPlay(50000000);
        foreach (var control in gm.FindChildren("*", "Control", owned: false).OfType<DragPanel>()) control.Hide();
        var buyer = ai.Studios.Where(s => s.IsOperating).OrderBy(s => s.Name, StringComparer.CurrentCulture).First();
        buyer.License = new(gm.Engines.IndexOf(engine), EngineBizModel.Buyout, 1000, 0, gm.GameMonth, 1);
        foreach (int id in new[] { 8001, 8002, 8003, 8004 }) {
            var e = new Employee { Id = id, Name = "Atlas " + id };
            gm.GetNode<EmployeeManager>("EmployeeManager").Employees.Add(e);
            teams.CreateTeam("Atlas " + id, [e]);
        }
        var state = gm.TechAvailability;
        foreach (var id in new[] { "WIN", "LNX", "OSX" }) { state.PublishSystem("player", id); state.RecordSystemDeployment("player", id); }
        if (!state.IsLanguageDeployedBy("player", "C")) {
            state.DeployLanguage("player", "C", new(100, 0, 0), _ => true);
            state.AdvanceMonth(Math.Max(2020,state.CalendarYear), state.Month + 1);
        }
        engine.TechnicalRelease = new("C", [new("WIN", 0)]);
        gm.RegisterEngineTechnicalRelease(engine, gm.Engines.IndexOf(engine), true);
        engine.PriorVersions.Add(engine.CapturePublishedVersion() with { Generation = 1, VersionTag = "1.0" });
        var tech = new WizardTechnology(gm);
        var engineId = tech.Engines("C").First(e => tech.ResolveEngine(e.Id) == engine).Id;
        project.WizardPlan = new WizardProjectPlan { LanguageId = "C", EngineId = engineId, SystemIds = ["WIN"], BaseMonths = 8, ScalePercent = 50 };
        var source = dev.CompletedProjects.First();
        source.WizardPlan = project.WizardPlan with { EngineId = null };
        source.Phase = DevPhase.Released;
        source.Sales = 30000;
        source.FinalScore = 75;
        source.EstimatedMonths = 8;
        source.F06BaseGameTeamSize = 4;
        source.Platform = Platform.PC;
        int errors = 0;
        async Task Case(string name, Func<Task> run)
        {
            try { await run(); }
            catch (Exception ex) { errors++; GD.PrintErr("U03 CASE " + name + " " + ex); }
            menu.Close();
            await Frames(3);
        }
        void OpenEngine()
        {
            menu = new DevMenu(gm);
            menu.ShowEnginePage();
            typeof(DevMenu).GetField("_selectedEngine", PrivateInstance).SetValue(menu, engine);
            var field = typeof(DevMenu).GetField("_enginePage", PrivateInstance);
            field.SetValue(menu, Enum.Parse(field.FieldType, "BizSettings"));
            typeof(DevMenu).GetMethod("RenderEngineBiz", PrivateInstance).Invoke(menu, null);
        }
        Control Body() => (Control)typeof(DevMenu).GetField("_content", PrivateInstance).GetValue(menu);
        async Task Open(string name) { await Frames(3); U03Press(Body().FindChildren("*", "Button", owned:false).OfType<Button>().Last(b => b.Text == Loc.Tr(name == "U03Clients" ? "r2.u03.clients" : name == "U03Versions" ? "r2.u03.versions" : name == "U03Seed" ? "r2.u03.seed" : name == "U03Framework" ? "r2.u03.framework" : "r2.u03.original") && !b.IsQueuedForDeletion())); await Frames(3); }
        async Task Shot(string name, Control control = null)
        {
            if (control != null) {
                for (Node parent = control.GetParent(); parent != null; parent = parent.GetParent())
                    if (parent is ScrollContainer scroll) { scroll.EnsureControlVisible(control); break; }
            }
            await Snap(name, gm);
        }
        await Case("clients", async () => {
            OpenEngine(); await Open("U03Clients"); await Shot("clients");
            U03Press(U03Visible<Button>(Body(), "U03Refusal")); await Frames(3);
            var q = gm.PreviewEngineRefusal(engine, buyer);
            U03Check(!gm.Pressure.GetEffects(q.Product, q.Target.CompanyId, gm.GameMonth, null).CanLicense, "client permitted → refused");
            U03Press(U03Visible<Button>(Body(), "U03Refusal")); await Frames(3);
            U03Check(gm.Pressure.GetEffects(q.Product, q.Target.CompanyId, gm.GameMonth, null).CanLicense, "client refused → permitted");
            U03Visible<SpinBox>(Body()).Value = 2100; await Shot("seat");
            U03Press(U03Visible<Button>(Body(), "U03Confirm"));
            U03Check(engine.LicensePerSeat && engine.SubscriptionPrice == 2100, "monthly price 2100 per seat");
        });
        await Case("seed", async () => {
            menu.RenderPublishingCenter(); await Open("U03Seed");
            var edit = U03Visible<LineEdit>(Body()); edit.Text = "Meridian"; edit.EmitSignal(LineEdit.SignalName.TextChanged, edit.Text);
            await Shot("seed"); float before = res.Money; U03Press(U03Visible<Button>(Body(), "U03Confirm")); await Frames(3);
            var studio = ai.Studios.Single(s => s.Name == "Meridian");
            U03Check(res.Money < before && studio.PlayerShares > 0, $"seed {before} → {res.Money}, stake {studio.PlayerShares}%");
        });
        var partner = ai.Studios.FirstOrDefault(s => s.Name == "Meridian") ?? buyer;
        partner.Releases.Add(new() { Name = "Vesper", Score = 75 });
        partner.PostCash(4000000, StudioCashKind.Grant, "test");
        await Case("framework", async () => {
            menu.RenderPublishingCenter(); await Open("U03Framework"); var picker = U03Visible<OptionButton>(Body());
            U03Select(picker, Enumerable.Range(0, picker.ItemCount).First(i => picker.GetItemText(i) == partner.Name));
            await Shot("framework"); float before = res.Money; U03Press(U03Visible<Button>(Body(), "U03Confirm")); await Frames(3);
            U03Check(gm.ReadStudioFramework(partner.Name) != null, $"framework {before} → {res.Money}"); await Shot("framework-exit");
            U03Press(U03Visible<Button>(Body(), "U03Confirm")); U03Check(res.Money == before, $"exit refund → {res.Money}");
        });
        await Case("finance", async () => {
            var firm = industry.Rivals.Firms.First(f => f.Name == partner.Name);
            firm.DistributionAccounts = Math.Max(1000000, firm.DistributionAccounts);
            var popup = new GameDevPopup(gm); popup.ShowProjectStatus(project); await Frames(3);
            var button = U03Visible<Button>(gm, "U03Finance"); U03Press(button); await Frames(3);
            var section = button.GetParent().GetChildren().OfType<PanelContainer>().Last();
            var options = section.FindChildren("*", "OptionButton", owned:false).OfType<OptionButton>().ToArray();
            U03Select(options.Last(), 1); var sign = U03Visible<Button>(section,"U03Confirm"); await Shot("project-finance",sign);
            float before = res.Money; U03Press(sign); U03Check(gm.ReadGamePublishingFinance(project) != null, $"finance {before} → {res.Money}"); popup.Close();
        });
        foreach (var c in gm.FindChildren("*", "Control", owned:false).OfType<DragPanel>()) c.Hide();
        await Case("migration", async () => {
            var popup = new GameDevPopup(gm); popup.ShowProjectStatus(project); await Frames(3);
            var sign = U03Visible<Button>(gm,"U03Confirm"); await Shot("migration",sign); float before = project.EstimatedMonths;
            U03Press(sign); U03Check(project.EngineGeneration == engine.Generation && project.EstimatedMonths > before, $"migration 1 → {project.EngineGeneration}, months {before} → {project.EstimatedMonths}"); popup.Close();
        });
        foreach (var c in gm.FindChildren("*", "Control", owned:false).OfType<DragPanel>()) c.Hide();
        await Case("port", async () => {
            menu.OpenDesktopFollowup(source,PostReleaseType.Port); await Frames(3);
            var sign = U03Visible<Button>(Body(),"U03Confirm"); var section = sign.GetParent();
            var picker = section.GetChildren().OfType<OptionButton>().Single(); var team = teams.Teams.OrderByDescending(dev.CanTakeProject).First();
            var offers = dev.PreviewGameSystemPorts(source,team); U03Select(picker,Array.FindIndex(offers.ToArray(),q => q.BlockedReason == null));
            await Shot("system-port",sign); int before = dev.Projects.Count; U03Press(sign); U03Check(dev.Projects.Count == before + 1,$"port {before} → {dev.Projects.Count}, OS {dev.Projects.Last().WizardPlan.SystemIds[0]}");
        });
        await Case("publisher", async () => {
            var pending = new AIStudio.AIGameRelease { Name = "Summer Light", Score = 78, WorkSerial = 80011, EngineSlot = -1, ReleaseMonth = gm.GameMonth + 3 };
            ai.UpcomingReleases.Add((partner,pending,3));
            var deal = (GameDevManager.PublishedDeal)typeof(GameDevManager).GetMethod("CreatePublishingOutreachDeal",PrivateInstance).Invoke(dev,[partner]); dev.AvailableDeals.Add(deal);
            menu.RenderPublishingCenter(); await Frames(3);
            var sign = Body().FindChildren("*", "Button", owned:false).OfType<Button>().First(b => b.Text == Loc.Tr("development.publisher.sign"));
            var pick = Body().GetChildren().OfType<OptionButton>().Last(); U03Select(pick,1); await Shot("publisher-finance",sign);
            float before = res.Money; U03Press(sign); U03Check(dev.PublishedProjects.Any(p => p.WorkSerial == pending.WorkSerial),$"publisher {before} → {res.Money}");
        });
        await Case("middleware", async () => {
            menu = new DevMenu(gm); menu.ShowEnginePage(); await Frames(3);
            U03Press(U03Visible<Button>(Body(), "U03Middleware")); await Frames(3);
            var options = Body().FindChildren("*", "OptionButton", owned: false).OfType<OptionButton>().ToArray();
            var sign = U03Visible<Button>(Body(), "U03Confirm");
            for (int kind = 0; sign.Disabled && kind < options[0].ItemCount; kind++) {
                U03Select(options[0], kind);
                for (int language = 0; sign.Disabled && language < options[1].ItemCount; language++) {
                    U03Select(options[1], language);
                    for (int os = 0; sign.Disabled && os < options[2].ItemCount; os++) U03Select(options[2], os);
                }
            }
            await Shot("middleware", sign);
            float opening = res.Money; U03Press(sign);
            U03Check(gm.U03PlayerComponents().Length > 0 && res.Money < opening, $"middleware {opening} → {res.Money}");
        });
        await Case("original", async () => {
            menu.RenderPublishingCenter(); await Open("U03Original"); var text = U03Visible<LineEdit>(Body()); text.Text = "Orion"; text.EmitSignal(LineEdit.SignalName.TextChanged,text.Text);
            var choices = Body().FindChildren("*","OptionButton",owned:false).OfType<OptionButton>().ToArray(); U03Select(choices[2],1);
            var sign = U03Visible<Button>(Body(),"U03Confirm");
            for (int i=0;sign.Disabled && i<choices[0].ItemCount;i++) U03Select(choices[0],i);
            await Shot("original",sign); U03Press(sign);
            var signed = gm.ListOriginalProducts(EmpireFrame.Player).Single(r => r.Title == "Orion");
            U03Check(signed.U03PlayerPublishing, "original signed with player publisher");
            // Exercise delivery and net receipts through the signed order.
            await Frames(3);
            var replacement = U03Visible<Button>(Body(), "U03Replace");
            U03Press(replacement); await Frames(3); await Shot("replacement");
            U03Press(U03Visible<Button>(Body(), "U03Back")); await Frames(3);
            var settle = typeof(GameManager).GetMethod("SettleOriginalProducts", PrivateInstance);
            for (int month = gm.GameMonth + 1; month <= signed.TargetMonth + 12; month++) {
                gm.GameMonth = month;
                settle.Invoke(gm, null);
                if (gm.ListOriginalProducts(EmpireFrame.Player).Single(r => r.Id == signed.Id).Closed != null) break;
            }
            var shipped = gm.ListOriginalProducts(EmpireFrame.Player).Single(r => r.Id == signed.Id);
            U03Check(shipped.Delivered && shipped.Milestones == 3, $"original accepted {shipped.Milestones}/3, work {shipped.ReleasedWorkId}");
            var sku = ai.Studios.Single(st => st.Name == shipped.Contractor).Releases.Single(r => r.WorkSerial == shipped.WorkSerial);
            var publisherAccount = dev.PublishedProjects.Single(p => p.StudioName == shipped.Contractor && p.WorkSerial == shipped.WorkSerial);
            var owner = ai.Studios.Single(st => st.Name == shipped.Contractor);
            float opening = res.Money;
            var retained = dev.F17SplitStudioPayout(owner, sku, 10000);
            gm.SettleOriginalProductRevenue(owner, shipped.WorkSerial, retained);
            U03Check(publisherAccount.IsReleased && Math.Abs((res.Money - opening) - 10000 * shipped.SponsorRevenueShare) < 5,
                $"original net 10000, publisher {res.Money-opening}, developer {retained}");
            menu.RenderPublishingCenter(); await Open("U03Original");
            U03Press(U03Visible<Button>(Body(), "U03Rights")); await Frames(3);
            var offers = Body().FindChildren("*", "OptionButton", owned:false).OfType<OptionButton>().Where(c => c.IsVisibleInTree()).ToArray();
            var assign = U03Visible<Button>(Body(), "U03Confirm");
            // Use the funded studio so the buyer can accept under the normal cash-risk rule.
            int buyerIndex = Enumerable.Range(1, offers[1].ItemCount - 1).Single(i => offers[1].GetItemText(i) == partner.Name);
            U03Select(offers[1], buyerIndex);
            await Shot("rights", assign);
            U03Press(assign);
            var transferred = gm.ListOriginalProducts(EmpireFrame.Player).Single(r => r.Id == signed.Id);
            U03Check(transferred.AssignedOwner == partner.Name, "IP assigned after all required signatures: " + transferred.AssignedOwner);

        });
        await Case("export", async () => {
            OpenEngine(); await Open("U03Versions"); var picker = U03Visible<OptionButton>(Body()); Button sign = U03Visible<Button>(Body(),"U03Confirm");
            for(int i=0;sign.Disabled && i<picker.ItemCount;i++) U03Select(picker,i);
            await Shot("export"); U03Press(sign); U03Check(engine.PendingExport != null,$"export order {engine.PendingExport?.SystemId}, work {engine.DevMonthsRemaining}");
        });
        await Case("retire", async () => {
            // A second idle generation allows a retirement while the first team is still porting.
            var old = new GameEngine { Name="Northstar Classic", Generation=1 }; gm.Engines.Add(old); engine=old;
            OpenEngine(); await Open("U03Versions"); var sign = Body().FindChildren("*","Button",owned:false).OfType<Button>().Last(b=>b.Text==Loc.Tr("ui.confirm"));
            await Shot("retire",sign); U03Press(sign); U03Check(old.IsDeprecated && old.SupportEndsMonth>gm.GameMonth,$"retirement month {gm.GameMonth} → {old.SupportEndsMonth}");
        });
        await Case("platform-commission", async () => {
            var model = new IndustryHardwareProduct { Id = 9801, Name = "Lyra", LaunchMonth = gm.GameMonth + 14,
                Blueprint = new IndustryHardwareBlueprint { Form = IndustryDevice.Home } };
            industry.Hardware.Products.Add(model);
            menu = new DevMenu(gm); menu.RenderPublishingCenter(); await Open("U03Original");
            var picks = Body().FindChildren("*", "OptionButton", owned:false).OfType<OptionButton>().ToArray();
            U03Select(picks[1], Enumerable.Range(0, picks[1].ItemCount).First(j => picks[1].GetItemText(j) == model.Name));
            var input = U03Visible<LineEdit>(Body()); input.Text = "Lyra Dawn"; input.EmitSignal(LineEdit.SignalName.TextChanged,input.Text);
            var sign = U03Visible<Button>(Body(),"U03Confirm");
            for (int j = 0; j < picks[0].ItemCount && sign.Disabled; j++) U03Select(picks[0],j);
            await Shot("platform-commission",sign); U03Press(sign); await Frames(3);
            var order = gm.ListOriginalProducts(EmpireFrame.Player).Single(o => o.Title == "Lyra Dawn");
            var settle = typeof(GameManager).GetMethod("SettleOriginalProducts",PrivateInstance);
            for (;gm.GameMonth < order.TargetMonth+1;) { gm.GameMonth++; settle.Invoke(gm,null); }
            var before = industry.OriginalProductOrders.Single(o => o.Id == order.Id);
            U03Check(before.Milestones == 2 && !before.Delivered,"commission awaits platform shipment after two milestones");
            var outgoing = ai.Studios.Single(st => st.Name == order.Contractor);
            U03Check(gm.ArchivePopulationCompany(outgoing),"outgoing contractor ceased operating");
            var replace = Body().FindChildren("*", "Button", owned:false).OfType<Button>().Last(b => b.Text == Loc.Tr("engine.staff.change") && b.IsVisibleInTree());
            U03Press(replace); await Frames(3);
            var pick = U03Visible<OptionButton>(Body()); var approve = U03Visible<Button>(Body(),"U03Confirm");
            for (int j = 0; j < pick.ItemCount && approve.Disabled; j++) U03Select(pick,j);
            await Shot("replacement-quote",approve); U03Press(approve);
            var replaced = industry.OriginalProductOrders.Single(o => o.Id == order.Id);
            U03Check(replaced.Contractor != order.Contractor && replaced.Milestones == 2,"replacement retains two accepted milestones");
            gm.GameMonth = Math.Max(gm.GameMonth+1, model.LaunchMonth); model.ShippedUnits=50000;
            model.FirstSale = new IndustryHardwareSale { Month=gm.GameMonth, Units=50000 };
            for (int j=0; j<8 && !industry.OriginalProductOrders.Single(o=>o.Id==order.Id).Delivered;j++) { settle.Invoke(gm,null); if (!industry.OriginalProductOrders.Single(o=>o.Id==order.Id).Delivered) gm.GameMonth++; }
            U03Check(industry.OriginalProductOrders.Single(o=>o.Id==order.Id).Delivered,"commission delivered after hardware shipment");
        });
        if (errors != 0) throw new InvalidOperationException($"{errors} failed UI cases");
    }
}
