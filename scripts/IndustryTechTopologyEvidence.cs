using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static string TopologyText(string key, params object[] args)
    {
        return Loc.TrF("industry.topology." + key, args);
    }

    private static Dictionary<string, WorldTechDefinition> TopologyDefinitions()
    {
        var definitions = WorldTechCatalog.BuiltIn.Definitions.ToDictionary(d => d.Id, StringComparer.Ordinal);
        foreach (string id in TechTreeData.AllTech.Keys) {
            if (!definitions.ContainsKey(id) && TechTreeData.ModPrerequisites(id) is { } prerequisites)
                definitions.Add(id, new(id, "mod", prerequisites, null, null, null, null, "tech." + id));
        }
        return definitions;
    }

    private static string TopologyTitle(WorldTechDefinition def)
    {
        if (!string.IsNullOrEmpty(def.LocKey) && Loc.HasKey(def.LocKey)) return Loc.Tr(def.LocKey);
        string id = def.Id;
        if (TechTreeData.AllTech.TryGetValue(id, out var studioTech)) return studioTech.Name;
        if (Loc.HasKey("industry.topology.tech." + id)) return TopologyText("tech." + id);
        if (id.StartsWith("process.", StringComparison.Ordinal) && id.EndsWith("nm", StringComparison.Ordinal) &&
            int.TryParse(id.AsSpan(8, id.Length - 10), out int nm)) return TopologyText("process_node", nm);
        if (id == "tools.game_mod_kit") return Loc.Tr("development.post.modkit");
        var product = EmpireRules.Value.Products.FirstOrDefault(p => p.Id == id);
        return product == null ? id : Loc.UiText(product.Zh, product.En);
    }

    private static string TopologyPrerequisites(WorldTechDefinition def, Dictionary<string, WorldTechDefinition> catalog, WorldTechState state)
    {
        if (def.Prerequisites.Count == 0) return TopologyText(state.IsAvailable(def.Id) ? "root" : "await_research");
        string Condition(string id) {
            string name = catalog.TryGetValue(id, out var prerequisite) ? TopologyTitle(prerequisite) : id;
            return TopologyText(state.IsAvailable(id) ? "met" : "unmet", name);
        }
        string prerequisites = string.Join(Loc.Tr("industry.tech.separator"), def.Prerequisites.Select(Condition));
        return TopologyText("requires", prerequisites) + (!state.IsAvailable(def.Id) ? " · " + TopologyText("await_result") : "");
    }

    private Dictionary<string, string> TopologyCompanyNames(out HashSet<string> current)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal) { [PlayerTechCompany] = StudioShares.PlayerLabel(Founder) };
        current = new(StringComparer.Ordinal) { PlayerTechCompany };
        if (_competitor != null) foreach (var studio in _competitor.Studios) {
            string id = RivalTechCompany(studio.Name);
            names[id] = studio.Name;
            if (studio.IsOperating && !Population.ExchangeMigrated) current.Add(id);
        }
        foreach (var firm in Population.Active.Where(c => c.Id != 0)) {
            string id = RivalTechCompany(firm.Name);
            names[id] = firm.Name; current.Add(id);
        }
        foreach (var closed in Population.Archive) names.TryAdd(RivalTechCompany(closed.Name), closed.Name);
        foreach (var name in Population.LegacyHistory.Keys) names.TryAdd(RivalTechCompany(name), name);
        return names;
    }

    private string TopologyEvidence(WorldTechDefinition def, WorldTechEvidence row, Dictionary<string, string> names, bool showDate = true)
    {
        string NameOf(string id) => id == MemoryInstitute ? TopologyText("computing_lab") : names.GetValueOrDefault(id, id);
        string methodKey = "industry.topology.source." + row.Source;
        string method = Loc.HasKey(methodKey) ? Loc.Tr(methodKey) : row.Source;
        string owner = row.CompanyId == null ? null : NameOf(row.CompanyId);
        string date = showDate && row.Month is int m ? Loc.TrF("industry.date", CalendarYearAt(m), m % 12 + 1) : null;
        bool publication = WorldTechOpenSource.IsPublication(row);
        string text = row.Kind switch {
            WorldTechEvidenceKind.Actual when row.Source == "shipped_product" => TopologyText("shipment", owner, date),
            WorldTechEvidenceKind.Actual when row.Source == "mod" => TopologyText("acquisition", owner, date),
            WorldTechEvidenceKind.Actual => TopologyText("discovery", owner, date),
            WorldTechEvidenceKind.Acquisition when publication => TopologyText("published", owner, date),
            WorldTechEvidenceKind.Acquisition => TopologyText("acquisition", owner, date),
            WorldTechEvidenceKind.PartialProgress => TopologyText("progress", owner),
            WorldTechEvidenceKind.Snapshot => TopologyText("snapshot"),
            WorldTechEvidenceKind.Legacy => TopologyText("legacy"),
            _ => throw new ArgumentOutOfRangeException(nameof(row.Kind))
        };
        if (owner != null && row.Kind is (WorldTechEvidenceKind.Legacy or WorldTechEvidenceKind.Snapshot))
            text += " · " + TopologyText("holder", owner);
        if (date != null && row.Kind == WorldTechEvidenceKind.PartialProgress) text += " · " + date;
        if (row.SourceCompanyId != null)
            text += " · " + TopologyText(row.Kind == WorldTechEvidenceKind.Actual ? "with" : "from", NameOf(row.SourceCompanyId));
        text += " · " + method;
        return text;
    }
}
