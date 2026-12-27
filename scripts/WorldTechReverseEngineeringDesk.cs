using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private void DrawTeardownHistory(Container box)
    {
        var open = WorkspaceUi.ActionButton(ReverseDeskText("title"), ShowReverseEngineeringDesk);
        open.Name = "OpenReverseEngineeringDesk";
        box.AddChild(open);
    }
    internal WorldTechTeardownOrder[] RivalTeardownSamples(IndustryRivalFirm firm)
    {
        if (!HasIndustryCampaign || !IndependentRival(firm)) return [];
        return (from quarter in firm.ShippedModels.Keys.OrderDescending()
                where HasRivalSample(firm, quarter, GameMonth, out _, out _)
                from tech in RivalProductTechnologies(firm.ModelBlueprints[quarter])
                let order = QuoteRivalTeardown(firm, quarter, tech)
                where order != null
                select order).ToArray();
    }

    internal WorldTechTeardownOrder[] ListRivalTeardownSamples() => !HasIndustryCampaign ? [] : MarketRivals.Firms
        .OrderBy(f => RivalTechCompany(f.Name), StringComparer.Ordinal).SelectMany(RivalTeardownSamples).ToArray();

    private void DrawRivalTeardownOrders(Container box, IndustryRivalFirm firm)
    {
        var samples = RivalTeardownSamples(firm);
        if (samples.Length == 0) return;
        DrawSampleQuotes(box, samples, _ => firm.Name, () => ShowIndustryDesk("rivals"));
    }
}

public partial class ModConsole
{
    private static void RunRivalTeardown(string[] args)
    {
        if (args.Length == 1) {
            var samples = _gm.ListRivalTeardownSamples();
            SetData(samples);
            foreach (var sample in samples)
                Print($"{sample.SourceCompanyId}  {sample.ModelQuarter}  {sample.TechId}  ¥{sample.Fee:N0}  {sample.DueMonth - sample.OrderedMonth} mo  {sample.Grade:P0}");
            if (samples.Length == 0) Print(Loc.UiText("暂无可拆解样品。", "No eligible shipped samples."));
            return;
        }
        int quarter = int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture);
        if (!_gm.OrderWorldTechReverseEngineering(args[1], quarter, args[3]))
            throw new CommandFailure("order_refused", Loc.UiText("当前无法支付或样品已不可用。", "Insufficient funds or ineligible sample."));
        Print(Loc.UiText("已支付拆解费并下单。", "Lab fee paid and teardown ordered."));
    }
}
