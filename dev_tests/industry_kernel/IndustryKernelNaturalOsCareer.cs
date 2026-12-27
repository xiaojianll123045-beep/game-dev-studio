#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public partial class IndustryKernelCareer
{
    partial void StartNaturalOsCareer(string dir, ref Task run) => run = NaturalOsCareer(dir);

    private async Task NaturalOsCareer(string dir)
    {
        const string preClose = "user://os-natural-before-receipt.json";
        const string finalSlot = "user://os-natural-first-receipt.json";
        var tech = game.IndustryTech;
        var os = Campaign.OperatingSystem;
        var hw = Campaign.Hardware;
        var lab = hw.Engineering;
        var rules = IndustryOsRules.Read(Godot.FileAccess.GetFileAsString("res://scripts/HardwareEngineering/hw_os_balance.json"));
        if (game.GameMonth != 0 || game.CampaignStartYear != 1980 || tech.CompilerMaturity != 0 || tech.WallsCleared != 0 ||
            lab.Researched != 0 || os.Release != null || os.Drivers.Count != 0 || os.PendingLicensed != 0)
            throw new Exception("Expected a normal 1980 month-zero career");
        CheckNoOwnHardware();
        var wallet = game.ResMgr;
        using var log = new StreamWriter(Path.Combine(dir, "os-natural-career.jsonl")) { AutoFlush = true };
        void Record(string action, object data) => log.WriteLine(JsonSerializer.Serialize(new { month = game.GameMonth, action, data }));
        Record("origin", new { game.CampaignStartYear, cash=wallet.Money, tech.CompilerMaturity, lab.Researched, employees=game.GetNode<EmployeeManager>("EmployeeManager").Employees.Count });
        var teams = game.GetNode<TeamManager>("TeamManager");
        var contracts = 0;
        while (game.GameMonth < 600 && game.HasStudioClock) {
            int month = game.GameMonth;
            // The team selection and signature are the same controls as the player's contract board.
            foreach (var team in teams.Teams.Where(t => t.Task == TeamTask.None).ToArray()) {
                var offer = game.OutsourceTaskPool.Where(t => !t.Accepted && teams.CanTakeContract(team,t.RequiredSkill,t.RequiredLevel))
                    .OrderByDescending(t => t.GarageScrolling).ThenByDescending(t => t.Reward / Math.Max(1,t.Duration)).FirstOrDefault();
                if (offer == null) continue;
                Call("ShowContractTeamPicker", offer, (Action)(() => {}));
                var panel = GetTree().GetNodesInGroup("TutorialContractWindow").OfType<Control>().Last(c => c.IsVisibleInTree() && !c.IsQueuedForDeletion());
                var pick = panel.FindChildren("*","CheckBox",true,false).OfType<CheckBox>().Single(c => c.TooltipText == team.Name);
                pick.ButtonPressed = true;
                var sign = panel.FindChildren("*","Button",true,false).OfType<Button>().Single(b => b.Text == Loc.Tr("dev.take_contract"));
                if (sign.Disabled) throw new Exception("Eligible contract signature disabled");
                sign.EmitSignal(BaseButton.SignalName.Pressed);
                if (team.Task != TeamTask.Outsource || team.CurrentContract?.Payment != offer.Reward || (!offer.Accepted && game.OutsourceTaskPool.Contains(offer))) throw new Exception("Contract signature did not bind a team");
                contracts++;
                Record("sign-contract", new { offer.Name, offer.Reward, offer.Duration, team=team.Name, deposit=team.CurrentContract.Value.DepositPaid });
                game.CloseAll();
            }

            if (game.IndustryYear >= 1984 || tech.ActiveWallId.Length != 0) {
                string area = tech.WallsCleared == 0 ? "architecture" : "compiler";
                if (!tech.HasResearchPriority(area)) {
                    if (tech.HasResearchPriority("architecture")) tech.SetResearchPriority("architecture",false);
                    tech.SetResearchPriority(area,true); // command behind TechFocus checkboxes
                    Record("prioritize-research",area);
                }
                int budget = os.Release != null || wallet.Money < 160000 ? 0 : wallet.Money > 650000 || tech.MonthlyFunding==48000 && wallet.Money>350000 ? 48000 : 12000;
                if (budget != tech.MonthlyFunding) {
                    var page = new VBoxContainer(); AddChild(page);
                    try {
                        Call("BuildIndustryTechnology",page);
                        var button = page.FindChildren("*","Button",true,false).OfType<Button>().Single(b => b.Text == Loc.TrF("industry.tech.fund",budget));
                        if (button.Disabled) throw new Exception("Budget option disabled");
                        button.EmitSignal(BaseButton.SignalName.Pressed);
                        if (tech.MonthlyFunding != budget) throw new Exception("Budget option did not apply");
                    } finally { page.Free(); }
                    Record("monthly-research-budget",budget);
                }
                var route = tech.Proposals().SelectMany(p => p.Routes).FirstOrDefault(r => r.Id is "bank" or "compiler");
                if (route != null && wallet.Money >= tech.PrototypeCost(route)) {
                    Call("AuthorizeIndustryRoute",route,month); // technology desk's quoted option and payment
                    if (tech.ActiveRouteId != route.Id) throw new Exception("Offered route was not authorized");
                    Record("authorize-route",new {route.Id,route.Cost,route.Months});
                }
            }
            if (hw.Draft.Architecture == 1 && tech.WallsCleared > 0) {
                var page = new VBoxContainer(); AddChild(page);
                try {
                    Call("BuildIndustryHardware",page);
                    var label = page.FindChildren("*","Label",true,false).OfType<Label>().First(l => l.Text == Loc.Tr("industry.hardware.architecture"));
                    var picker = label.GetParent().GetChildren().OfType<OptionButton>().Single();
                    if (picker.ItemCount > 1) {
                        picker.Select(1); picker.EmitSignal(OptionButton.SignalName.ItemSelected,1);
                        if (hw.Draft.Architecture != 2) throw new Exception("Draft core picker did not select generation 2");
                        Record("select-lab-prototype-core",hw.Draft.Architecture);
                    }
                } finally { page.Free(); }
            }
            foreach (var node in new[]{HardwareEngineeringPlugin.Timer, HardwareEngineeringPlugin.Preempt, HardwareEngineeringPlugin.Hal}) {
                if (os.Plugins.HasFlag(node)) continue;
                if (lab.ResearchDue < 0 && (node == HardwareEngineeringPlugin.Timer || hw.Draft.Architecture >= 2) && wallet.Money >= HardwareEngineeringBalance.Get("osResearchCost")) {
                    bool learned = lab.Researched.HasFlag(node);
                    PressOsButton(Loc.Tr("industry.os.node." + node));
                    Record(learned ? "enable-os-node" : "order-os-research",new {node=node.ToString(), lab.ResearchDue, cash=wallet.Money});
                }
                break;
            }
            if (os.Plugins.HasFlag(HardwareEngineeringPlugin.Hal) && !os.GuiKit && wallet.Money >= rules.GuiCost) {
                PressOsButton(Loc.Tr("industry.os.kernel.Balanced"));
                PressOsButton(string.Format(Loc.Tr("industry.os.buildGui"),rules.GuiCost));
                Record("develop-graphical-shell",new { os.GuiKit, os.Kernel });
            }
            if (os.Release == null && os.GuiKit && tech.CompilerAvailable && tech.CompilerMaturity >= rules.CompilerMaturity && wallet.Money >= rules.ReleaseCost) {
                PressOsButton(Loc.Tr("industry.os.model.Oem"));
                if (os.Release?.Distribution != IndustryOsDistribution.Oem) throw new Exception("Release did not publish");
                Record("publish-oem",new { os.Release,tech.CompilerMaturity });
            }
            if (os.Release != null) {
                var page = new VBoxContainer(); AddChild(page);
                try {
                    game.BuildIndustryOperatingSystem(page);
                    foreach (var target in game.RivalTargets().Where(t => !t.Own).ToArray()) {
                        string key = $"rival/{target.Maker}/{target.ModelQuarter}";
                        if (os.Drivers.ContainsKey(key)) continue;
                        var maker = Campaign.Rivals.Firms.Single(f => f.Name == target.Maker);
                        var model = maker.ShippedModels[target.ModelQuarter];
                        string name = maker.Name + " · " + Call("EngineeringDate",model.FirstShipment);
                        string caption = string.Format(Loc.Tr("industry.os.certify"),name,rules.CertificationCost+rules.SupportMonths*rules.SupportPerMonth);
                        var button = page.FindChildren("*","Button",true,false).OfType<Button>().SingleOrDefault(b => b.Text == caption && !b.Disabled);
                        if (button == null) continue;
                        button.EmitSignal(BaseButton.SignalName.Pressed);
                        if (os.Drivers[key].Observed != model.Players) throw new Exception("Wrong certification baseline");
                        Record("certify-retail-sku",new { key, model.FirstShipment, baseline=model.Players, cash=wallet.Money });
                    }
                } finally { page.Free(); }
            }
            var incoming = (from firm in Campaign.Rivals.Firms from model in firm.ShippedModels
                            let key = $"rival/{firm.Name}/{model.Key}" let driver = os.Drivers.GetValueOrDefault(key)
                            where driver != null && model.Value.Players > driver.Observed
                            select new { maker=firm.Name,sku=model.Key, baseline=driver.Observed, sold=model.Value.Players,
                                retail=Campaign.MarketDeviceSales.Where(r=>r.Month==month && r.Maker==firm.Name && r.ModelQuarter==model.Key).Sum(r=>(long)r.Units) }).ToArray();
            if (incoming.Length > 0 && !(bool)Call("SaveGame",preClose)) throw new Exception("Unbilled player save failed");
            Call("OnMonthEnd");
            CheckNoOwnHardware();
            if (game.GameMonth != month+1 || game.Kernel.Month != game.GameMonth || os.Statement?.Month != game.GameMonth)
                throw new Exception($"Career stopped before close {month+1}");
            Record("close",new { cash=wallet.Money,tech.CompilerMaturity,tech.WallsCleared,tech.ActiveRouteId,tech.LastPortfolioCharge,known=lab.Researched.ToString(),
                os.KernelMonth, signed=os.Drivers.Count, offered=game.RivalTargets().Count(t=>!t.Own), incoming,os.Statement,
                ownProducts=hw.Products.Count, ownLines=hw.Lines.Count, ownUnits=hw.ShippedUnits });
            if (os.Statement.Royalties > 0) {
                var receipt = wallet.Cashbook.Single(e=>e.ReasonKey=="industry.os.cash.oem");
                var debits = Campaign.Population.Active.Where(c=>c.CashBook!=null).SelectMany(c=>c.CashBook.Vouchers
                    .Where(v=>v.Source=="player-os" && v.Kind==StudioCashKind.Royalty).Select(v=>new { c.Id, c.Name,v.Month,v.Amount })).ToArray();
                if (incoming.Length==0 || incoming.Any(x=>x.sold-x.baseline!=x.retail) || os.Statement.Installs<=0 ||
                    receipt.Category!="engine_license" || receipt.Amount!=os.Statement.Royalties || debits.Length==0 || debits.Any(v=>v.Month!=game.GameMonth || !incoming.Any(x=>x.maker==v.Name)) ||
                    debits.Sum(v=>v.Amount)!=-receipt.Amount || game.KernelLastStatement.Receipts<receipt.Amount)
                    throw new Exception("First OEM payment failed retail, buyer, wallet or finance reconciliation");
                string hash = game.IndustryWorldHash();
                if (!(bool)Call("SaveGame",finalSlot) || !(bool)Call("LoadGame",preClose)) throw new Exception("First OEM save/reload");
                Call("OnMonthEnd");
                string replayHash = game.IndustryWorldHash();
                var replayReceipt = wallet.Cashbook.Single(e=>e.ReasonKey=="industry.os.cash.oem");
                if (hash != replayHash || replayReceipt != receipt) {
                    var firstWorld = File.ReadAllText(ProjectSettings.GlobalizePath(finalSlot));
                    File.WriteAllBytes(Path.Combine(dir, "first-world.json"), IndustryReplayWorld.Canonical(firstWorld));
                    File.WriteAllBytes(Path.Combine(dir, "replayed-world.json"), IndustryReplayWorld.Canonical(Save()));
                    throw new Exception($"Receipt replay diverged: world {hash} / {replayHash}, receipt equal={receipt == replayReceipt}");
                }
                if (!(bool)Call("LoadGame",finalSlot)) throw new Exception("Paid player save rejected");
                Call("TickIndustryCampaign");
                string paidHash = game.IndustryWorldHash();
                int receiptCount = wallet.Cashbook.Count(e => e.ReasonKey == "industry.os.cash.oem");
                if (paidHash != hash || receiptCount != 1) {
                    var firstWorld = File.ReadAllText(ProjectSettings.GlobalizePath(finalSlot));
                    File.WriteAllBytes(Path.Combine(dir, "paid-world.json"), IndustryReplayWorld.Canonical(firstWorld));
                    File.WriteAllBytes(Path.Combine(dir, "restored-paid-world.json"), IndustryReplayWorld.Canonical(Save()));
                    throw new Exception($"Paid slot replay diverged: world {hash} / {paidHash}, OEM receipt count={receiptCount}");
                }
                CheckNoOwnHardware();
                Record("first-oem-receipt",new {incoming,os.Statement,receipt,debits,contracts,hash});
                GD.Print($"KERNEL_OS_NATURAL month={game.GameMonth} contracts={contracts} installs={os.Statement.Installs} royalties={receipt.Amount:R} replay={hash}");
                return;
            }
            if (game.GameMonth % 6 == 0) { game.CloseAll(); await Frame(); }
        }
        if (!(bool)Call("SaveGame","user://os-natural-stop.json")) throw new Exception("Failed to capture stopping state");
        throw new Exception($"No OEM receipt by month {game.GameMonth}, cash {wallet.Money:R}, maturity {tech.CompilerMaturity:R}, release {os.Release}, certified {os.Drivers.Count}");
    }
}
#endif
