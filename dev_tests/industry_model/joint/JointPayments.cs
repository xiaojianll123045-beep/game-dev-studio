#if DEBUG
using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using ResearchPortfolio;

public partial class GameManager
{
    internal static WorldTechSave ReadPaymentLedger(JsonElement root)
    {
        var clock = SavedStudioClock.Read(root);
        var industry = ReadIndustryCampaign(root, clock.Month, clock.Calendar.IsIndustry);
        industry.LoadedSimulation = ReadReplaySnapshot(root);
        return ReadWorldTechnology(root, industry, clock).ToSave();
    }

    internal bool StartPaymentStudy(string tech)
    {
        string domain = WorldTechCatalog.BuiltIn.Find(tech).Domain;
        if (Empire.Find(EmpireKind.Software) == null && !Empire.Found(EmpireContext(), EmpireKind.Software)) return false;
        var team = _teamMgr.CreateTeam("Payment systems", [_empMgr.Employees.Single(e => e.IsFounder)]);
        SetResearchTargets(domain, tech, ImmutableSortedSet.Create<string>(StringComparer.Ordinal), GameMonth, IndustryTech);
        var policy = new ResearchPolicy(0, GameMonth + 1, BudgetMode.Fixed, 10000, Ratio.Zero,
            [..ReadCurrentPortfolio().Policy.Domains.Select(d => d with { Share = d.DomainId == domain ? Ratio.One : Ratio.Zero })],
            [new LeadAssignment(PortfolioTeam(team), domain, new Ratio(3, 4))]);
        return NextPortfolioSoftware(domain) == tech && TrySetResearchPortfolio(policy, GameMonth);
    }

    internal double PaymentWorkLeft(string tech) => PortfolioSoftwareRemaining(tech);
}

public partial class JointCareer
{
    private async Task ProbePayments()
    {
        const string id = "commerce.digital_payments", medium = "media.Digital";
        var media = WorldTechCatalog.BuiltIn.Find(medium);
        Check(media is { HistoricalYear: 2008, HistoricalMonth: 1, Domain: "memory_and_storage" } &&
            media.Source.Contains("blog.playstation.com/2008/01/10/"), "digital game store source missing");
        var definition = WorldTechCatalog.BuiltIn.Find(id);
        Check(definition is { HistoricalYear: 2003, HistoricalMonth: 4 } && definition.Source.Contains("apple.com/"), "payment source missing");
        await Open("payments-opening", careerYear: 2020);
        var opening = game.WorldTechnology.FirstEvidence(id);
        var digital = game.WorldTechnology.FirstEvidence(medium);
        Log("digital.opening", new { digital });
        Check(digital is { Kind: WorldTechEvidenceKind.Snapshot, Month: 0, CompanyId: null } &&
            digital.Source == media.Source && digital.EvidenceId == "world_start/2020/" + medium, "invalid digital distribution stock");
        var regions = game.InternetRegionInputs(game.GameMonth - 1);
        Log("payments.opening", new { opening, regions = regions.Select(r => new { r.RegionId, r.ContentPaymentShare }).ToArray() });
        Check(opening is { Kind: WorldTechEvidenceKind.Snapshot, Month: 0, CompanyId: null } &&
            opening.Source == definition.Source && opening.EvidenceId == "world_start/2020/" + id &&
            regions.Any(r => r.ContentPaymentShare > 0) && regions.All(r => r.ContentPaymentShare is >= 0 and < 1), "invalid 2020 payment stock or reach");
        string slot = Checkpoint("payments-opening");
        // Omit data only in isolated copies of the real checkpoint. Both reads run production migration.
        using (var doc = SaveFileIO.Read(slot))
        foreach (bool noLedger in new[] { false, true }) {
            var copy = JsonNode.Parse(doc.RootElement.GetRawText()).AsObject();
            if (noLedger) {
                Check(copy.Remove("worldTech"), "missing source ledger");
                // A modern replay with neither the ledger nor per-firm holdings must still fail validation.
                bool rejected = false;
                try { GameManager.ReadPaymentLedger(JsonSerializer.SerializeToElement(copy)); }
                catch (JsonException ex) when (ex.Message == "Invalid replay simulation snapshot") { rejected = true; }
                Check(rejected, "damaged replay without firm technology accepted");
                Log("payments.invalid-replay", new { rejected });

                // Reconstruct the old per-firm representation from the live checkpoint's holdings.
                var firms = copy["replaySimulation"]["Market"]["Firms"].AsArray();
                var competitors = copy["competitors"].AsArray();
                Check(firms.Count > 0 && firms.Count == competitors.Count, "invalid competitor roster");
                int holdings = 0;
                for (int i = 0; i < firms.Count; i++) {
                    var owner = GameManager.RivalTechCompany(competitors[i]["name"].GetValue<string>());
                    var known = game.WorldTechnology.UsableTechIds(owner).ToDictionary(tech => tech, _ => true);
                    Check(!known.ContainsKey(id) && !known.ContainsKey(medium), "opening firm already holds digital commerce technology");
                    firms[i]["Technology"] = JsonSerializer.SerializeToNode(known);
                    holdings += known.Count;
                }
                Log("payments.legacy-replay", new { firms = firms.Count, holdings });
            } else {
                var rows = copy["worldTech"]["evidence"].AsArray();
                rows.Remove(rows.Single(row => row["techId"].GetValue<string>() == id));
                rows.Remove(rows.Single(row => row["techId"].GetValue<string>() == medium));
            }
            var first = GameManager.ReadPaymentLedger(JsonSerializer.SerializeToElement(copy));
            copy["worldTech"] = JsonSerializer.SerializeToNode(first);
            var again = GameManager.ReadPaymentLedger(JsonSerializer.SerializeToElement(copy));
            Check(first.Evidence.Single(e => e.TechId == id) == opening && again.Evidence.Single(e => e.TechId == id) == opening,
                "payment migration missing, duplicated or changed provenance");
            Check(first.Evidence.Single(e => e.TechId == medium) == digital && again.Evidence.Single(e => e.TechId == medium) == digital,
                "digital distribution migration missing, duplicated or changed provenance");
            Log("payments.migration", new { noLedger, opening, digital });
        }
        await Open("payments-stock-reload", slot);
        Check(game.WorldTechnology.FirstEvidence(id) == opening && game.WorldTechnology.FirstEvidence(medium) == digital, "stock changed on load");

        const int start = 2000;
        await Open("payments-early", careerYear: start);
        int boundary = (definition.HistoricalYear.Value - start) * 12 + definition.HistoricalMonth.Value;
        while (game.GameMonth < boundary) {
            Check(game.WorldTechnology.FirstEvidence(id) == null, "payment technology appeared without research");
            await Step(game.GameMonth + 1);
        }
        Check(!game.WorldTechnology.IsAvailable(id), "calendar unlocked payments");
        string early = Checkpoint("payments-crossed");
        await Open("payments-crossed-reload", early, boundary);
        Check(game.WorldTechnology.FirstEvidence(id) == null && game.InternetRegionInputs(boundary - 1).All(r => r.ContentPaymentShare == 0),
            "early save gained payment rails from the current date");
        Log("payments.crossed", new { start, boundary });
        Check(game.StartPaymentStudy(id), "official software division or security research plan rejected");
        double cost = game.PaymentWorkLeft(id);
        for (int i = 0; i < 96 && !game.WorldTechnology.IsAvailable(id); i++) {
            await Step(game.GameMonth + 1);
            Log("payments.study", new { cost, remaining = game.PaymentWorkLeft(id) });
        }
        int completed = game.GameMonth;
        var actual = game.WorldTechnology.FirstEvidence(id);
        Check(cost > 0 && game.PaymentWorkLeft(id) == 0 && actual is { Kind: WorldTechEvidenceKind.Actual, Source: "player_research" } &&
            actual.Month == completed && actual.CompanyId == GameManager.PlayerTechCompany && actual.EvidenceId == "player/research/" + id &&
            game.InternetRegionInputs(completed - 2).All(r => r.ContentPaymentShare == 0) &&
            game.InternetRegionInputs(completed - 1).Any(r => r.ContentPaymentShare > 0), "missing funded research or retroactive payment reach");
        string researched = Checkpoint("payments-researched");
        await Open("payments-research-reload", researched, completed);
        Check(game.WorldTechnology.FirstEvidence(id) == actual, "research receipt changed on reload");
        Log("payments.researched", new { actual, cost, completed });

        bool before = HistoricalOpening.Contains(2007, media.HistoricalYear, media.HistoricalMonth);
        bool january = HistoricalOpening.Contains(2008, media.HistoricalYear, media.HistoricalMonth);
        Check(!before && january, "wrong January cutoff for digital distribution");
        Log("digital.cutoff", new { before, january });
        // Start independently so the previous payment plan cannot fund unrelated research.
        await Open("digital-early", careerYear: start);
        int crossed = (media.HistoricalYear.Value - start) * 12 + media.HistoricalMonth.Value;
        while (game.GameMonth < crossed) {
            Check(!game.WorldTechnology.IsAvailable(medium), "unexpected digital medium before research");
            await Step(game.GameMonth + 1);
        }
        Check(!game.WorldTechnology.IsAvailable(medium), "calendar unlocked digital distribution");
        string crossing = Checkpoint("digital-crossed");
        await Open("digital-crossed-reload", crossing, crossed);
        Check(game.WorldTechnology.FirstEvidence(medium) == null, "reload retroactively unlocked digital distribution");
        Log("digital.crossed", new { start, crossed });
        Check(game.StartPaymentStudy(medium), "digital medium research plan rejected");
        double mediaCost = game.PaymentWorkLeft(medium);
        for (int i = 0; i < 96 && !game.WorldTechnology.IsAvailable(medium); i++) {
            await Step(game.GameMonth + 1);
            Log("digital.study", new { mediaCost, remaining = game.PaymentWorkLeft(medium) });
        }
        int delivery = game.GameMonth;
        var receipt = game.WorldTechnology.FirstEvidence(medium);
        Check(mediaCost > 0 && game.PaymentWorkLeft(medium) == 0 && receipt is { Kind: WorldTechEvidenceKind.Actual, Source: "player_research" } &&
            receipt.Month == delivery && receipt.CompanyId == GameManager.PlayerTechCompany && receipt.EvidenceId == "player/research/" + medium,
            "missing funded digital medium research");
        string delivered = Checkpoint("digital-researched");
        await Open("digital-research-reload", delivered, delivery);
        Check(game.WorldTechnology.FirstEvidence(medium) == receipt, "digital research provenance lost on reload");
        Log("digital.researched", new { receipt, mediaCost, delivery });
    }
}
#endif
