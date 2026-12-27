using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private string B08AssemblyOwner(IndustryHardwareProduct model) => MarketRivals.Firms
        .Where(firm => firm.Manufacturing?.Models.Contains(model) == true)
        .Select(firm => RivalTechCompany(firm.Name)).FirstOrDefault() ?? PlayerTechCompany;

    private double B08OwnedWafersAvailable(string owner, int process)
    {
        double capacity = F15ChipRules.WaferCapacity(ChipFabTier(owner), process);
        double used = HardwareDevelopment.ChipFabUseMonth == GameMonth
            ? HardwareDevelopment.ChipFabWafersUsed.GetValueOrDefault(owner) : 0;
        return Math.Min(Math.Max(0, capacity - used), SiliconOwnedAvailable(owner, capacity, GameMonth));
    }

    private int B08LimitOwnedSilicon(string owner, IndustryHardwareBlueprint board, int requested, HardwareEngineeringWafer wafer) =>
        board.ChipId != null || !board.Asic ? requested : Math.Min(requested,
            B08WholeUnits(B08OwnedWafersAvailable(owner, board.Process), wafer.GoodPerWafer));

    private static int B08WholeUnits(double wafers, double goodPerWafer) => (int)Math.Clamp(
        Math.Floor(wafers * goodPerWafer + 1e-9), 0, int.MaxValue);

    private void B08DebitOwnedWafers(string owner, double starts)
    {
        var state = HardwareDevelopment;
        if (state.ChipFabUseMonth != GameMonth) {
            state.ChipFabWafersUsed.Clear();
            state.ChipFabUseMonth = GameMonth;
        }
        state.ChipFabWafersUsed[owner] = state.ChipFabWafersUsed.GetValueOrDefault(owner) + starts;
        SiliconRecordOwned(owner, starts);
    }
}
