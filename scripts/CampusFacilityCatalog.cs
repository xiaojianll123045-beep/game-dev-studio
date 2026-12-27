using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record CampusFacility(string Id, CampusUse Use, float Width, float Back, float Front, int MaxFixtures = int.MaxValue)
{
    internal string ArtId { get; } = "facility/" + Id;
    internal string Name => Loc.Tr("campus.facility." + Id);
}

internal static class CampusFacilityCatalog
{
    // Bounds include chairs, rails and overhanging equipment. IDs are part of the save/blueprint format.
    internal static readonly CampusFacility[] All = [
        new("garage_desk", CampusUse.Office, 1.44f, .50f, .87f),
        new("open_studio", CampusUse.Office, 1.60f, .49f, .87f),
        new("quiet_code", CampusUse.Office, 1.58f, .52f, .87f),
        new("legal_wing", CampusUse.Office, 1.60f, .49f, .87f),
        new("war_room", CampusUse.Collaboration, 1.64f, .54f, .77f, 2),
        new("review_board", CampusUse.Collaboration, 1.66f, .42f, .38f, 2),
        new("atrium", CampusUse.Collaboration, 1.70f, .69f, .69f, 1),
        new("scope_lab", CampusUse.Lab, 1.56f, .49f, .49f),
        new("mocap_stage", CampusUse.Lab, 1.72f, .72f, .72f, 1),
        new("thermal_chamber", CampusUse.Lab, 1.42f, .53f, .63f),
        new("eda_suite", CampusUse.Lab, 1.52f, .53f, .53f),
        new("materials_pilot", CampusUse.Lab, 1.60f, .54f, .54f),
        new("canteen", CampusUse.Amenity, 1.62f, .52f, .54f, 3),
        new("coffee_bar", CampusUse.Amenity, 1.50f, .49f, .53f, 2),
        new("gym", CampusUse.Amenity, 1.57f, .52f, .57f, 4),
        new("daycare", CampusUse.Amenity, 1.66f, .62f, .64f, 2),
        new("central_green", CampusUse.Amenity, 1.76f, .72f, .72f, 3),
        new("shuttle_stop", CampusUse.Amenity, 1.76f, .60f, .64f, 1)
    ];
    private static readonly Dictionary<string, CampusFacility> ById = All.ToDictionary(item => item.Id, StringComparer.Ordinal);
    private static readonly Dictionary<string, CampusFacility> ByArtId = All.ToDictionary(item => item.ArtId, StringComparer.Ordinal);
    internal static CampusFacility FindArt(string art) => art == null ? null : ByArtId.GetValueOrDefault(art);
    internal static CampusFacility Find(string id) => id == null ? null : ById.GetValueOrDefault(id);
    internal static bool CanUse(CampusRoom room, CampusFacilityAccess access) => room.FacilityId == null ||
        Find(room.FacilityId)?.Use == room.Use && access.Allows(room.FacilityId);
    internal static string RoomName(string id, CampusUse use) => Find(id)?.Name ?? Loc.Tr("campus." + use);

    internal static List<CampusProp> Fixtures(CampusFacility facility, CampusRoom room, int ordinal, CampusRules rules)
    {
        var candidates = new List<CampusProp>();
        int count = Math.Clamp(room.Capacity(rules), 1, facility.MaxFixtures);
        int cols = Math.Max(1, (int)(room.Width / (facility.Width + .18f)));
        // Reserve a clear approach along the corridor even on the 3 × 2 desk tool footprint.
        const float rearGap = .11f, doorGap = .46f;
        float usableDepth = room.Depth - rearGap - doorGap;
        int rows = (int)((usableDepth + .16f) / (facility.Back + facility.Front + .16f));
        var empty = new CampusInterior();
        bool south = room.Z >= rules.FloorDepth - rules.RoomDepth;
        var polygon = CampusFootprint.Boundary(room);
        for (int row = 0; row < rows; row++) {
            for (int col = 0; col < cols; col++) {
                float x = room.X + (col + .5f) * room.Width / cols;
                float depth = rearGap + (row + .5f) * usableDepth / rows + (facility.Back - facility.Front) / 2;
                float z = room.Z + (south ? room.Depth - depth : depth);
                var fixture = new CampusProp("", x, z, south ? 180 : 0) { VisualId = facility.ArtId };
                if (CampusFootprint.Contains(polygon, new(x, z)) && CampusLayoutAccess.FitsPiece(rules, empty, fixture, [], rooms: [room]))
                    candidates.Add(fixture);
            }
        }
        int n = Math.Min(count, candidates.Count);
        var fixtures = new List<CampusProp>(n);
        for (int i = 0; i < n; i++) {
            var fixture = candidates[(2 * i + 1) * candidates.Count / (2 * n)];
            fixtures.Add(fixture with { Kind = $"{room.Use}/{ordinal}/{i}" });
        }
        return fixtures;
    }
}

public partial class GameManager
{
    private string _campusFacility;

    private CampusFacilityAccess FacilityAccess {
        get {
            var world = WorldTechnology;
            return new(world.IsAvailable(CampusFacilityAccess.GeometryTech), world.IsAvailable(CampusFacilityAccess.PackagingTech),
                world.IsAvailable(CampusFacilityAccess.EdaTech));
        }
    }

    private CampusFacility SelectedFacility(CampusUse use)
    {
        if (_campusFacility == null) return CampusFacilityCatalog.All.First(f => f.Use == use);
        var chosen = CampusFacilityCatalog.Find(_campusFacility);
        return chosen?.Use == use ? chosen : null;
    }

    private string FacilityLockReason(string id)
    {
        var tech = CampusFacilityAccess.RequiredTechnology(id);
        if (tech == null || WorldTechnology.IsAvailable(tech)) return null;
        string requirement = tech switch {
            CampusFacilityAccess.GeometryTech => Loc.Tr("industry.tech.proposal.geometry"),
            CampusFacilityAccess.PackagingTech => Loc.Tr("industry.tech.proposal.packaging"),
            CampusFacilityAccess.EdaTech => CText("facility.tech.eda"),
            _ => throw new InvalidOperationException(tech)
        };
        return Loc.TrF("campus.facility.requires", requirement);
    }

    private string FacilityOrigin(string tech)
    {
        var origin = WorldTechnology.FirstEvidence(tech);
        if (origin?.Kind == WorldTechEvidenceKind.Snapshot) return CText("facility.snapshot");
        if (origin?.Kind == WorldTechEvidenceKind.Legacy) return CText("facility.legacy");
        if (origin?.Kind != WorldTechEvidenceKind.Actual || origin.Month is not int month) return null;
        string company = origin.CompanyId == PlayerTechCompany ? Founder.CompanyName :
            _competitor?.Studios.Find(s => RivalTechCompany(s.Name) == origin.CompanyId)?.Name ??
            ReplayStreams?.StudioKeys.FirstOrDefault(pair => "studio/" + pair.Value == origin.CompanyId).Key ?? origin.CompanyId;
        string date = Loc.TrF("industry.date", CalendarYearAt(month), month % 12 + 1);
        return Loc.TrF("campus.facility.discovered", company, date);
    }

    private void AddCampusFacilityPicker(Container row)
    {
        var picker = new OptionButton { Name = "CampusFacilityPicker", FitToLongestItem = false, ClipText = true, CustomMinimumSize = new(190, 0) };
        Theme.StyleOptionButton(picker);
        var facilities = CampusFacilityCatalog.All.Where(f => f.Use == _campusUse).ToArray();
        var details = new List<string>();
        foreach (var facility in facilities) {
            string reason = FacilityLockReason(facility.Id);
            string tech = CampusFacilityAccess.RequiredTechnology(facility.Id);
            string detail = reason ?? (tech == null ? null : FacilityOrigin(tech));
            string label = detail == null ? facility.Name : $"{facility.Name} · {detail}";
            picker.AddItem(label);
            int index = picker.ItemCount - 1;
            picker.SetItemDisabled(index, reason != null);
            if (detail != null) {
                picker.SetItemTooltip(index, label);
                details.Add(label);
            }
        }
        picker.Select(Array.IndexOf(facilities, SelectedFacility(_campusUse)));
        picker.AccessibilityDescription = picker.TooltipText = string.Join("\n", details);
        picker.ItemSelected += index => {
            var facility = facilities[(int)index];
            _campusFacility = facility.Id;
            if (FacilityLockReason(facility.Id) is {} reason) { Feedback(false, reason); return; }
            if (_campusTool != "polygon") _campusTool = "zone";
            CampusChanged();
        };
        row.AddChild(picker);
        StudioSurfaces.ButtonSkin(picker);
    }

    private bool CanPlaceFacility(CampusRoom room)
    {
        if (room.FacilityId == null) return true; // Existing saves and generic presets use the original room fixtures.
        return CampusFacilityCatalog.CanUse(room, FacilityAccess) &&
            CampusFacilityCatalog.Fixtures(CampusFacilityCatalog.Find(room.FacilityId), room, 0, CR).Count > 0;
    }
}
