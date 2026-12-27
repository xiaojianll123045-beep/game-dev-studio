using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void ApplyAnnualFoundingOwnership(WorldAnnualFirm[] firms)
    {
        var subsidiaries = firms.Where(firm => firm.FoundingSource == "subsidiary").ToArray();
        if (subsidiaries.Length == 0) return;

        var registry = Industry.CompanyRegister;
        var rivalFirms = MarketRivals.Firms.ToDictionary(firm => firm.Name, StringComparer.Ordinal);
        var archivedParents = new Dictionary<int, int>();
        foreach (var firm in subsidiaries)
        {
            if (string.IsNullOrWhiteSpace(firm.FoundingParentId)) continue;
            int id = registry.Find(firm.Id);
            int parentId = registry.Find(firm.FoundingParentId);
            if (parentId <= 0 || parentId == id) continue;
            if (!firm.Active)
            {
                archivedParents.Add(id, parentId);
                continue;
            }

            if (PopulationById(id) is not { } child || PopulationById(parentId) is not { } parent ||
                PopulationOperatingStudio(child.Name) is not { } childStudio ||
                PopulationOperatingStudio(parent.Name) is not { } parentStudio) continue;

            // The parent already paid for the subsidiary in annual history. Open the private share register at par units.
            const int whollyOwnedShares = 100;
            child.ParentId = parentId;
            childStudio.SharesOutstanding = whollyOwnedShares;
            childStudio.Shareholders.Add(parent.Name, whollyOwnedShares);
            parentStudio.Portfolio.Add(child.Name, whollyOwnedShares);
            if (rivalFirms.TryGetValue(child.Name, out var rivalFirm)) rivalFirm.Parent = parent.Name;
        }

        if (archivedParents.Count == 0) return;
        var archive = Population.Archive;
        for (int i = 0; i < archive.Count; i++)
            if (archivedParents.TryGetValue(archive[i].Id, out int parentId))
                archive[i] = archive[i] with { ParentId = parentId };
    }
}
