using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string HardwarePreloadText(string zh, string en, string ar) => Loc.IsRTL ? ar : Loc.UiText(zh, en);

    private IndustryHardwarePreload AvailableHardwarePreload(IndustryHardwareProduct model, OsProduct system, OsVersion version, out double fee)
    {
        fee = 0;
        string targetId = RivalHardwareId(model);
        var market = new PressureMarketKey(HomeRegion, MarketForm(model.Blueprint.Form).ToString(), "system");
        foreach (var channel in OsBuyerChannels(MarketBuyer.Manufacturer)) {
            if (!CanDistributeOs(system.Id, version.Major, targetId, PlayerTechCompany, channel, market, model.Blueprint)) continue;
            if (channel == OsDistributionChannel.Oem && system.CompanyId != PlayerTechCompany) {
                var quote = PreviewOsOemAgreement(system.Id, version.Major, targetId, PlayerTechCompany, market, model.Blueprint);
                if (!quote.Available) continue;
                fee = quote.Fee;
            } else {
                if (F24OsUnitFee(system, version.Major, targetId, PlayerTechCompany, channel, market, GameMonth) is not double unitFee) continue;
                fee = unitFee;
            }
            return new(system.Id, version.Major, targetId, channel);
        }
        return null;
    }

    private bool CanClearHardwarePreload(IndustryHardwareProduct model) => model.Blueprint.Preload == null ||
        HardwareFallbackSystem(model, PlayerTechCompany) is { } fallback && fallback.System != null;

    public FixF12OsActionQuote PreviewHardwarePreload(int productId, string systemId, int majorVersion)
    {
        if (!CanStartPlayerProductResearch || Hardware.Products.Find(p => p.Id == productId) is not { Retired: false, Runout: false } model)
            return new("fix.f12.unavailable");
        if (systemId == null) return new(CanClearHardwarePreload(model) ? null : "fix.f12.unavailable");
        var product = OsProjects.FindProduct(systemId);
        var version = product?.FindVersion(majorVersion);
        return version != null && AvailableHardwarePreload(model, product, version, out double fee) != null
            ? new(null, fee) : new("fix.f12.unavailable");
    }

    public bool TrySetHardwarePreload(int productId, string systemId, int majorVersion)
    {
        if (!CanStartPlayerProductResearch || Hardware.Products.Find(p => p.Id == productId) is not { Retired: false, Runout: false } model)
            return false;
        if (systemId == null && !CanClearHardwarePreload(model)) return false;
        IndustryHardwarePreload preload = null;
        if (systemId != null) {
            var system = OsProjects.FindProduct(systemId);
            var version = system?.FindVersion(majorVersion);
            if (version == null || (preload = AvailableHardwarePreload(model, system, version, out _)) == null) return false;
            var market = new PressureMarketKey(HomeRegion, MarketForm(model.Blueprint.Form).ToString(), "system");
            if (preload.Channel == OsDistributionChannel.Oem && system.CompanyId != PlayerTechCompany) {
                if (!SignOsOemAgreement(systemId, majorVersion, preload.HardwareTargetId, PlayerTechCompany, market, model.Blueprint)) return false;
                foreach (string region in IndustryDistributionState.Regions.Where(region => region != HomeRegion))
                    SignOsOemAgreement(systemId, majorVersion, preload.HardwareTargetId, PlayerTechCompany,
                        new(region, market.DeviceForm, market.ProductClass), model.Blueprint);
            }
        }
        model.Blueprint = model.Blueprint with { Preload = preload };
        return true;
    }

    private void DrawHardwarePreload(VBoxContainer parent, IndustryHardwareProduct model)
    {
        if (model.Runout) return;
        var title = HardwarePreloadText("系统预装", "OS preload", "التثبيت المسبق لنظام التشغيل");
        var card = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(card, title);
        var current = model.Blueprint.Preload;
        string currentName = current == null ? null : OsProjects.FindProduct(current.SystemId)?.Name ?? current.SystemId;
        card.AddChild(WorkspaceUi.Text(current == null
            ? HardwarePreloadText("未配置新版系统预装", "No OS preload selected", "لم يُحدَّد نظام تشغيل للتثبيت المسبق")
            : Loc.TrF("ui.preload_selected", currentName, current.MajorVersion)));
        var options = (from system in OsProjects.Products
                       from version in system.Versions
                       let preload = AvailableHardwarePreload(model, system, version, out _)
                       where preload != null
                       orderby system.Name, system.Id, version.Major descending
                       select (preload, Title: $"{system.Name} · {version.Number}")).ToArray();
        var actions = WorkspaceUi.Actions();
        card.AddChild(actions);
        if (options.Length > 0) {
            var picker = new OptionButton { AccessibilityName = title };
            foreach (var option in options) picker.AddItem(option.Title);
            int selected = Array.FindIndex(options, option => option.preload == current);
            picker.Select(Math.Max(0, selected));
            actions.AddChild(picker);
            actions.AddChild(WorkspaceUi.ActionButton(
                HardwarePreloadText("用于后续出货", "Apply to future shipments", "تطبيق على الشحنات القادمة"), () => {
                    if (picker.Selected < 0 || picker.Selected >= options.Length) return;
                    var choice = options[picker.Selected].preload;
                    TrySetHardwarePreload(model.Id, choice.SystemId, choice.MajorVersion);
                    ShowIndustryDesk("hardware");
                }));
        } else {
            card.AddChild(WorkspaceUi.Text(HardwarePreloadText("暂无支持该型号且允许预装的已发布系统版本。",
                "No released OS version supports this model and permits preinstallation.",
                "لا يوجد إصدار منشور يدعم هذا الطراز ويسمح بتثبيته مسبقًا.")));
        }
        if (current != null && CanClearHardwarePreload(model)) actions.AddChild(WorkspaceUi.ActionButton(
            HardwarePreloadText("清除预装设置", "Clear preload selection", "مسح اختيار التثبيت المسبق"), () => {
                if (TrySetHardwarePreload(model.Id, null, 0)) ShowIndustryDesk("hardware");
            }));
    }
}
