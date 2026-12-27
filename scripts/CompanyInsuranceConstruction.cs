using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static readonly string[] InsuranceFireSystems = ["extinguisher", "fire_lane", "alarm_panel", "exit_sign", "detector", "sprinkler", "fire_door"];
    private static readonly string[] InsuranceSecuritySystems = ["lock", "alarm", "camera", "access", "safe", "guard"];
    private static bool InsuredRoomFire(CampusTitle site, CampusSpaceFact room) => InsuranceFireSystems.Any(key => HasSafety(site, room, key));
    private static bool InsuredRoomSecurity(CampusSpaceFact room) => room.Systems.Any(InsuranceSecuritySystems.Contains);
    private static string InsuranceCampusId(int id) => FormattableString.Invariant($"campus/{id}");
    internal static string ConstructionInsuranceEventId(int site, int space, int month, string peril) =>
        FormattableString.Invariant($"campus/{site}/room/{space}/month/{month}/{peril}");

    partial void AddConstructionInsuranceSites(Dictionary<string, InsuranceSite> sites)
    {
        if (!HasIndustryCampaign || Estate.Construction == null) return;
        foreach (var site in Estate.Sites().Where(s => s.Available))
        {
            string id = InsuranceCampusId(site.Id);
            sites[id] = new(id, Loc.TrF("insurance.site.campus", CampusRegionName(site.Region), CampusOwnerName(site.Division), site.Id),
                site.Facts.Rooms.Any(r => InsuredRoomFire(site, r)), site.Facts.Rooms.Any(InsuredRoomSecurity), site.Notices.Count != 0,
                InsuranceSafeguards(site), InsuranceExpiredRules(site), site.Region,
                (decimal)site.HeldAssets().Where(a => !AtRiskEquipment(a.Spec)).Sum(a => a.Book(GameMonth)),
                (decimal)site.HeldAssets().Where(a => AtRiskEquipment(a.Spec)).Sum(a => a.Book(GameMonth)),
                (decimal)ConstructionIncidentExposure(site, GameMonth).Theft);
        }
    }

    partial void ReportConstructionLoss(CampusLoss loss)
    {
        if (!double.IsFinite(loss.Amount) || loss.Amount <= 0 || loss.Amount > 1e12) return;
        decimal amount = decimal.Round((decimal)loss.Amount, 2);
        if (amount == 0) return;
        var site = Estate.Sites().First(s => s.Id == loss.Site);
        var room = site.Facts.Rooms.First(r => r.Id == loss.Space);
        string eventId = ConstructionInsuranceEventId(loss.Site, loss.Space, loss.Month, loss.Kind);
        string roomId = FormattableString.Invariant($"room/{loss.Space}");
        string kind = loss.Asset switch { "cash" => "cash", "debug_terminal" or "build_rack" or "pen_display" or "devkit" or "debugkit" => "computer", _ => "property" };
        // §8 already debited cash or removed the terminal at carrying value. A notice alone
        // does not establish a monetary amount of aggravation or prove deliberate causation.
        bool recorded = RecordInsuranceIncident(new(eventId, InsuranceCampusId(loss.Site), roomId, loss.Month, BusinessDay, loss.Kind,
            InsuredRoomFire(site, room), InsuredRoomSecurity(room), false,
            [new(eventId + "/direct", roomId + "/" + loss.Asset, kind, amount, 0, eventId + "/estate")]));
        if (recorded && loss.Kind == "fire" && !InsuredRoomFire(site, room))
            Industry.PendingFireMitigation.TryAdd(eventId, new(site.Id, room.Id));
    }
}
