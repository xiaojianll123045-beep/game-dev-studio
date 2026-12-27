#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

public partial class GameManager
{
    internal string[] ProbeFabEntryCoverage(int months)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < months && !seen.Contains("save-retired-buyer"); i++)
        {
            FabEntryProbe.Require(StepIndustryMonth(), "formal month did not advance");
            var line = HardwareDevelopment.EcoFoundries.FirstOrDefault();
            var buyer = Population.Active.FirstOrDefault(company => company.Id > 0 && company.Id != line?.Owner);
            if (line == null || buyer == null) continue;
            var coverage = new EcoFoundryDemandCoverage(buyer.Id, "model/1", 1) { Design = new string('A', 64) };
            CheckFabCoverageSaveCases(line with { Coverage = coverage }, seen);
        }
        return new[] { "save-valid-coverage", "save-malformed-key", "save-invalid-design", "save-invalid-id", "save-retired-buyer" }
            .Where(label => !seen.Contains(label)).ToArray();
    }

    private void CheckFabCoverageSaveCases(EcoFoundryLine valid, HashSet<string> seen)
    {
        var require = FabEntryProbe.Require;
        if (seen.Contains("save-retired-buyer")) return;
        var snapshot = JsonNode.Parse(BuildSaveJson());
        var lines = snapshot["industryCampaign"]["Hardware"]["Development"]["EcoFoundries"].AsArray();
        ValidateFixture(null, rejected: false, "unmodified committed save");
        ValidateFixture(valid, rejected: false, "legitimate active buyer coverage");
        seen.Add("save-valid-coverage");
        ValidateFixture(valid with { Coverage = null }, rejected: false, "missing legacy coverage");
        ValidateFixture(valid with { Coverage = valid.Coverage with { Order = "model/NaN" } }, rejected: true, "invalid model key");
        seen.Add("save-malformed-key");
        ValidateFixture(valid with { Coverage = valid.Coverage with { Design = null } }, rejected: true, "missing design on attributed line");
        ValidateFixture(valid with { Coverage = valid.Coverage with { Design = valid.Coverage.Design[..63] } }, rejected: true, "short design fingerprint");
        ValidateFixture(valid with { Coverage = valid.Coverage with { Design = "a" + valid.Coverage.Design[1..] } }, rejected: true, "lowercase design fingerprint");
        ValidateFixture(valid with { Coverage = valid.Coverage with { Design = "G" + valid.Coverage.Design[1..] } }, rejected: true, "non-hex design fingerprint");
        seen.Add("save-invalid-design");
        ValidateFixture(valid with { Coverage = valid.Coverage with { Buyer = int.MaxValue } }, rejected: true, "unregistered positive permanent ID");
        ValidateFixture(valid with { Coverage = valid.Coverage with { Buyer = 0 } }, rejected: true, "player ID cannot identify an independent buyer");
        ValidateFixture(valid with { Owner = int.MaxValue }, rejected: true, "unregistered positive permanent owner ID");
        seen.Add("save-invalid-id");
        int retired = Population.Archive.Where(row => row.Id > 0 && row.Id <= Industry.CompanyRegister.Companies.Count &&
            PopulationById(row.Id) == null).Select(row => row.Id).OrderBy(id => id).FirstOrDefault();
        if (retired == 0) return;
        ValidateFixture(valid with { Coverage = valid.Coverage with { Buyer = retired } }, rejected: false, "registered historical buyer with no active company");
        seen.Add("save-retired-buyer");
        Godot.GD.Print($"FAB ENTRY COVERAGE save-validation month={GameMonth} archivedBuyer={retired} order={valid.Coverage.Order}");

        void ValidateFixture(EcoFoundryLine line, bool rejected, string label)
        {
            int index = lines.Count;
            if (line != null) lines.Add(JsonSerializer.SerializeToNode(line));
            try
            {
                try
                {
                    using var saved = JsonDocument.Parse(snapshot.ToJsonString());
                    var loaded = ReadIndustryCampaign(saved.RootElement, GameMonth, true, CampaignStartYear);
                    if (line != null) require(loaded.Hardware.Development.EcoFoundries[index] == line, $"preflight changed {label}");
                }
                catch (JsonException error) when (rejected && error.Message.Contains("foundry line coverage", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                require(!rejected, $"save validation accepted {label}");
            }
            finally { if (line != null) lines.RemoveAt(index); }
        }
    }
}
#endif
