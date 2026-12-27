using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private sealed record F16TeardownRules(int StaffPerLab);
    private static readonly System.Lazy<F16TeardownRules> F16Teardown = new(() => JsonSerializer.Deserialize<F16TeardownRules>(
        Godot.FileAccess.GetFileAsString("res://scripts/world_tech/fix_f16_teardown.json"), new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    internal int FreeReverseEngineeringSlots(string buyer)
    {
        int staff = buyer == PlayerTechCompany ? _empMgr.Employees.Count + Empire.Divisions.Sum(d => d.Staff) :
            OpenSourceStudio(buyer)?.EmployeeCount ?? 0;
        int active = Industry.TeardownOrders.Count(o => o.CompanyId == buyer && !o.CompletedMonth.HasValue) +
            Industry.RestorationOrders.Count(o => o.CompanyId == buyer && !o.CompletedMonth.HasValue);
        return ReverseEngineeringSlots(staff, active);
    }

    private static int ReverseEngineeringSlots(int staff, int active) =>
        FixF16Rules.FreeLabSlots(staff, F16Teardown.Value.StaffPerLab, active);

#if DEBUG
    private IEnumerable<WorldTechTeardownOrder> QuoteHardwareTeardowns(string buyer)
    {
        foreach (var product in Hardware.Products)
            if (TryPlayerTeardownSample(Industry, product, GameMonth, out _, out var board))
                foreach (var tech in RivalProductTechnologies(board))
                    if (QuoteTeardown(buyer, PlayerTechCompany, product.Id, tech, "hardware") is {} quote) yield return quote;
        foreach (var firm in MarketRivals.Firms) {
            string seller = RivalTechCompany(firm.Name);
            if (seller == buyer) continue;
            foreach (int model in firm.ShippedModels.Keys)
                if (HasRivalSample(firm, model, GameMonth, out _, out var board))
                    foreach (var tech in RivalProductTechnologies(board))
                        if (QuoteTeardown(buyer, seller, model, tech, "hardware") is {} quote) yield return quote;
        }
    }
#endif
}
