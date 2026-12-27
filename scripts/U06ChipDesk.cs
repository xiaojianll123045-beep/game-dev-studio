using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    private Func<IndustryChipPolicy> U06Policy(U06Form form, IndustryHardwareBlueprint board, IndustryChipPolicy current)
    {
        string own = Loc.Tr("campus.window.own_fab"), foundry = Loc.Tr("campus.window.foundry");
        var route = form.Pick(HardwareText("tender"), new[]{own, own + " → " + foundry, foundry}, (int)current.Manufacturing);
        var bid = form.Pick(foundry, Enum.GetValues<IndustryBid>().Select(b => FoundryBidText(board,b,false)), (int)current.FoundryBid);
        var sale = form.Toggle(U06Text("external"),current.SellExternally);
        return () => new((IndustryChipManufacturing)route.Selected, sale.ButtonPressed, (IndustryBid)bid.Selected);
    }

    private void U06ChipPlan(Container panel, LineEdit name, Action refresh)
    {
        var draft = Hardware.Draft;
        var kind = draft.Accelerator == IndustryAccelerator.Graphics ? IndustryChipKind.Graphics : draft.Form == IndustryDevice.Coprocessor ? IndustryChipKind.Coprocessor : IndustryChipKind.FlagshipCpu;
        var form = new U06Form(panel, Loc.Tr("devmenu.new_project") + " · ASIC");
        var modes = new List<(string Label, Func<IndustryChipSpec,IndustryChipSpec> Apply)> { (Loc.Tr("devmenu.new_project") + " · ISA", spec => spec) };
        foreach (var chip in HardwareDevelopment.Chips.Where(c => c.Spec.OwnerId == PlayerTechCompany && c.PublishedMonth <= GameMonth && !HardwareDevelopment.RemainsSubjectToChipLicense(c.Spec)).DistinctBy(c => c.Spec.InstructionSet.Id))
            modes.Add((chip.Spec.Name + " · ISA", spec => spec with { InstructionSet = new(chip.Spec.InstructionSet.Id, IndustryInstructionSetMode.PreviousGeneration) { Extensions = chip.Spec.InstructionSet.Extensions }, Architecture = spec.Architecture with { Risc = chip.Spec.Architecture.Risc } }));
        if (WorldTechnology.IsAvailable("risc") && WorldTechnology.CanUse(PlayerTechCompany, "risc"))
            foreach (var isa in ResearchableChipInstructionSets())
                modes.Add(($"{Loc.Tr("devmenu.new_project")} · {isa.Name} {isa.Version}", spec => spec with {
                    InstructionSet = new(isa.Id, IndustryInstructionSetMode.New), Architecture = spec.Architecture with { Risc = true }
                }));
        foreach (var isa in AvailableChipInstructionSets()) modes.Add(($"{isa.Name} {isa.Version}", spec => spec with { InstructionSet = new(isa.Id,IndustryInstructionSetMode.PublicCompatible), Architecture = spec.Architecture with { Risc = true } }));
        foreach (var license in HardwareDevelopment.ChipLicenses.Where(l => l.BuyerId == PlayerTechCompany && l.Month <= GameMonth)) {
            var asset = license.Asset; bool core = asset.Kind == F15ChipIpKind.CpuCore;
            var source = core ? PublishedChip(asset.Id) : HardwareDevelopment.IsaFounder(asset.Id);
            if (source == null || core && source.Spec.Kind != kind) continue;
            modes.Add(($"{asset.Name} · {U06AssetKind(asset)} · {U06Cash(license.PerChip)} / {U06Count(1)}", spec => spec with {
                InstructionSet = new(source.Spec.InstructionSet.Id, core ? IndustryInstructionSetMode.LicensedCore : IndustryInstructionSetMode.LicensedImplementation) { CoreId = core ? source.Id : null, Extensions = source.Spec.InstructionSet.Extensions },
                Architecture = core ? source.Spec.Architecture : spec.Architecture with { Risc = source.Spec.Architecture.Risc }
            }));
        }
        var mode = form.Pick("ISA / CPU", modes.Select(m => m.Label));
        var fp = form.Toggle(IsaDriverText("浮点指令", "Floating point", "الفاصلة العائمة"), false);
        var vector = form.Toggle(IsaDriverText("向量指令（复杂度 ≥ 2）", "Vector (complexity ≥ 2)", "المتجهات (التعقيد ≥ 2)"), false);
        var crypto = form.Toggle(IsaDriverText("加密指令（复杂度 ≥ 3）", "Crypto (complexity ≥ 3)", "التشفير (التعقيد ≥ 3)"), false);
        var policy = U06Policy(form,draft,new(IndustryChipManufacturing.OwnThenFoundry,true,draft.Bid));
        var wafers = form.Number(U06Text("wafers"),0,0,int.MaxValue);
        IndustryChipSpec BaseSpec(string id) => modes[mode.Selected].Apply(MakeHardwareChipProposal(id,name.Text,draft,kind,(int)wafers.Value,policy()));
        void LoadExtensions()
        {
            var spec = BaseSpec("u06-preview");
            bool locked = spec.InstructionSet.Mode == IndustryInstructionSetMode.LicensedCore;
            void Load(CheckButton field, IsaExtension flag, int minimum)
            {
                bool supported = spec.Architecture.Complexity >= minimum;
                field.Disabled = locked || !supported;
                field.SetPressedNoSignal((locked || supported) && (spec.InstructionSet.Extensions & flag) != 0);
            }
            Load(fp, IsaExtension.FloatingPoint, 0);
            Load(vector, IsaExtension.Vector, 2);
            Load(crypto, IsaExtension.Crypto, 3);
        }
        LoadExtensions();
        mode.ItemSelected += _ => { LoadExtensions(); form.Update(); };
        IndustryChipSpec Spec(string id)
        {
            var spec = BaseSpec(id);
            if (spec.InstructionSet.Mode == IndustryInstructionSetMode.LicensedCore) return spec;
            var flags = (fp.ButtonPressed ? IsaExtension.FloatingPoint : IsaExtension.None) |
                (vector.ButtonPressed ? IsaExtension.Vector : IsaExtension.None) |
                (crypto.ButtonPressed ? IsaExtension.Crypto : IsaExtension.None);
            return spec with { InstructionSet = spec.InstructionSet with { Extensions = flags } };
        }
        name.TextChanged += _ => form.Update();
        form.Offer(Loc.Tr("development.post.start"), () => {
            var q = PreviewHardwareChipProject(Spec("u06-preview"));
            return ($"{U06Text("work")} {q.DesignPersonYears:N1} · {U06Text("mask")} {U06Cash(q.MaskCost)}\n{U06Count(q.FirstBatchUnits)} · {U06Cash(q.FirstBatchCost)} · {U06Months(q.FirstBatchLead)} · {HardwareText("process")} ≤ {q.MaximumProcess}",
                string.IsNullOrWhiteSpace(name.Text) ? HardwareText("locked.name") : q.Reason);
        }, () => StartHardwareChip(Spec(IndustryReplay.Id("hardware-chip").ToString("N"))) != null, refresh);
    }

    private static string U06AssetKind(F15ChipIp asset) => asset.Kind == F15ChipIpKind.InstructionSet ? "ISA" : "CPU · " + Loc.Tr("campus.window.module.core");
    private void U06IpMarket(Container panel, Action refresh)
    {
        var assets = AvailableChipIp().ToArray();
        if (assets.Length == 0) return;
        var form = new U06Form(panel, U06Text("license"));
        string Party(F15ChipIp asset) => asset.SellerId == PlayerTechCompany ? Founder.CompanyName : HardwareCompanyStudio(asset.SellerId)?.Name ?? asset.SellerId;
        var choice = form.Pick(U06Text("license"),assets.Select(a => $"{a.Name} · {U06AssetKind(a)} · {Party(a)}"));
        var details = WorkspaceUi.Stack(); form.Box.AddChild(details);
        void Select() {
            WorkspaceUi.Clear(details);
            var asset = assets[choice.Selected];
            var offer = new U06Form(details,asset.Name + " · " + U06AssetKind(asset));
            if (asset.SellerId == PlayerTechCompany) {
                bool listed = PlayerChipIpListed(asset);
                var listing = offer.Toggle(U06Text("external"),listed);
                offer.Offer(Loc.Tr("set.apply"), () => (Party(asset), listing.ButtonPressed == listed || _gameOver || ModDecisionReadOnly || _closingMonth || KernelPhase.HasValue ? Loc.Tr("industry.gov.unavailable") : null),
                    () => SetPlayerChipIpListing(asset,listing.ButtonPressed), refresh); return;
            }
            var existing = HardwareDevelopment.ChipLicense(PlayerTechCompany,asset.Id,asset.Kind,GameMonth);
            if (existing != null) { offer.Box.AddChild(WorkspaceUi.Text($"{EngineeringDate(existing.Month)} · {U06Cash(existing.Upfront)} + {U06Cash(existing.PerChip)} / {U06Count(1)}")); return; }
            var upfront = offer.Toggle(U06Text("upfront"),false);
            F15IpPreview Quote() => PreviewChipIpLicense(asset.SellerId,PlayerTechCompany,asset.Id,asset.Kind,upfront.ButtonPressed);
            offer.Offer(Loc.Tr("ui.buy"), () => { var q = Quote(); return (q.Contract is {} c ? $"{Party(asset)} → {Founder.CompanyName} · {U06Cash(c.Upfront)} + {U06Cash(c.PerChip)} / {U06Count(1)}" : "", q.Error); },
                () => TryTradePlayerChipIp(Quote().Contract,upfront.ButtonPressed),refresh);
        }
        choice.ItemSelected += _ => Select(); Select();
    }

    private void U06Tapeout(Container panel, IndustryChipProject chip, Action refresh)
    {
        var form = new U06Form(panel, chip.Spec.Name + " · " + U06Text("mask"));
        var benches = _workSites.Keys.Order().ToArray(); var best = DefaultChipBench();
        var location = form.Pick(U06Text("validation"), benches.Select(id => $"#{id} · {AvailableChipBenchRounds(id,CampusStaffAt(id))} ×").Prepend(Loc.Tr("dev.team_outsource")),best.Rounds == 0 ? 0 : Array.IndexOf(benches,best.Campus)+1);
        var rounds = form.Number(U06Text("rounds"),best.Rounds,0,F15ChipRules.Balance.MaxUsefulValidationRounds);
        var staff = form.Number(Loc.Tr("ui.employee_count"),best.Staff == 0 ? 0 : (double)best.Staff,0,Math.Max(1,benches.Select(CampusStaffAt).DefaultIfEmpty(0).Max()));
        void StaffVisibility() => staff.GetParent<Control>().Visible = location.Selected > 0;
        location.ItemSelected += _ => StaffVisibility(); StaffVisibility();
        int? Site() => location.Selected == 0 ? null : benches[location.Selected-1];
        decimal Staff() => Site().HasValue ? (decimal)staff.Value : 0;
        form.Offer(Loc.Tr("ui.confirm"), () => {
            var q = PreviewPlayerChipTapeout(chip,Site(),(int)rounds.Value,Staff());
            return (Loc.TrF("industry.hw.mask_risk",q.Eda,q.Formal,q.Failure) + $" ({q.UnvalidatedFailure:P1} → {q.Failure:P1})\n{U06Text("mask")} {U06Cash(q.MaskCost)} · {U06Text("validation")} {U06Cash(q.ValidationCost)} · {U06Months(q.ValidationMonths)} + {U06Months(q.MaskMonths)} · {EngineeringDate(GameMonth+q.ValidationMonths+q.MaskMonths)}",q.Error);
        }, () => TryRunPlayerChipTapeout(chip,Site(),(int)rounds.Value,Staff()),refresh);
        foreach (var offer in ChipEdaOffers()) form.Offer("EDA · " + Loc.Tr("ui.buy"), () => ($"{offer.Seller} · {U06Cash(offer.Price)}",F15ChipRules.Reason(PreviewChipEdaPurchase(offer))), () => BuyChipEda(offer), refresh);
    }

    private void U06ChipSales(Container panel, IndustryChipProject chip, Action refresh)
    {
        var form = new U06Form(panel,chip.Spec.Name);
        var policy = U06Policy(form,(chip.Stock ?? NewChipStock(chip.Spec)).Blueprint,chip.OperatingPolicy);
        form.Offer(Loc.Tr("set.apply"), () => { var q = PreviewChipProductionPolicy(chip.Id,policy());
            return ($"{U06Text("wafers")} {q.FirstBatchWafersRemaining:N2} · {Loc.Tr("ui.capacity")} {q.ReservedUnits:N0} / {q.SpotUnits:N0}",q.Reason); }, () => TrySetChipProductionPolicy(chip.Id,policy()),refresh);
        var terms = ReadChipSupplyTerms(chip);
        var spot = form.Number(U06Text("wholesale"),terms.WholesaleUnitPrice,.01,1e12,.01);
        var locked = form.Number(U06Text("contract") + " · " + Loc.Tr("ui.price"),terms.ContractUnitPrice,.01,1e12,.01);
        var minimum = form.Number(U06Text("minimum"),terms.MinimumUnits,1,int.MaxValue);
        IndustryChipSupplyTerms Terms() => new(spot.Value,locked.Value,(int)minimum.Value);
        form.Offer(Loc.Tr("set.apply"), () => { var q = PreviewChipSupplyTerms(chip.Id,Terms()); return (U06Text("cost") + " " + U06Cash(q.ManufacturingUnitCost), q.Reason); }, () => TrySetChipSupplyTerms(chip.Id,Terms()),refresh);
        foreach (var s in HardwareDevelopment.ChipSales.Where(s => s.ChipId == chip.Id).OrderByDescending(s => s.Month))
            form.Box.AddChild(WorkspaceUi.Text($"{EngineeringDate(s.Month)} · {s.BuyerId} · {U06Count(s.Units)} × {U06Cash(s.UnitPrice)} · {Loc.Tr("news.revenue")} {U06Cash(s.Revenue)} · {U06Text("cost")} {U06Cash(s.ManufacturingCost)} · Δ {U06Cash(s.GrossMargin)}"));
    }
}
