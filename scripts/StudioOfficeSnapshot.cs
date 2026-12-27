using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record OfficeWork(string Id, string Name, long Cost, long MaxFee);
internal sealed record OfficeCompanyView(string Id,string Name,long? Cash,string ParentId = null);
internal sealed record OfficeStudioView(string Id, string Name, bool IsOperating, int Fans, IEnumerable<OfficeStudioRelease> Releases,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? BinaryNameId);
internal sealed record OfficeStudioRelease(string Name, int ReleaseMonth, GameGenre Genre, GameTheme? Theme);
internal sealed record OfficeDeskState(OfficeCompanyView[] Companies, OfficeWork[] Works, Dictionary<string,int> Prices, string[] PortResearch,
    OfficeDeal[] Deals, OfficeResult[] Results, OfficeOrder[] Pending)
{
    public OfficePlanning Planning { get; init; }
    public OfficeProjectView[] Projects { get; init; } = [];
}
internal sealed record OfficeClock(int Schema,string Campaign,long Revision,int Month,int OriginYear, string Region = null, string Economy = null,
    string FoundingRegion = null, string FoundingEconomy = null);

public partial class GameManager
{
    private partial void AddPublishedOfficeEconomy(Dictionary<string,JsonElement> sections);
    private Dictionary<string,JsonElement> CaptureOffice()
    {
        if (!_savingGame || _closingMonth || Kernel.InFlight.HasValue || Kernel.Month != GameMonth || OfficeLedger is not {} book) throw new InvalidOperationException("No committed room career");
        static JsonElement Data<T>(T value) => JsonSerializer.SerializeToElement(value);
        var parents = book.OfficeParents();
        var firms = new List<OfficeCompanyView> { new(PlayerTechCompany,Founder.CompanyName,(long)_res.Money,parents.GetValueOrDefault(PlayerTechCompany)) };
        firms.AddRange(book.Firms.Values.Select(f => new OfficeCompanyView(f.Id,f.Name,f.Cash,parents.GetValueOrDefault(f.Id))));
        var projects = CommissionProjects().ToArray();
        var works = projects.Where(CanOrderConsolePort).Select(p => new OfficeWork(p.DesktopId,p.Name,ConsoleCommissionFee(p),ConsolePortServiceFee)).ToArray();
        var deals = book.Deals.Values.Select(deal => {
            if (deal.Kind is OfficeVerb.License or OfficeVerb.Acquire || !string.IsNullOrEmpty(deal.OriginalTitle)) return deal;
            string originalTitle = projects.FirstOrDefault(project => project.DesktopId == deal.Item)?.Name;
            return string.IsNullOrEmpty(originalTitle) ? deal : deal with { OriginalTitle = originalTitle };
        }).ToArray();
        var technology = WorldTechnology.ToSave();
        var prices = technology.Evidence.Where(e => WorldTechOpenSource.HasTitle(e) && firms.Any(f => f.Id == e.CompanyId) && WorldTechnology.IsAvailable(e.TechId))
            .Select(e => e.TechId).Distinct(StringComparer.Ordinal).Where(id => RivalTechnologyPrice(id) is > 0 and < int.MaxValue).ToDictionary(id => id,id => checked((int)RivalTechnologyPrice(id)));
        var desk = new OfficeDeskState(firms.ToArray(),works,prices,Cooperation.Value.PortTechnologies.Where(id => WorldTechCatalog.PrerequisitesFor(id) is {} dependencies && dependencies.All(WorldTechnology.IsAvailable)).ToArray(),deals,book.Results.Values.TakeLast(64).ToArray(),_step6ModWrites?.Office?.ToArray() ?? []) { Planning = CaptureOfficePlanning(), Projects = CaptureOfficeProjects(book) };
        var currentEvidence = technology.Evidence.Where(e => !(e.Month > GameMonth)).ToArray();
        var released = ObserveCompetitorGameReleases(GameMonth).ToLookup(report => report.StudioId, StringComparer.Ordinal);
        var result = new Dictionary<string,JsonElement> {
            ["clock"] = Data(new OfficeClock(1,book.Campaign,book.Revision,GameMonth,CampaignStartYear,HomeRegion,HomeEconomy,
                _opening?.Region, _opening?.Economy)),
            ["rules"] = Data(new { Mods = ModManager.LoadedMods.Where(ModManager.IsEnabled).Select(m => new { m.Id,m.Version }),
                Dlc = DlcManager.Loaded.Where(d => DlcManager.IsDlcEnabled(d.Id)).Select(d => new { d.Id,d.Version }) }),
            ["technology"] = Data(new WorldTechSave(technology.Version, currentEvidence)),
            ["desk"] = Data(desk),
            ["economy"] = Data(new { _economySys.CostIndex, _economySys.MarketHeatMultiplier }),
            ["studios"] = Data(_competitor.Studios.Select(s => {
                string key = IndustryReplay.StudioKey(s.Name);
                int code = Industry.CompanyRegister.FindBrand(key);
                return new OfficeStudioView(RivalTechCompany(s.Name), s.Name, s.IsOperating, s.Fans,
                    released[CompetitorAI.IndustryStudioId(s)].Select(g => new OfficeStudioRelease(g.Title, g.ReleaseMonth, g.Genre, g.Theme)),
                    code == 0 ? null : code);
            }))
        };
        AddPublishedOfficeEconomy(result);
        if (result.TryGetValue("regionalEconomy", out var economy))
            result["regionalEconomy"] = Data(new { World = economy.GetProperty("World") });
        return result;
    }

    internal static Dictionary<string,JsonElement> ObserveOfficeSections(Dictionary<string,JsonElement> sections, string viewer)
    {
        var desk = sections["desk"].Deserialize<OfficeDeskState>();
        var technology = sections["technology"].Deserialize<WorldTechSave>();
        var evidence = technology.Evidence.Where(e => WorldTechOpenSource.IsPublication(e) || viewer != null && e.CompanyId == viewer).ToList();
        // A visible license establishes that the technology exists without identifying its undisclosed origin.
        foreach (var group in evidence.ToLookup(e => e.TechId, StringComparer.Ordinal))
            if (group.Any(e => e.Kind == WorldTechEvidenceKind.Acquisition) &&
                !group.Any(e => e.Kind is WorldTechEvidenceKind.Legacy or WorldTechEvidenceKind.Snapshot))
                evidence.Add(new(group.Key, null, WorldTechEvidenceKind.Legacy, "office_observed", null, "office_observed/" + group.Key));
        var ids = evidence.Select(e => e.TechId).ToHashSet(StringComparer.Ordinal);
        var deals = desk.Deals.Where(d => d.Kind == OfficeVerb.ListWork || d.Developer == viewer || d.Sponsor == viewer).ToArray();
        var projected = desk with {
            Companies = desk.Companies.Select(c => c.Id == viewer ? c : c with { Cash = null }).ToArray(),
            Deals = deals,
            Works = viewer == PlayerTechCompany ? desk.Works : desk.Works.Where(work =>
                deals.Any(deal => deal.Kind == OfficeVerb.ListWork && deal.Status == "open" && deal.Item == work.Id)).ToArray(),
            Prices = desk.Prices.Where(p => ids.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value),
            Results = desk.Results.Where(r => r.Order.Actor == viewer).ToArray(),
            Pending = desk.Pending.Where(o => o.Actor == viewer).ToArray(),
            Projects = desk.Projects.Where(p => p.Owner == viewer).ToArray()
        };
        return new(sections) {
            ["desk"] = JsonSerializer.SerializeToElement(projected),
            ["technology"] = JsonSerializer.SerializeToElement(technology with { Evidence = evidence }),
            ["catalog"] = JsonSerializer.SerializeToElement(ids.Order(StringComparer.Ordinal).ToDictionary(id => id, _ => Array.Empty<string>()))
        };
    }
    private static void ValidateOfficeSave(JsonElement root,IndustryCampaignData industry,int month)
    {
        var batch = ReadStep6ModWrites(root,true,month);
        var book = industry.NetworkCareer;
        if (book == null && batch?.Office == null) return;
        if (book == null) throw new JsonException("Missing room career");
        book.Validate(month);
        var keys = new HashSet<string>(book.Results.Keys,StringComparer.Ordinal);
        foreach (var o in batch?.Office ?? Enumerable.Empty<OfficeOrder>())
            if (!book.Party(o.Actor) || !Guid.TryParseExact(o.Room,"N",out _) || o.Request.Base >= book.Revision || !keys.Add(OfficeBook.Key(o.Actor,o.Request.Id)))
                throw new JsonException("Invalid pending room authority or revision");
        var money = ValidateOfficeProjects(book,month);
        var parents = book.OfficeParents();
        var approvals = book.Results.Values.Where(r => r.Status == "applied" && r.Order.Request.Verb == OfficeVerb.Accept)
            .ToLookup(r => r.Order.Request.Item,StringComparer.Ordinal);
        var ports = new HashSet<string>(StringComparer.Ordinal);
        var rights = industry.WorldTechnology.ToSave().Evidence.Where(e => e.EvidenceId.StartsWith("office/port/",StringComparison.Ordinal)).ToHashSet();
        foreach (var d in book.Deals.Values) {
            if (!book.Results.TryGetValue(d.Id,out var signed) || signed.Status != "applied" || signed.Order.Actor != d.Developer || signed.Order.Request.Verb != d.Kind ||
                signed.Order.Request.Item != d.Item || signed.Order.Request.Amount != d.Fee || signed.Order.Request.Limit != d.PriceLimit || signed.Order.Request.Research != d.Tech || signed.Month != d.Month ||
                (d.Kind == OfficeVerb.ListWork ? d.Developer != PlayerTechCompany || d.Sponsor != PlayerTechCompany : signed.Order.Request.Target != d.Sponsor || d.Sponsor == d.Developer))
                throw new JsonException("Room contract differs from signed terms");
            if (d.Kind == OfficeVerb.Acquire) {
                var answers = approvals[d.Id];
                if (d.Project != null || d.Status == "working" || d.Status == "open" && !OfficeBook.CanAcquire(parents,d.Developer,d.Sponsor) ||
                    answers.Count() != (d.Status == "delivered" ? 1 : 0) || answers.Any(r => r.Order.Actor != d.Sponsor ||
                        r.Month != d.Closed || r.Month <= d.Month || r.Order.Request is not { Target: "", Amount: 0, Limit: 0, Research: null }))
                    throw new JsonException("Invalid room acquisition consent");
                if (d.Status == "delivered") {
                    if (money.ContainsKey(d.Developer)) money[d.Developer] = checked(money[d.Developer] - d.Fee);
                    if (money.ContainsKey(d.Sponsor)) money[d.Sponsor] = checked(money[d.Sponsor] + d.Fee);
                }
                continue;
            }
            if (d.Status is not ("working" or "delivered")) continue;
            long price = d.Fee;
            if (d.Kind == OfficeVerb.License) {
                if (d.Status != "delivered" || !industry.TechnologyLicenses.Any(l => l.Seller == d.Developer && l.Buyer == d.Sponsor && l.TechId == d.Item && l.Month == d.Closed && l.Paid == d.Fee))
                    throw new JsonException("Missing paid room technology license");
            } else {
                if (d.Kind is not (OfficeVerb.Bid or OfficeVerb.Joint) || d.Project == null || !ports.Add(d.Project)) throw new JsonException("Invalid room production identity");
                var row = root.GetProperty("projects").EnumerateArray().Concat(root.GetProperty("completed").EnumerateArray()).FirstOrDefault(p => p.TryGetProperty("desktopId",out var id) && id.GetString() == d.Project);
                if (row.ValueKind != JsonValueKind.Object) throw new JsonException("Missing commissioned port");
                var p = DeserializeProj(row);
                var work = p.Commissions.SingleOrDefault(o => o.Service == CommissionService.ConsolePort);
                if (p.Platform != Platform.Console || p.PostRelease != PostReleaseType.Port || work == null || work.Fee < d.Fee || work.Fee > d.PriceLimit || work.Signed < d.Month ||
                    work.Delivered != (d.Status == "delivered") || work.Delivered && (work.WorkMonths <= 0 || work.Received != d.Closed)) throw new JsonException("Invalid room delivery");
                price = work.Fee;
                if (work.Delivered) foreach (var evidence in CooperationEvidence(d.Tech,"joint_development","office/port/" + d.Project,work.Received,d.Developer,d.Sponsor))
                    if (!rights.Remove(evidence)) throw new JsonException("Missing room project rights");
            }
            if (money.ContainsKey(d.Developer)) money[d.Developer] = checked(money[d.Developer] + d.Fee);
            if (money.ContainsKey(d.Sponsor)) money[d.Sponsor] = checked(money[d.Sponsor] - price);
        }
        if (rights.Count != 0 || money.Any(p => book.Firms[p.Key].Cash != p.Value)) throw new JsonException("Room receipts differ from balances or rights");
    }
}
