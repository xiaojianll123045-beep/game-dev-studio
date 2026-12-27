using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void U06FoundryOffer(Container panel, IndustryHardwareProduct product, RegionalFoundry[] vendors, Action refresh, string supplier)
    {
        var rules = FoundryMarketRules.Config.Value;
        var form = new U06Form(panel, product.Name + " · " + U06Text("contract"));
        var vendor = form.Pick(HardwareText("tender"),vendors.Select(FoundryDisplay));
        var duration = form.Number(Loc.Tr("devmenu.months_unit"),rules.MaxMonths,rules.MinMonths,rules.MaxMonths);
        var units = form.Number(Loc.Tr("economy_finance.units"),1,1,int.MaxValue);
        var locked = form.Toggle(U06Fixed,false);
        vendor.Name = "SiliconVendor_" + product.Id;
        units.Name = "SiliconUnits_" + product.Id;
        var supply = WorkspaceUi.Text(""); supply.Name = "SiliconSupply_" + product.Id; form.Box.AddChild(supply);
        var detail = WorkspaceUi.Text(""); form.Box.AddChild(detail);
        var warning = WorkspaceUi.Text("", color: WorkspaceUi.Warn); form.Box.AddChild(warning);
        int month = GameMonth;
        FixF21FoundryQuote displayed = null;
        FixF21FoundryQuote Quote() => PreviewFoundryCommitment(product, vendors[vendor.Selected], (int)units.Value,
            (int)duration.Value, supplier, locked.ButtonPressed);
        bool signed = false;
        Button sign = null;
        sign = WorkspaceUi.ActionButton(U06Text("sign") + " · " + product.Name, Confirm);
        sign.Name = "SiliconSign_" + product.Id;
        sign.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        form.Box.AddChild(sign);
        void Confirm()
        {
            if (signed || !form.Box.IsInsideTree() || form.Box.IsQueuedForDeletion()) return;
            if (_closingMonth || month != GameMonth || !Hardware.Products.Contains(product) || Quote() != displayed) {
                ShowQuote();
                warning.Text = Loc.Tr("research_portfolio.period_or_save_changed"); return;
            }
            if (displayed.UnavailableReason != null || !SignFoundryCommitment(product, vendors[vendor.Selected],
                (int)units.Value, (int)duration.Value, supplier, locked.ButtonPressed)) {
                ShowQuote(); warning.Text = displayed.UnavailableReason ?? Loc.Tr("industry.gov.unavailable"); return;
            }
            signed = sign.Disabled = true;
            refresh();
        }
        void ShowQuote()
        {
            if (signed || !Hardware.Products.Contains(product)) { sign.Disabled = true; return; }
            var f = vendors[vendor.Selected];
            var s = PreviewSiliconSupply(product, f);
            var q = displayed = Quote(); month = GameMonth;
            supply.Text = $"{CapacityLabel("silicon_" + s.Binding)} · {CapacityLabel("cover")} {s.MaterialCover:N2}\n" +
                $"{CapacityLabel("spot")} {s.SpotUnits:N0} × ¥{s.SpotUnitPrice:N2} (×{s.SpotMultiplier:N2}) · {U06Text("contract")} {EngineeringDate(GameMonth + 1)} {s.ContractUnits:N0}\n" +
                $"{s.DieMm2:N1} mm² · {CapacityLabel("yield")} {s.GoodPerWafer:N1} · {CapacityLabel("pack")} ¥{s.PackagingAndTestPerUnit:N2} · {CapacityLabel("design")} ¥{s.Nre:N0}";
            detail.Text = Loc.TrF("industry.competition.foundry_deposit", product.Name, q.Deposit) +
                $"\n{U06Currency(q.ForeignUnit,q.UnitPrice)} · {Loc.Tr("set.save_monthly")} ¥{q.MonthlyDueAtQuote:N2} · {Loc.Tr("ui.capacity")} {q.Capacity:N0}\n{EngineeringDate(GameMonth+1)} — {EngineeringDate(GameMonth+(int)duration.Value)} · {U06Months(f.LeadMonths)} · {U06Text("minimum_due")} ¥{q.UnusedMinimum:N2}";
            warning.Text = q.UnavailableReason ?? "";
            sign.Disabled = q.UnavailableReason != null;
        }
        vendor.ItemSelected += _ => ShowQuote();
        duration.ValueChanged += _ => ShowQuote();
        units.ValueChanged += _ => ShowQuote();
        locked.Toggled += _ => ShowQuote();
        ShowQuote();
    }
    private static string U06Currency(FixF21ForeignAmount fx, decimal unit) => fx == null ? $"CNY {unit:N2}" : $"{fx.Currency} {fx.Units:N4} ≈ ¥{unit:N2}";

    private void U06ChipContract(Container panel, IndustryChipProject chip, Action refresh)
    {
        var vendors = RegionalFoundries(); if (vendors.Length == 0) return;
        var rules = FoundryMarketRules.Config.Value;
        var form = new U06Form(panel, chip.Spec.Name + " · " + U06Text("contract"));
        var vendor = form.Pick(HardwareText("tender"), vendors.Select(FoundryDisplay));
        var duration = form.Number(Loc.Tr("devmenu.months_unit"), rules.MinMonths,rules.MinMonths,rules.MaxMonths);
        var units = form.Number(Loc.Tr("economy_finance.units"),1,1,int.MaxValue);
        var locked = form.Toggle(U06Fixed,false);
        ChipFoundryPreview Quote() => PreviewChipFoundryCommitment(chip,vendors[vendor.Selected],(int)units.Value,(int)duration.Value);
        form.Offer(U06Text("sign"), () => {
            var q = Quote(); var fx = F21ForeignUnit(q.Region,HomeRegion,q.UnitPrice,GameMonth,locked.ButtonPressed);
            decimal invoice = q.UnitPrice * q.RequestedUnits;
            decimal due = invoice * (1 - (decimal)HardwareEngineeringBalance.Get("contractDeposit")) + q.Duty + q.Freight + q.PortFee + F21InputVat(HomeRegion,q.Region,invoice,q.Duty);
            return (Loc.TrF("industry.competition.foundry_deposit",chip.Spec.Name,q.Deposit) + $"\n{U06Currency(fx,q.UnitPrice)} · {Loc.Tr("set.save_monthly")} ¥{due:N2} · {EngineeringDate(q.Start)} — {EngineeringDate(q.End-1)}\n{HardwareText("process")} {chip.Spec.Process} · {Loc.Tr("ui.capacity")} {q.AvailableUnits:N0} · {U06Months(q.DeliveryLead)} · {U06Text("contract")} {q.DownstreamMonthlyUnits:N0}\n{U06Text("landed")} ¥{q.Freight:N2} / ¥{q.Duty:N2} / ¥{q.PortFee:N2}", q.Reason);
        }, () => {
            var q = Quote(); return q.Reason == null && BookRegionalFoundry(chip.Stock ?? NewChipStock(chip.Spec),vendors[vendor.Selected],q.RequestedUnits,(int)duration.Value,q.UnitPrice,q.Start,chip,fixedHomeCurrency:locked.ButtonPressed);
        },refresh);
    }

    private void U06SystemSource(Container panel, LineEdit name, Action refresh)
    {
        var form = new U06Form(panel,HardwareText("slot.form")); var draft = Hardware.Draft;
        var rows = PreviewHardwareSystemChips(draft,0);
        var pick = form.Pick(HardwareText("select.model"),rows.Select(r => r.Name).Prepend(CrewText("沿用蓝图", "Use blueprint", "استخدام المخطط")));
        var batch = form.Number(Loc.Tr("economy_finance.units"),0,0,int.MaxValue);
        string ChipId() => pick.Selected == 0 ? draft.ChipId : rows[pick.Selected-1].ChipId;
        form.Offer(CrewText("按蓝图立项整机", "Start system from blueprint", "بدء نظام من المخطط"), () => {
            var r = PreviewHardwareSystemChips(draft,(int)batch.Value).FirstOrDefault(r => r.ChipId == ChipId());
            var q = PreviewHardwareSystem("u06-system-preview",name.Text,r?.Blueprint ?? draft,(int)batch.Value);
            return (r == null ? "" : $"{(r.Supplier == PlayerTechCompany ? Founder.CompanyName : HardwareCompanyStudio(r.Supplier)?.Name ?? r.Name)} · {r.InstructionSet} · {r.Performance:N2} / {r.Watts:N1} W\n{r.Blueprint.NodeNm} nm · V/f {new[]{"ECO","STD","OC"}[r.Blueprint.Vf]} · {Loc.Tr("campus.window.module.spare")} {r.Blueprint.SpareGroups * 5}% · {HwChoice(r.Blueprint.Accelerator)} · {EngineeringTier(r.Blueprint.FabTier)}\n{U06Count(r.QuotedUnits)} × {U06Cash(r.UnitPrice)} = {U06Cash(r.TotalComponentCost)} · {Loc.Tr("industry.hardware.IndustryTooling.Assembly")} {U06Cash(r.AssemblyCost)}\n{Loc.Tr("ui.available")} {U06Count(r.AvailableUnits)} · {U06Text("contract")} {r.ReservedUnits} · {U06Months(r.LeadMonths)}",r?.Reason ?? q.Error);
        }, () => TryStartHardwareSystemWithChip(IndustryReplay.Id("hardware-board").ToString("N"),name.Text,draft,(int)batch.Value,ChipId()) != null,refresh);
        name.TextChanged += _ => form.Update();
        if (!rows.Any(r => r.Supplier != PlayerTechCompany)) return;
        var rules = FoundryMarketRules.Config.Value;
        var units = form.Number(Loc.Tr("set.save_monthly"),1,1,int.MaxValue);
        var months = form.Number(Loc.Tr("devmenu.months_unit"),rules.MinMonths,rules.MinMonths,rules.MaxMonths);
        form.Offer(U06Text("sign"), () => { var q = PreviewChipSupplyAgreement(ChipId(),(int)units.Value,(int)months.Value);
            return (q.Agreement is {} a ? $"{EngineeringDate(a.StartMonth)} — {EngineeringDate(a.EndMonth-1)} · {U06Count(a.MonthlyUnits)} × {U06Cash(a.UnitPrice)} = {U06Cash(q.MonthlyValue)} · {Loc.Tr("ui.total_price")} {U06Cash(q.ContractValue)}" : "",q.Reason); },
            () => TrySignChipSupplyAgreement(ChipId(),(int)units.Value,(int)months.Value),refresh);
    }

    private void U06RegionalReceipts(Container panel, IndustryHardwareProduct product)
    {
        var close = Industry.Economy?.Published;
        if (product.Blueprint.Form == IndustryDevice.Peripheral) {
            panel.AddChild(WorkspaceUi.Text($"{U06Text("attach")} {HardwareEngineeringBalance.Get("f13PeripheralAttach"):P2} / {HardwareEngineeringBalance.Get("f13PeripheralReplacement"):P2} · {U06Count(product.LastSale.Orders)}"));
        }
        if (HardwareSegment(product.Blueprint) == 0) foreach (var (region, market) in Empire.Markets) {
            int form = DistributionForm(product.Blueprint.Form);
            int waiting = market.StockoutBuyers[form], returning = market.ReturningBuyers(form);
            if (waiting != 0 || returning != 0) panel.AddChild(WorkspaceUi.Text($"{Loc.Tr("opening.area." + region)} · {U06Text("returns")} {waiting:N0} / {returning:N0} / {(int)(waiting * HardwareEngineeringBalance.Get("f13StockoutReturn")):N0}"));
        }
        if (close == null) return;
        string id = RivalHardwareId(product);
        var receipts = close.Applied.Where(v => v.Id.Actor == "player" && v.Id.Business == "sale" &&
            (v.Id.Document == id || v.Id.Document == EngineeringCutId(id) || v.Id.Document == id + "/court" || v.Id.Document == EngineeringCutId(id) + "/court") && v.Entry is WorldEconomy.Sale);
        foreach (var group in receipts.GroupBy(v => (v.Area,v.Id.Document,v.Id.Close))) {
            var sales = group.Select(v => (WorldEconomy.Sale)v.Entry).ToArray();
            var units = sales.Sum(r => r.Units); var gross = sales.Sum(r => r.Gross);
            var region = group.Key.Area.ToString();
            panel.AddChild(WorkspaceUi.Text($"{Loc.Tr("opening.area." + region)} · {group.Key.Document} · {EngineeringDate(group.Key.Close)}\n" +
                $"{U06Count(units)} / {U06Count(sales.Sum(r => r.Orders))} · {Loc.Tr("news.revenue")} ¥{gross:N2}" +
                (units > 0 ? $" · {Loc.Tr("ui.price")} ¥{gross / units:N2}" : "")));
        }
    }

    private void U06Service(Container panel, int id, Action refresh)
    {
        var model = Hardware.Products.Find(p => p.Id == id); if (model == null) return;
        var service = model.F13Service;
        if (service.Incident == null && service.Repairs.Count == 0) return;
        var form = new U06Form(panel,model.Name + " · " + U06Text("recall"));
        form.Box.AddChild(WorkspaceUi.Text($"{U06Text("reserve")} {U06Cash(service.Liability)} · ×{service.PerformanceFactor:N2}"));
        if (service.Incident != null && service.RepairDue == 0) foreach (bool recall in new[]{true,false}) {
            string action = recall ? U06Text("recall") : U06Text("patch");
            form.Offer(action, () => { var q = PreviewHardwareDefect(id,recall);
                return ($"{U06Cash(q.Cost)} · {EngineeringDate(q.Completes)} · ×{q.PerformanceFactor:N2}\n{U06Text("batches")} {q.Consumers:N0} / {q.Channel:N0} / {q.Factory:N0}\n{U06Text("spares")} {q.Batches?.Where(b => b.ReadyMonth > GameMonth).Sum(b => b.Remaining) ?? 0:N0} / {q.SpareChips:N0}\n{U06Text("coverage")} {q.UpdateUnits:N0} / {q.Uncovered:N0} · {Loc.Tr("ui.capacity")} {q.MonthlyCapacity:N0}",q.Reason);
            }, () => ResolveHardwareDefect(id,recall),refresh);
        }
        if (service.RepairDue > 0) form.Box.AddChild(WorkspaceUi.Text($"{EngineeringDate(service.RepairDue)} · {Loc.Tr("ui.capacity")} {service.RecallMonthlyCapacity:N0}"));
        foreach (var b in (service.RecallBatches ?? service.LastCoverage).Concat(service.PatchCoverage)) {
            string region = string.IsNullOrEmpty(b.Region) ? model.Name : Loc.Tr("opening.area." + b.Region);
            form.Box.AddChild(WorkspaceUi.Text($"{EngineeringDate(b.Month)} · {region} · {U06Text("coverage")} {(b.Repaired+b.Patched):N0} / {b.Remaining:N0}" + (b.ReadyMonth > GameMonth ? " → " + EngineeringDate(b.ReadyMonth) : "")));
        }
    }
}
