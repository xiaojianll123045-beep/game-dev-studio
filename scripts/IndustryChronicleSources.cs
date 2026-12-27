using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public partial class GameManager
{
    private const string ChroniclePlatformShare = "platform-orders";
    private static string ChronicleCompany(string name) => name == RivalPlayer ? PlayerTechCompany : RivalTechCompany(name);
    private static string ChronicleGame(string id) => "game/" + id;
    private static string ChronicleModel(string company, int model) => FormattableString.Invariant($"model/{company}/{model}");

    internal void SeedIndustryChronicle()
    {
        if (!HasIndustryCampaign || GameMonth != 0) return;
        var rows = new ChronicleCollector(this);
        rows.Founding(PlayerTechCompany, Founder?.CompanyName, 0, false);
        foreach (var studio in _competitor.Studios)
            rows.Founding(ChronicleCompany(studio.Name), studio.Name, studio.FoundedMonth, true);
        rows.OpeningWorks();
        Industry.Chronicle.Merge(rows.Entries, 0);
    }

    internal void CloseIndustryChronicle()
    {
        if (!HasIndustryCampaign || GameMonth <= Industry.Chronicle.ObservedMonth) return;
        var collector = new ChronicleCollector(this);
        collector.Companies();
        collector.Products();
        collector.Technologies();
        collector.Shares();
        collector.Effects();
        Industry.Chronicle.Merge(collector.Entries, GameMonth);
        Industry.Chronicle.ObservedMonth = GameMonth;
    }

    private static string ChroniclePlayerTakeover(int offer) => FormattableString.Invariant($"player-control/{offer:D10}");

    internal void RecordIndustryChronicleAcquisition(string buyer, string target, FixF26Settlement playerSettlement = null)
    {
        if (!HasIndustryCampaign || string.IsNullOrEmpty(buyer) || string.IsNullOrEmpty(target) || buyer == target) return;
        var history = Industry.Chronicle;
        long sequence = playerSettlement == null ? checked(history.AcquisitionSequence + 1) : history.AcquisitionSequence;
        string id = playerSettlement == null ? FormattableString.Invariant($"control/{sequence:D19}") : ChroniclePlayerTakeover(playerSettlement.OfferId);
        var collector = new ChronicleCollector(this);
        collector.Acquisition(id, GameMonth, buyer, target, playerSettlement?.Seller);
        history.Merge(collector.Entries, GameMonth);
        history.AcquisitionSequence = sequence;
    }

    internal void RecordIndustryChronicleCompanyChange(CompetitorLegalCompany company, CompetitorPopulationChange change)
    {
        if (!HasIndustryCampaign || change is not (CompetitorPopulationChange.Promoted or CompetitorPopulationChange.Restructured)) return;
        var rows = new ChronicleCollector(this);
        string id = FormattableString.Invariant($"company/{company.Id}/{change}/{GameMonth}");
        rows.Fact(id, GameMonth, GameMonth, IndustryChronicleKind.Leadership, IndustryChronicleSource.CompanyRegister,
            ChronicleCompany(company.Name), change == CompetitorPopulationChange.Promoted ? "promotion" : "restructuring", company.Name);
        Industry.Chronicle.Merge(rows.Entries, GameMonth);
    }

    private sealed class ChronicleCollector(GameManager game)
    {
        private readonly Dictionary<string, IndustryChronicleEntry> rows = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Receipt, int Month), int> publicShipments = new();
        private Dictionary<string, int> firstDisclosure;
        private readonly Dictionary<string, string> names = new(StringComparer.Ordinal) { [PlayerTechCompany] = game.Founder?.CompanyName };
        private int Month => game.GameMonth;
        private IndustryCampaignData State => game.Industry;
        internal IEnumerable<KeyValuePair<string, IndustryChronicleEntry>> Entries => rows;

        internal void Fact(string id, int month, int available, IndustryChronicleKind kind, IndustryChronicleSource source,
            string company, string subject, string name, string related = null, string relatedName = null, string text = null,
            bool playerInvolved = false, string evidence = null)
        {
            if (month < 0 || available < month || available > Month || State.Chronicle.Entries.ContainsKey(id)) return;
            rows.TryAdd(id, new(month, available, kind, source, IndustryChronicleQuality.Confirmed, subject, evidence ?? id,
                company, names.GetValueOrDefault(company ?? ""), name, related, relatedName, text,
                playerInvolved || company == PlayerTechCompany || kind == IndustryChronicleKind.Acquisition && related == PlayerTechCompany));
        }

        internal void Founding(string company, string name, int founded, bool opening)
        {
            names.TryAdd(company, name);
            Fact("found/" + company, opening ? 0 : founded, opening ? 0 : founded, IndustryChronicleKind.CompanyFounded,
                opening ? IndustryChronicleSource.Opening : IndustryChronicleSource.CompanyRegister, company, company, name);
        }

        internal void OpeningWorks()
        {
            foreach (var work in IndustryOpeningGameHistory.BeforeOpening(game.CalendarYearAt(0))) {
                string company = "opening/" + Uri.EscapeDataString(work.Publisher);
                names.TryAdd(company, work.Publisher);
                string id = "opening/game/" + work.Id;
                // Month zero is the opening observation. The catalog source preserves the
                // original evidence without turning an approximate date into an exact event.
                Fact(id, 0, 0, IndustryChronicleKind.Product, IndustryChronicleSource.Opening, company, id,
                    work.Title, evidence: work.Source);
            }
        }

        private void Exit(string name, int date)
        {
            string id = ChronicleCompany(name);
            Fact("exit/" + id, date, date, IndustryChronicleKind.CompanyExited, IndustryChronicleSource.CompanyRegister, id, id, name);
        }

        internal void Companies()
        {
            if (State.Milestones.Find(m => m.Id == "founded") is { } founder)
                Founding(PlayerTechCompany, game.Founder?.CompanyName, founder.Month, false);
            foreach (var studio in game._competitor.Studios) {
                string id = ChronicleCompany(studio.Name);
                Founding(id, studio.Name, studio.FoundedMonth, studio.FoundedMonth < 0 || State.Population.OpeningFounders.Contains(game.CompetitorCompanyId(studio.Name)));
            }
            foreach (var closed in State.Population.Archive) {
                Founding(ChronicleCompany(closed.Name), closed.Name, closed.Founded, closed.Founded < 0 || State.Population.OpeningFounders.Contains(closed.Id));
                Exit(closed.Name, closed.Closed);
            }
        }

        internal void Acquisition(string id, int month, string buyer, string target, string targetLabel = null)
        {
            string buyerId = ChronicleCompany(buyer), targetId = ChronicleCompany(target);
            if (buyerId == targetId) return;
            names.TryAdd(buyerId, buyer == RivalPlayer ? game.Founder?.CompanyName : buyer);
            targetLabel ??= target == RivalPlayer ? game.Founder?.CompanyName : target;
            Fact(id, month, month, IndustryChronicleKind.Acquisition, IndustryChronicleSource.CompletedDeal,
                buyerId, targetId, targetLabel, targetId, targetLabel);
        }

        internal void Products()
        {
            var releases = game.ObserveCompetitorGameReleases(Month).Where(r => r.MarketMonth >= 0).ToArray();
            var projects = game._devMgr.ReleasedGameSources().Where(p => p.ExistingDesktopId != null)
                .ToLookup(p => p.ExistingDesktopId, StringComparer.Ordinal);
            foreach (var (id, own) in State.Archive.Games) {
                var project = projects[id].FirstOrDefault();
                int? market = own.Receipt?.Month ?? FirstBookedRelease(project?.Market);
                if (market is not int date || date < 0 || date > Month) continue;
                var source = project?.BaseProject;
                string parent = source?.ExistingDesktopId;
                var predecessor = parent == null ? null : State.Archive.Games.GetValueOrDefault(parent);
                bool linked = predecessor?.Receipt is { } receipt && receipt.Month <= date;
                Fact("release/" + id, date, date, IndustryChronicleKind.Product, IndustryChronicleSource.PlayerRecord,
                    PlayerTechCompany, ChronicleGame(id), own.Name, linked ? ChronicleGame(parent) : null, linked ? predecessor.Name : null);
            }
            foreach (var report in releases) {
                if (report.CompanyId == 0) continue;
                string company = ChronicleCompany(report.StudioName);
                names.TryAdd(company, report.StudioName);
                Fact("release/" + report.WorkId, report.MarketMonth, report.Available, IndustryChronicleKind.Product,
                    IndustryChronicleSource.PublicRelease, company, ChronicleGame(report.WorkId), report.Title);
            }
            foreach (var model in State.Hardware.Products) {
                if (model.FirstSale is not { Units: > 0, Month: >= 0 } sale || sale.Month > Month) continue;
                string subject = PlayerHardwareShipmentReceiptId(model.Id);
                publicShipments[(subject, sale.Month)] = sale.Month;
                publicShipments[(FormattableString.Invariant($"{subject}/{sale.Month}"), sale.Month)] = sale.Month;
                if (model.LastSale is { Units: > 0 } current && current.Month <= Month) {
                    string household = FormattableString.Invariant($"{subject}/{current.Month}");
                    publicShipments[(household, current.Month)] = current.Month;
                }
                int previous = model.SourceProductId > 0 ? model.SourceProductId : model.PredecessorId;
                State.Archive.Devices.TryGetValue(previous, out var source);
                bool linked = source != null && source.Month <= sale.Month;
                Fact("ship/" + subject, sale.Month, sale.Month, IndustryChronicleKind.Product, IndustryChronicleSource.Shipment,
                    PlayerTechCompany, subject, State.Archive.Devices.GetValueOrDefault(model.Id)?.Name ?? model.Name,
                    linked ? PlayerHardwareShipmentReceiptId(previous) : null, linked ? source.Name : null);
            }
            foreach (var os in game.OsProjects.Products.Where(os => game.TechAvailability.IsSystemAvailable(os.Id))) {
                OsVersion previous = null;
                foreach (var version in os.Versions) {
                    // Historical versions whose publisher may have changed are already in the
                    // product registry. Record each simulated publication at its observed close.
                    if (version.ReleasedMonth == Month) {
                        string id = FormattableString.Invariant($"system/{os.Id}/{version.Major}");
                        string parent = previous == null ? null : FormattableString.Invariant($"system/{os.Id}/{previous.Major}");
                        string parentName = previous == null ? null : FormattableString.Invariant($"{os.Name} {previous.Major}.x");
                        Fact(id, Month, Month, IndustryChronicleKind.Product, IndustryChronicleSource.PublicRelease,
                            os.CompanyId, id, FormattableString.Invariant($"{os.Name} {version.Major}.x"), parent, parentName);
                    }
                    previous = version;
                }
            }
            foreach (var firm in State.Rivals.Firms) {
                if (firm.AcquiredPlayerHardware || game.Intel.Find(game.CompetitorCompanyId(firm.Name)) is not { } disclosure) continue;
                var observed = disclosure.Signals.Where(s => s.Channel == "reverse" && s.Recipient == null &&
                    s.Available <= Month && s.Subject.StartsWith("model/", StringComparison.Ordinal) &&
                    int.TryParse(s.Subject.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    .ToLookup(s => int.Parse(s.Subject.AsSpan(6), CultureInfo.InvariantCulture));
                string company = ChronicleCompany(firm.Name);
                foreach (var group in observed) {
                    int quarter = group.Key;
                    if (firm.ShippedModels.GetValueOrDefault(quarter) is not { } shipment || shipment.TotalShipped <= 0) continue;
                    var report = group.FirstOrDefault(s => s.Month == shipment.FirstShipment);
                    if (report == null) continue;
                    string receipt = ProductReceiptId(company, quarter);
                    publicShipments[(receipt, report.Month)] = report.Available;
                    // The verified household-HD receipt may refer to a later installed variant.
                    if (StoredRivalBlueprint(firm, quarter) is { } shippedBoard)
                        foreach (var household in RivalHouseholdShipments(shipment, shippedBoard, company, quarter))
                            if (household.Month <= Month - (report.Available - report.Month))
                                publicShipments[(household.Receipt, household.Month)] = household.Month + (report.Available - report.Month);
                    var model = firm.Manufacturing?.Models.Find(p => p.Id == quarter + 1);
                    int predecessor = (model?.PredecessorId ?? 0) - 1;
                    string priorKey = predecessor < 0 ? null : "ship/" + ProductReceiptId(company, predecessor);
                    var recorded = priorKey == null ? null : State.Chronicle.Entries.GetValueOrDefault(priorKey);
                    bool linked = predecessor >= 0 && (recorded != null && recorded.AvailableMonth <= report.Available ||
                        observed[predecessor].Any(s => s.Available <= report.Available && s.Month <= report.Month));
                    string ModelName(int q) => FormattableString.Invariant($"{firm.Name} · {game.CalendarYearAt(q * 3)}.{1 + q % 4 * 3:00}");
                    Fact("ship/" + receipt, report.Month, report.Available, IndustryChronicleKind.Product, IndustryChronicleSource.Shipment,
                        company, ChronicleModel(company, quarter), ModelName(quarter), linked ? ChronicleModel(company, predecessor) : null,
                        linked ? recorded?.Name ?? ModelName(predecessor) : null);
                }
            }
            foreach (var report in releases.Where(r => r.OpenWorldAvailable.HasValue)
                .OrderBy(r => r.OpenWorldAvailable).ThenBy(r => r.WorkId, StringComparer.Ordinal)) {
                int available = report.OpenWorldAvailable.Value;
                int date = available - game.GameReleaseDisclosureDelay;
                string company = report.CompanyId == 0 ? PlayerTechCompany : ChronicleCompany(report.StudioName);
                First("open_world", date, available, company, ChronicleGame(report.WorkId), report.Title, IndustryChronicleSource.PublicRelease);
            }
        }

        // Compare public evidence only. A company may be first documented in the market while a
        // different company developed the technology privately. Same-date public evidence can tie.
        private void First(string subject, int date, int available, string company, string evidence,
            string relatedName, IndustryChronicleSource source)
        {
            if (date < 0 || available < date || available > Month) return;
            string prefix = "first/" + subject + "/";
            firstDisclosure ??= State.Chronicle.Entries.Values.Where(row => row.Kind == IndustryChronicleKind.First)
                .GroupBy(row => row.Subject, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Min(row => row.AvailableMonth), StringComparer.Ordinal);
            if (firstDisclosure.TryGetValue(subject, out int prior) && prior < available) return;
            firstDisclosure[subject] = available;
            Fact(prefix + evidence, date, available, IndustryChronicleKind.First, source, company, subject, subject, evidence, relatedName,
                evidence: evidence);
        }

        internal void Technologies()
        {
            var evidence = game.WorldTechnology.ToSave().Evidence.Where(e => e.Month is >= 0 && e.Month <= Month);
            foreach (var group in evidence.Select(e => (Evidence: e, Publication: WorldTechOpenSource.IsPublication(e),
                    ShipmentAvailable: publicShipments.GetValueOrDefault((e.EvidenceId, e.Month.Value), -1)))
                .Where(x => x.Publication || x.Evidence.Kind == WorldTechEvidenceKind.Actual &&
                    x.Evidence.Source == HardwareShipmentSource && x.ShipmentAvailable >= 0)
                .GroupBy(x => x.Publication ? "publication/" + x.Evidence.TechId : x.Evidence.TechId, StringComparer.Ordinal)) {
                foreach (var item in group.OrderBy(x => x.Publication ? x.Evidence.Month.Value : x.ShipmentAvailable)
                    .ThenBy(x => x.Evidence.Month).ThenBy(x => x.Evidence.EvidenceId, StringComparer.Ordinal)) {
                    var proof = item.Evidence;
                    First(group.Key, proof.Month.Value, item.Publication ? proof.Month.Value : item.ShipmentAvailable,
                        proof.CompanyId, proof.EvidenceId, null, item.Publication ? IndustryChronicleSource.TechnologyRecord : IndustryChronicleSource.Shipment);
                }
            }
            if (State.TechnologyDiffusion?.PublicMarkets is { } markets) foreach (var (id, observation) in markets) {
                int date = observation.FirstDeploymentMonth;
                // This public aggregate verifies commercial use without identifying a developer.
                // Keep the named shipment and anonymous adoption series independently queryable.
                int delay = game.GameReleaseDisclosureDelay;
                if (date <= Month - delay)
                    First("deployment/" + id, date, date + delay, null, id, null, IndustryChronicleSource.MarketReport);
            }
        }

        internal void Shares()
        {
            int date = Month - game.GameReleaseDisclosureDelay;
            // The stored round at this exact date is required even if the observation API can
            // return an older report. A skipped close is not a dated unknown reading either.
            if (date < 0 || !State.Kernel.World.Any(book => book.Month == date)) return;
            foreach (var firm in State.Rivals.Firms)
                Share(firm.Name, date, includeUnknown: false);
            Share(RivalPlayer, date, includeUnknown: true);
        }

        private void Share(string maker, int date, bool includeUnknown)
        {
            string company = ChronicleCompany(maker);
            string id = FormattableString.Invariant($"share/{company}/{date}");
            var observation = game.ObservePublicPlatformShare(maker, Month);
            if (observation is { } report && report.Month == date) {
                var range = report.Range;
                rows.TryAdd(id, new(date, report.Available, IndustryChronicleKind.MarketShare, IndustryChronicleSource.MarketReport,
                    IndustryChronicleQuality.Estimated, ChroniclePlatformShare, report.Source, company, names.GetValueOrDefault(company),
                    PlayerInvolved: maker == RivalPlayer, Value: (range.Minimum + range.Maximum) / 2, Low: range.Minimum, High: range.Maximum));
            }
            else if (includeUnknown) {
                rows.TryAdd(id, new(date, Month, IndustryChronicleKind.MarketShare, IndustryChronicleSource.MarketReport,
                    IndustryChronicleQuality.Unknown, ChroniclePlatformShare, "no_market_sample", company, names.GetValueOrDefault(company),
                    PlayerInvolved: true));
            }
        }

        internal void Effects()
        {
            if (State.Chronicle.ObservedMonth < 0) {
                foreach (var deal in State.Acquisition.History)
                    Acquisition(ChroniclePlayerTakeover(deal.OfferId), deal.Month, deal.Buyer, RivalPlayer, deal.Seller);
                if (State.Acquisition.Pending is { } pending)
                    Acquisition(ChroniclePlayerTakeover(pending.OfferId), pending.Month, pending.Buyer, RivalPlayer, pending.Seller);
            }
            foreach (var entry in State.Milestones) {
                if (entry.Id.StartsWith("rival:ceo/", StringComparison.Ordinal) && entry.Names is [var firm, var previous, var next]) {
                    Fact(entry.Id, entry.Month, entry.Month, IndustryChronicleKind.Leadership, IndustryChronicleSource.CompanyRegister,
                        ChronicleCompany(firm), entry.Id, next, relatedName: previous, text: entry.Key);
                }
                else if (entry.Id.StartsWith("rival:lead/", StringComparison.Ordinal) && entry.Names is [var peer]) {
                    bool playerLeads = entry.Key is "industry.rivals.history.lead" or "industry.rivals.history.comeback";
                    Fact(entry.Id, entry.Month, entry.Month, IndustryChronicleKind.Leadership, IndustryChronicleSource.MarketReport,
                        playerLeads ? PlayerTechCompany : ChronicleCompany(peer), ChroniclePlatformShare,
                        playerLeads ? game.Founder?.CompanyName : peer, playerLeads ? ChronicleCompany(peer) : PlayerTechCompany,
                        playerLeads ? peer : game.Founder?.CompanyName, entry.Key, playerInvolved: true);
                }
                else if (entry.Id == "first-hit" || entry.Id.StartsWith("frontier:shipped:", StringComparison.Ordinal) ||
                    entry.Id.StartsWith("frontier:recovery:", StringComparison.Ordinal)) {
                    Fact(entry.Id, entry.Month, entry.Month, IndustryChronicleKind.PlayerImpact, IndustryChronicleSource.PlayerRecord,
                        PlayerTechCompany, entry.Id, entry.Names.FirstOrDefault(), text: entry.Key);
                }
                else if (State.Chronicle.ObservedMonth < 0 && entry.Id.StartsWith("rival:deal/", StringComparison.Ordinal) &&
                    entry.Names is [var buyer, var target]) {
                    if (entry.Key is "industry.rivals.history.flight" or "industry.rivals.history.deal") buyer = RivalPlayer;
                    if (!State.Chronicle.Entries.Values.Any(row => row.Kind == IndustryChronicleKind.Acquisition && row.Month == entry.Month &&
                        row.Company == ChronicleCompany(buyer) && row.Related == ChronicleCompany(target)))
                        Acquisition(entry.Id, entry.Month, buyer, target);
                }
            }
            foreach (var post in game._socialPosts) {
                var impact = post.Influence;
                if (impact == null || impact.Origin.StudioId != PlayerTechCompany) continue;
                Fact("impact/" + post.Id.ToString("N"), impact.Month, post.Month, IndustryChronicleKind.PlayerImpact,
                    IndustryChronicleSource.PublicRelease, PlayerTechCompany, ChronicleGame(impact.Origin.WorkId), impact.Origin.Title,
                    ChronicleGame(impact.Adopter.WorkId), impact.Adopter.Title);
            }
            if (State.CareerSpinouts != null) foreach (var spinout in State.CareerSpinouts) {
                string company = ChronicleCompany(spinout.Company);
                string id = FormattableString.Invariant($"spinout/{company}/{spinout.Month}");
                Fact(id, spinout.Month, spinout.Month, IndustryChronicleKind.PlayerImpact, IndustryChronicleSource.PlayerRecord,
                    PlayerTechCompany, company, spinout.Company, company, spinout.Company);
            }
        }
    }
}
