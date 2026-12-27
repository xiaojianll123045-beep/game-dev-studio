using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record ComputerAsset(long Id, OfficeComputerBuild Build, string Source, string Supplier, int Month,
    double Basis, double Retail, double Performance, double Watts, double[] Work, double Failure, int WarrantyUntil,
    int LeaseUntil, double Rent, long Host, int? Owner)
{
    public int CapitalId { get; set; }
    public bool Disposed { get; set; }
    public bool Broken { get; set; }
    public double? RelativePerformance { get; set; }
    public int? PersonalRepairDue { get; set; }
    public int? ServiceMonths { get; set; }
    public bool DueFailure { get; set; }
    public InsuranceComputerFailure InsuranceFailure { get; set; }
}
internal sealed class ComputerSocket
{
    public ComputerAsset Active { get; set; }
    public ComputerAsset Next { get; set; }
    public int? SwitchMonth { get; set; }
}
internal sealed record ComputerPolicy(bool Enabled, int Interval, double Ceiling, Dictionary<string,string> RoleModels)
{
    public double MinimumPerformance { get; init; }
    public bool OwnStockFirst { get; init; }
    public string PreferredSource { get; init; }
    internal static readonly string[] SourceOptions = [null, "new", "used", "refurb", "lease"];
    internal int SourcePriority(string source) => (OwnStockFirst && source == "own" ? 2 : 0) +
        (PreferredSource != null && (PreferredSource == source || PreferredSource == "new" && source is "assembly" or "peer") ? 1 : 0);
}
internal sealed class OfficeComputerBook
{
    public IndustryReplayState FaultStream { get; set; } = new();
    public long NextId { get; set; } = 1;
    public int LastClose { get; set; } = -1;
    public bool AutoRepair { get; set; } = true;
    public HashSet<int> PersonalRequestsMade { get; set; } = new();
    public HashSet<int> BorrowedForPersonalRepair { get; set; } = new();
    public Dictionary<string,ComputerSocket> Seats { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<long,ComputerAsset> Hosts { get; set; } = new();
    public HashSet<int> LegacyUnseated { get; set; } = new();
    public ComputerPolicy Policy { get; set; } = new(false, OfficeComputerCatalog.Data.PolicyInterval,
        OfficeComputerCatalog.Data.DefaultBudget, new());
}
internal sealed record ComputerSeat(string Id, int Floor, string Kind, int? Employee);
internal sealed record ComputerOffer(string Key, OfficeComputerBuild Build, string Source, string Supplier,
    IndustryHardwareQuote Quote, double Price, double Basis, int Stock=int.MaxValue, IndustryHardwareProduct Product=null);

public partial class RoomManager
{
    private int _nextDesk;
    internal IEnumerable<ComputerSeat> GarageComputerSeats() => _furniture.Values.Where(p => p.Seat > 0)
        .Select(p => new ComputerSeat("desk/"+p.Seat,1,"office",p.EmployeeId));
    internal string DeskSocket(Godot.Vector2I cell) => FurnitureAt(cell) is { Seat: > 0 } p ? "desk/"+p.Seat : null;
}

public partial class GameManager
{
    private static OfficeComputerCatalog PC => OfficeComputerCatalog.Data;
    private OfficeComputerBook _computers = null;
    private Dictionary<int,string> _computerByEmployee = new();
    private OfficeComputerBook Computers => _computers ??= new();
    private IEnumerable<ComputerSeat> OfficeSeats()
    {
        foreach (var seat in _roomMgr.GarageComputerSeats()) yield return seat;
        foreach (var seat in SurveyedComputerSeats()) yield return seat;
        if (!HasIndustryCampaign) yield break;
        foreach (var f in Estate.Floors.OrderBy(f => f.Id)) {
            if (f.Division == CampusEstate.Vacant || f.Rooms.Count == 0) continue;
            var style = RoomLayout(f, Industry.CampusInteriors.GetValueOrDefault(f.Id));
            for (int r=0;r<f.Rooms.Count;r++) {
                var room=f.Rooms[r].Room;
                if (room.Use != CampusUse.Office || !CampusFacilityCatalog.CanUse(room,FacilityAccess)) continue;
                foreach (var (_, desk) in style.GeneratedRooms[r].Workstations())
                    yield return new(CampusComputerKey(f.Id, desk.Kind), f.Id, room.FacilityId ?? "office", null);
            }
        }
    }
    private void StoreMissingDeskComputers(ComputerSeat[] seats)
    {
        if (_computers == null || !HasIndustryCampaign) return;
        var live = seats.Select(seat => seat.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, socket) in Computers.Seats.Where(pair =>
            pair.Key.StartsWith("floor/", StringComparison.Ordinal) && !live.Contains(pair.Key)).ToArray()) {
            var path = key.Split('/');
            if (path.Length != 4 || !int.TryParse(path[1], out int floor) || !int.TryParse(path[2], out int slot)) continue;
            var groups = Industry.CampusInteriors.GetValueOrDefault(floor)?.GeneratedRooms;
            int index = groups?.FindIndex(room => room.Slot == slot) ?? -1;
            if (index < 0 || Estate.Floors.Find(f => f.Id == floor)?.Rooms[index].Room.Use != CampusUse.Office) continue;
            string kind = $"Office/{slot}/{path[3]}";
            if (groups[index].Pieces.Any(piece => piece.Kind == kind)) continue;
            // Old saves could buy equipment for a missing desk. Keep the whole pending switch.
            Computers.Seats.Remove(key);
            if ((socket.Active ?? socket.Next) is {} asset) Computers.Seats.Add("work-store/" + asset.Id, socket);
        }
    }
    private void IndexComputerSeats(ComputerSeat[] seats)
    {
        StoreMissingDeskComputers(seats);
        var occupied=seats.Where(s=>s.Employee.HasValue).ToDictionary(s=>s.Employee.Value,s=>s.Id);
        var studioFloors=HasIndustryCampaign ? Estate.Floors.Where(f=>f.Division=="Studio").Select(f=>f.Id).ToHashSet() : new();
        var extra=new Queue<ComputerSeat>(seats.Where(s=>s.Id.StartsWith("floor/",StringComparison.Ordinal) && studioFloors.Contains(s.Floor)));
        foreach (var e in _empMgr.Employees.OrderBy(e=>e.Id)) if(!occupied.ContainsKey(e.Id) && extra.TryDequeue(out var seat)) occupied[e.Id]=seat.Id;
        _computerByEmployee=occupied;
        if(_computers!=null) Computers.LegacyUnseated.RemoveWhere(id=>occupied.ContainsKey(id) || !_empMgr.Employees.Any(e=>e.Id==id));
    }
    internal void RefreshComputerAssignments() { if (_computers != null) IndexComputerSeats(OfficeSeats().ToArray()); }
    internal string ComputerSeatFor(int employee) => PersonnelComputerSeat!=null ? PersonnelComputerSeat(employee) : _computerByEmployee.GetValueOrDefault(employee);
    private ComputerAsset InstalledComputer(string seat) => seat == null ? null : _computers?.Seats.GetValueOrDefault(seat)?.Active;
    internal ComputerAsset CurrentComputer(string seat) => PersonalRepairSubstitute(seat) ?? InstalledComputer(seat);
    internal bool HasInstalledComputer(string seat) => seat != null && _computers?.Seats.GetValueOrDefault(seat) is {} s && (s.Active != null || s.SwitchMonth.HasValue);
    internal Func<int,string> PersonnelComputerSeat { get; set; }
    private bool Running(ComputerAsset asset) => asset is { Broken:false } && (asset.Host==0 || Computers.Hosts.GetValueOrDefault(asset.Host) is { Broken:false });
    internal float OfficeComputerFactor(Employee employee,string role)
    {
        if (employee == null || _computers == null || _workplace!=null && !_loadingWorkplace) return 1;
        if(Computers.LegacyUnseated.Contains(employee.Id)) return 1;
        var asset=CurrentComputer(ComputerSeatFor(employee.Id));
        return (float)((asset?.Owner == null || asset.Owner == employee.Id) && Running(asset) ? asset.Work[Array.IndexOf(PC.Roles,role)] : PC.AbsenceFactor);
    }
    internal static string ComputerRole(SkillType type) => type switch { SkillType.Art=>"art", SkillType.Audio=>"audio", SkillType.Planning=>"planning", _=>"program" };
    private void SeedComputerTechnology()
    {
        foreach (var e in PC.Entries.Where(x=>x.Year<CampaignStartYear || x.Year==CampaignStartYear && x.Month==1))
            WorldTechnology.Record(new(e.Tech,null,WorldTechEvidenceKind.Snapshot,"opening_snapshot",0,"opening/world/"+e.Tech));
    }
    private void RestoreComputers(JsonElement root, bool opening=false)
    {
        // A saved world ledger already contains its opening stock and subsequent discoveries.
        if (opening || !root.TryGetProperty("worldTech", out _)) SeedComputerTechnology();
        var seats=OfficeSeats().ToArray();
        var saved = opening ? null : ReadComputerBook(root, GameMonth);
        if (saved != null) {
            _computers = saved;
        } else {
            _computers=new() { LastClose=GameMonth, FaultStream=new() { Seed=Industry.Replay?.DomainSeed("office-computers") ?? 0 } };
            if (opening) Computers.Policy = Computers.Policy with { Enabled = true, OwnStockFirst = true };
            string model=PC.OpeningOrder.FirstOrDefault(id=>WorldTechnology.IsAvailable("computer."+id));
            foreach (var seat in seats) {
                if (model==null && opening) continue;
                var cfg = opening ? NewOfficeBuild(model) :
                    new OfficeComputerBuild(model ?? "legacy", model == null ? [] : PC.Standard(model, WorldTechnology.IsAvailable));
                var offer=model==null ? null : Assembly(cfg);
                long host=model=="terminal" ? OpeningHost(offer) : 0;
                var work=opening ? PC.Work(cfg,offer.Quote.Performance) : PC.Roles.Select(_=>1d).ToArray();
                var asset=new ComputerAsset(Computers.NextId++,cfg,opening?"opening":"legacy","",GameMonth,0,offer?.Quote.Retail??0,
                    offer?.Quote.Performance??PC.ReferencePerformance,(offer?.Quote.Watts??0)*(host==0?1:1-PC.HostPowerShare),work,
                    PC.Failure,GameMonth,0,0,host,null) { RelativePerformance = opening ? PC.RelativePerformance(cfg, offer.Quote.Performance) : null, ServiceMonths = 0 };
                Computers.Seats.Add(seat.Id,new(){Active=asset});
            }
        }
        IndexComputerSeats(seats);
        if(!opening && !root.TryGetProperty("officeComputers",out _))
            Computers.LegacyUnseated.UnionWith(_empMgr.Employees.Where(e=>ComputerSeatFor(e.Id)==null).Select(e=>e.Id));
    }
    private long OpeningHost(ComputerOffer offer)
    {
        long id=Computers.Hosts.Keys.LastOrDefault();
        if (id!=0 && Computers.Seats.Values.Count(s=>s.Active?.Host==id)<PC.HostCapacity) return id;
        var host=MakeAsset(offer,0,null,0) with { Basis=0, Source="opening", Watts=offer.Quote.Watts*PC.HostPowerShare };
        Computers.Hosts.Add(host.Id,host); return host.Id;
    }
    private static void ValidateComputerSave(JsonElement root, IndustryCampaignData industry, SavedStudioClock clock)
    {
        var book = ReadComputerBook(root, clock.Month);
        // Layout 2 already separates desks from computers. An absent book cannot describe its equipment.
        if (book is null && root.TryGetProperty("room", out var room) && room.ValueKind == JsonValueKind.Object &&
            room.TryGetProperty("WorkstationLayout", out var layout) &&
            (layout.ValueKind != JsonValueKind.Number || !layout.TryGetInt32(out int version) || version is < 0 or >= 2))
            throw new JsonException("Missing computer assets");

        // A scheduled sale still holds its outgoing computer until the switch month.
        if (book is not null && book.Seats.Values.Any(socket =>
            socket.SwitchMonth.HasValue && socket.Active is null && socket.Next is null))
            throw new JsonException("Missing computer assets");
        if (!clock.Calendar.IsIndustry || book is not null && (book.Hosts.Count != 0 ||
            book.Seats.Values.Any(socket => socket.Active != null || socket.Next != null))) return;

        // A past debit can survive a sale. Only use equipment basis that is still on the books.
        var finance = industry.Kernel.Finance;
        var lineOwners = industry.Hardware.Lines.Concat(industry.Rivals.Firms.SelectMany(firm => firm.DivestedLines))
            .Concat(industry.Frontiers.Projects.Values.Select(project => project.ConvertedLine).OfType<IndustryHardwareLine>())
            .Select(line => line.CapitalId).ToHashSet();
        var unmatchedEquipment = finance.Assets.Where(asset => asset is {
            Kind: IndustryKernelAssetKind.Equipment, Source: IndustryBasisSource.Posted,
            Owner: > 0, RemainingLifeMonths: null, OpticalTooling: false
        } && asset.Owner <= finance.LastLineId && !lineOwners.Contains(asset.Owner)).ToArray();
        if (unmatchedEquipment.Length == 0 ||
            !root.TryGetProperty("studioFinance", out var studio) || studio.ValueKind != JsonValueKind.Object ||
            !studio.TryGetProperty("Cashbook", out var cashbook) || cashbook.ValueKind != JsonValueKind.Array) return;

        // Corroborate the live basis with purchase debits from the same period. Other computers
        // bought that month may already have been sold, so also check individual receipt amounts.
        const double amountTolerance = .005;
        var purchases = cashbook.Deserialize<ResourceManager.CashEntry[]>()
            .Where(entry => entry is { Category: "office_computer", Amount: < 0, Day: > 0 } &&
                entry.Day <= clock.SettledDays + 1 && float.IsFinite(entry.Amount))
            .ToLookup(entry => clock.Calendar.MonthOf(entry.Day) + 1, entry => -(double)entry.Amount);
        foreach (var vintage in unmatchedEquipment.GroupBy(asset => asset.Start)) {
            var debits = purchases[vintage.Key];
            double basis = vintage.Sum(asset => asset.Cost);
            if (debits.Any() && (Math.Abs(debits.Sum() - basis) < amountTolerance ||
                debits.Any(paid => Math.Abs(paid - basis) < amountTolerance ||
                    vintage.Any(asset => Math.Abs(paid - asset.Cost) < amountTolerance))))
                throw new JsonException("Missing computer assets");
        }
    }

    private static OfficeComputerBook ReadComputerBook(JsonElement root, int month)
    {
        if (!root.TryGetProperty("officeComputers", out var data)) return null;
        var book = data.Deserialize<OfficeComputerBook>() ?? throw new JsonException("Missing computer assets");
        var ids = new HashSet<long>();
        if (book.Seats == null || book.Seats.Values.Any(s => s == null) || book.Hosts == null ||
            book.Hosts.Any(h => h.Value == null || h.Key != h.Value.Id) || book.LegacyUnseated == null ||
            book.PersonalRequestsMade == null || book.BorrowedForPersonalRepair == null ||
            book.Policy?.RoleModels == null || book.Policy.Interval <= 0 || !double.IsFinite(book.Policy.Ceiling) ||
            book.Policy.Ceiling < 0 || !double.IsFinite(book.Policy.MinimumPerformance) || book.Policy.MinimumPerformance < 0 ||
            !ComputerPolicy.SourceOptions.Contains(book.Policy.PreferredSource) || book.NextId <= 0 || book.LastClose > month)
            throw new JsonException("Invalid computer book");
        foreach (var a in book.Hosts.Values.Concat(book.Seats.Values.SelectMany(s=>new[]{s.Active,s.Next})).Where(a=>a!=null)) {
            if (a.Id<=0 || a.Id>=book.NextId || !ids.Add(a.Id) || a.Work?.Length!=PC.Roles.Length || a.Work.Any(v=>!double.IsFinite(v)||v<0) ||
                (a.RelativePerformance is double score && (!double.IsFinite(score) || score < 0)) || a.ServiceMonths < 0 ||
                !double.IsFinite(a.Basis) || a.Basis<0 || a.Build?.Parts==null || a.Build.Model!="legacy" && PC.Model(a.Build.Model)==null ||
                a.Host!=0 && !book.Hosts.ContainsKey(a.Host)) throw new JsonException("Invalid computer asset");
        }
        return book;
    }
}
