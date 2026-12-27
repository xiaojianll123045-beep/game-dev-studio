using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class RoomManager : Node
{
    public HouseTier CurrentTier { get; set; } = HouseTier.Garage;
    public bool InStarterGarage { get; internal set; }
    /// <summary>True once the starter garage expansion has been purchased; retained for visual migration.</summary>
    public bool StudioExpansionPurchased { get; internal set; }
    private static CampusRules Rules => GameManager.OfficeSpaceRules;
    public int StarterGarageArea => Rules.StarterWidth * Rules.StarterDepth;
    public int StarterGarageCapacity => System.Math.Min(Rules.StarterGridColumns * Rules.StarterGridRows, StarterGarageArea / Rules.SeatArea);
    public int StudioExpansionArea => Rules.FloorWidth * Rules.FloorDepth;
    public int StudioExpansionCapacity => StudioRoom.BuildGridSize(HouseTier.SmallOffice).X * StudioRoom.BuildGridSize(HouseTier.SmallOffice).Y;
    public float StudioExpansionPrice => (float)GameManager.CompanyCampusPreset(HouseTier.SmallOffice).FitoutCost;
    internal HouseTier? ActiveCampusPreset { get; set; }
    private bool _movingToPreset;
    public bool TryPurchaseStudioExpansion() => InStarterGarage && MoveToBiggerHouse();
    public HashSet<BonusRoom> PurchasedBonusRooms { get; private set; } = new();

    private float _baseMonthlyRent;
    public float TotalMonthlyRent => RentWithTalent(_baseMonthlyRent);
    internal float RentWithTalent(float rent) => rent * (1f - (_gm?.LegacyTalents.RentDiscount ?? 0f));

    private GameManager _gm;
    private ResourceManager _res;
    private EmployeeManager _empMgr;
    public override void _Ready()
    {
        _gm = GetNode<GameManager>("..");
        _res = GetNode<ResourceManager>("../ResourceManager");
        _empMgr = GetNode<EmployeeManager>("../EmployeeManager");
    }

    public void InitStartingHouse()
    {
        foreach (var desk in Rules.StarterDeskLayout)
        {
            var cell = new Vector2I(desk.X, desk.Y);
            if (!CanPlaceWorkstationAt(cell)) continue;
            RegisterItem(OfficeFurniture.Find(OfficeFurniture.WorkstationId), cell, desk.Facing, starterWallDesk: true);
        }
        RefreshOffice();
    }

    private void RefreshOffice()
    {
        AssignDesks();
        UpdateTotalRent();
        RefreshGarageSafety();
        LayoutChanged?.Invoke();
    }

    /// <summary>Move the studio into the next same-region campus preset.</summary>
    public bool MoveToBiggerHouse() => MoveToBiggerHouse(HouseData.NextTier(CurrentTier));

    internal bool CanAffordCampusPreset(HouseTier preset)
    {
        decimal price = GameManager.CompanyCampusPreset(preset).FitoutCost;
        return _res.AvailableForBank(price) >= price;
    }

    internal float CampusPresetRent(HouseTier preset) =>
        RentWithTalent((float)GameManager.CompanyCampusPreset(preset).MonthlyRent + BonusRoomRent(RentedStudios));

    internal bool MoveToBiggerHouse(HouseTier preset)
    {
        var source = CurrentTier;
        if (_movingToPreset || _gm.ModDecisionReadOnly || !HouseData.CanUpgrade(source) || HouseData.NextTier(source) != preset)
            return false;

        _movingToPreset = true;
        try
        {
            ModAPI.FireHooks(ModAPI.GameHook.BeforeOfficeUpgrade);
            if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeOfficeUpgrade) || CurrentTier != source) return false;

            // The Studio campus and its seat/device keys are stable. Transplant local placements at identical coordinates.
            var bounds = new Rect2I(Vector2I.Zero, StudioRoom.BuildGridSize(preset));
            if (_furniture.Values.Concat(_floorCoverings.Values).Any(item => !bounds.Encloses(item.Footprint))) return false;
            decimal price = GameManager.CompanyCampusPreset(preset).FitoutCost;
            if (!_res.PostExactCorporateCash(-price, "office_move")) return false;
            _res.RentExpense += (float)price;

            StudioExpansionPurchased |= InStarterGarage;
            InStarterGarage = false;
            CurrentTier = preset;
            ActiveCampusPreset = preset;
            _lastOfficeEdit = null;
            RefreshOffice();
            _gm.GetNodeOrNull<TutorialManager>("TutorialManager")?.NotifyAction("office_upgraded");
            ModAPI.FireHooks(ModAPI.GameHook.AfterOfficeUpgrade);
            return true;
        }
        finally { _movingToPreset = false; }
    }

    internal static HouseTier? ReadCampusPreset(JsonElement room)
    {
        if (room.ValueKind != JsonValueKind.Object || !room.TryGetProperty("CampusPreset", out var marker)) return null;
        if (marker.ValueKind != JsonValueKind.Number || !marker.TryGetInt32(out int tier) ||
            !HouseData.Data.ContainsKey((HouseTier)tier) || !ReadInt(room, "Tier", out int current) || current != tier ||
            !room.TryGetProperty("StarterGarage", out var garage) || garage.ValueKind != JsonValueKind.False ||
            !ReadInt(room, "WorkstationLayout", out int layout) || layout != 2 ||
            !ReadInt(room, "NextDesk", out int lastDesk) || lastDesk < 0 ||
            !room.TryGetProperty("Furniture", out var furniture) || furniture.ValueKind != JsonValueKind.Array)
            throw new JsonException("Invalid Studio campus preset state.");

        var bounds = new Rect2I(Vector2I.Zero, StudioRoom.BuildGridSize((HouseTier)tier));
        var seats = new HashSet<int>();
        var solid = new HashSet<Vector2I>();
        var floor = new HashSet<Vector2I>();
        foreach (var entry in furniture.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("Id", out var id) || id.ValueKind != JsonValueKind.String ||
                PlacedItem(id.GetString()) is not { } item || !ReadInt(entry, "X", out int x) || !ReadInt(entry, "Y", out int y) ||
                !ReadInt(entry, "Facing", out int facing) || facing is < 0 or > 3 || !ReadInt(entry, "Seat", out int seat) ||
                (item.Id == OfficeFurniture.WorkstationId ? seat <= 0 || seat > lastDesk || !seats.Add(seat) : seat != 0))
                throw new JsonException("Invalid Studio campus preset furniture or seat ID.");

            var size = OfficeFurniture.Size(item.Id);
            if (!ReadInt(entry, "Width", out int width) || (width != 1 && width != size.X) ||
                !ReadInt(entry, "Height", out int height) || (height != 1 && height != size.Y) ||
                !bounds.HasPoint(new(x, y)))
                throw new JsonException("Invalid Studio campus preset furniture size or position.");
            var placement = new OfficePlacement(item.Id, x, y, facing) { Width = width, Height = height };
            var footprint = placement.Footprint;
            if (!bounds.Encloses(footprint)) throw new JsonException("Studio campus preset furniture is outside its layout.");
            var cells = placement.OnFloor ? floor : solid;
            for (int column = x; column < footprint.End.X; column++)
                for (int row = y; row < footprint.End.Y; row++)
                    if (!cells.Add(new(column, row))) throw new JsonException("Overlapping Studio campus preset furniture.");
        }
        return (HouseTier)tier;
    }

    /// <summary>
    /// 购买额外房间
    /// </summary>
    public bool BuyBonusRoom(BonusRoom type) => _gm?.BuyFirstAvailableStudio(type) == true;

    internal static float BaseOfficeRent(HouseTier tier, IEnumerable<BonusRoom> rooms = null) =>
        HouseData.Data[tier].MonthlyRent + BonusRoomRent(rooms);

    private static float BonusRoomRent(IEnumerable<BonusRoom> rooms) => rooms?.Sum(r => BonusRoomData.Data[r].MonthlyRent) ?? 0;

    public void UpdateTotalRent()
    {
        _baseMonthlyRent = ActiveCampusPreset is { } preset
            ? (float)GameManager.CompanyCampusPreset(preset).MonthlyRent + BonusRoomRent(RentedStudios)
            : BaseOfficeRent(CurrentTier, RentedStudios);
    }

    private void RefreshGarageSafety()
    {
        bool fire = HasOfficeFurniture(OfficeFurniture.FireExtinguisherId);
        bool access = HasOfficeFurniture(OfficeFurniture.AccessControlId);
        if (fire || access || _reportedGarageSafety) _gm?.UpdateInsuranceSite("studio", "", fire, access, false);
        _reportedGarageSafety = fire || access;
    }
    private bool _reportedGarageSafety;

    public void PayMonthlyRent()
    {
        _gm.BillStudioRent(TotalMonthlyRent);
    }

    // A context-free query cannot prove that an employee occupies a studio.
    public float GetBonusForSkill(SkillType skillType) => 0;

    public float GetResearchSpeedBonus()
    {
        if (!GameplayInterceptors.Listening("office.research_bonus")) return BaseGetResearchSpeedBonus();
        return (float)GameplayInterceptors.Number("office.research_bonus", new() {  },
            () => BaseGetResearchSpeedBonus(), 0, 100);
    }

    private float BaseGetResearchSpeedBonus()
    {
        return 0;
    }

    public float GetChemistryBonus()
    {
        return 0;
    }

    public float GetFatigueRecoveryBonus()
    {
        if (!GameplayInterceptors.Listening("office.recovery_bonus")) return BaseGetFatigueRecoveryBonus();
        return (float)GameplayInterceptors.Number("office.recovery_bonus", new() {  },
            () => BaseGetFatigueRecoveryBonus(), 0, 100);
    }

    private float BaseGetFatigueRecoveryBonus()
    {
        return 0;
    }

    /// <summary>读档后恢复工位及场地费用</summary>
    public void ReplayHouse(HouseTier tier)
    {
        if (_legacyDesks)
        {
            int previousCapacity = HouseData.Data[tier].Capacity + PurchasedBonusRooms.Sum(r => BonusRoomData.Data[r].Capacity);
            SupplyDesks(System.Math.Max(previousCapacity, _empMgr.Employees.Count));
            _legacyDesks = false;
        }
        _inheritingComputerDesks=false;
        RefreshOffice();
    }

    internal void RefreshNameplates() => LayoutChanged?.Invoke();

    private bool _rosterRefreshPending;
    internal void ScheduleRosterRefresh()
    {
        if (_rosterRefreshPending) return;
        _rosterRefreshPending = true;
        Callable.From(() => {
            _rosterRefreshPending = false;
            RefreshEmployees();
        }).CallDeferred();
    }

    /// <summary>招聘/解雇后更新工位分配</summary>
    public void RefreshEmployees()
    {
        AssignDesks();
        LayoutChanged?.Invoke();
    }
}
