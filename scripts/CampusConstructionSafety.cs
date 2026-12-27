using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static bool HasSafety(CampusTitle s,CampusSpaceFact room,string key) {
        if(key=="alarm_panel") {int b=s.Facts.Floors.First(f=>f.Id==room.Level).Building;
            return s.Facts.Floors.Where(f=>f.Building==b).Any(f=>s.Facts.Rooms.Any(r=>r.Level==f.Id&&r.Systems.Contains(key)));}
        return room.Systems.Contains(key);
    }
    private void InspectConstruction(CampusTitle site) {
        if(!site.Available)return;
        int nextYearMonth = GameMonth + 12 - GameMonth%12;
        int nextYear = CalendarYearAt(nextYearMonth);
        if (nextYearMonth-GameMonth==6 && !site.FireAnnouncements.Contains(nextYear)) {
            var additional = BuildRules.Requirements(nextYear,site.Location).Except(BuildRules.Requirements(IndustryYear,site.Location)).ToArray();
            if (additional.Length>0 && site.Facts.Rooms.Any(r=>r.Staffed)) {
                site.FireAnnouncements=[..site.FireAnnouncements,nextYear];
                QueueStudioEvent($"campus/fire/{site.Id}/{nextYear}",null,Loc.Tr("campus_build.action.fit_fire_site"),
                    FireAnnouncement(site,nextYear),Godot.Colors.Goldenrod);
            }
        }
        var required=BuildRules.Requirements(IndustryYear,site.Location);
        foreach(var room in site.Facts.Rooms.Where(r=>r.Staffed&&!site.PrivateRoom(r)&&!site.UnderWork(r))) {
            var missing=required.Where(k=>!HasSafety(site,room,k)).ToArray();
            var prior=site.Notices.Find(n=>n.Space==room.Id);
            if(missing.Length==0) {if(prior!=null)site.Notices.Remove(prior);continue;}
            string rule=string.Join(",",missing);
            if(prior==null || !prior.Rule.Split(',').Intersect(missing).Any()) {
                if(prior!=null)site.Notices.Remove(prior);
                site.Notices.Add(new(room.Id,rule,GameMonth,GameMonth+BuildRules.Grace,BuildRules.Fine));
                continue;
            }
            if(!prior.Enforced && GameMonth>prior.Due) {
                AccrueConstruction(prior.Fine,"campus_fire_fine");
                prior=prior with {Enforced=true};
            }
            int noticeIndex=site.Notices.FindIndex(n=>n.Space==room.Id);
            site.Notices[noticeIndex]=prior with {Rule=rule};
        }
        site.FireCheckedMonth=GameMonth;
        site.ImmediateFireClosure = true;
        site.RefreshAccess();
    }

    private static string FireAnnouncement(CampusTitle site,int year) => Loc.TrF("campus_build.fire_announcement",site.Id,year,
        string.Join(", ",BuildRules.Requirements(year,site.Location).Except(BuildRules.Requirements(year-1,site.Location)).Select(k=>Loc.Tr("campus_build.item."+k))));

    private bool ManagesFire(CampusTitle site) => site.Available &&
        site.Tier == (int)CampusTier.AUTO_ARCHITECT && site.Management.Fire;

    private IEnumerable<CampusOpening> ManagedFireDoors(CampusTitle site)
    {
        if (!BuildRules.Requirements(IndustryYear, site.Location).Contains("fire_door")) yield break;
        var lockedRooms = site.Facts.Rooms.Where(r => site.PrivateRoom(r) ||
            site.Rentals.Any(lease => lease.Room == r.Id || lease.Room == 0 && lease.Level == r.Level))
            .Select(r => r.Id).ToHashSet();
        var covered = new HashSet<int>();
        foreach (var room in site.Facts.Rooms) {
            if (!room.Staffed || lockedRooms.Contains(room.Id) || covered.Contains(room.Id) || HasSafety(site, room, "fire_door")) continue;
            var door = site.Layout.Openings.FirstOrDefault(e => (e.From == room.Id || e.To == room.Id) &&
                CampusConstructionProjection.In(e.Kind, CampusConstructionProjection.Doors) &&
                !lockedRooms.Contains(e.From) && !lockedRooms.Contains(e.To));
            if (door == null) continue;
            covered.Add(door.From);
            covered.Add(door.To);
            yield return door;
        }
    }

    private static string ManagedFireDoorKey(CampusTitle site) => $"campus/fire-door/{site.Id}";

    private void QueueManagedFireDoors(CampusTitle site) => QueueManagedFireDoorApproval(site);

    private void QueueManagedFireDoorApproval(CampusTitle site)
    {
        string key = ManagedFireDoorKey(site);
        bool Pending() => ManagesFire(site) && Estate.Sites().Contains(site) &&
            ManagedFireDoors(site).Any();
        if (!Pending()) return;
        string title = Loc.TrF("campus_build.lot_option", site.Id, Loc.Tr("campus_build.action.change_door_type"));
        QueueStudioEvent(key, Pending, title, Loc.Tr("campus_build.confirm_fire_doors"), Godot.Colors.Goldenrod,
            new StudioEventOption(Loc.Tr("campus_build.action.check_quote"), () => {
                OpenManagedFireDoorQuote(site, title);
                return false; // Opening or canceling a quote leaves the task available.
            }, () => site.Work == 0));
    }

    private void OpenManagedFireDoorQuote(CampusTitle site, string title)
    {
        try {
            var expected = site.Layout;
            var doors = ManagedFireDoors(site).ToArray();
            if (!ManagesFire(site) || doors.Length == 0) throw new CampusPlanError("changed");
            var draft = expected.Copy();
            foreach (var door in doors) ChangeConstructionDoorType(draft, door, "fire_door");
            var quote = ConstructionQuoteLabel(site, expected, draft);
            string details = Loc.Tr("campus_build.confirm_fire_doors") + "\n" +
                string.Join(", ", doors.Select(door => Loc.TrF("campus_build.opening_option", door.Id, Loc.Tr("campus_build.item.fire_door")))) +
                "\n" + quote;
            var dialog = new Godot.ConfirmationDialog { Name = "ManagedFireDoorQuote", Title = title, DialogText = details,
                OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel") };
            AddChild(dialog);
            dialog.Canceled += dialog.QueueFree;
            int quotedMonth = GameMonth;
            dialog.Confirmed += () => {
                dialog.QueueFree();
                try {
                    if (GameMonth != quotedMonth || !ManagesFire(site) || site.Work != 0 ||
                        !ReferenceEquals(site.Layout, expected) ||
                        !doors.SequenceEqual(ManagedFireDoors(site)))
                        throw new CampusPlanError("changed");
                    double cost = SubmitConstructionCore(site, expected, draft, false, null, null, out _, out _, managed: true);
                    RemoveStudioEvent(ManagedFireDoorKey(site));
                    if (_openStudioEvent?.Key == ManagedFireDoorKey(site)) CloseStudioEventDetail();
                    ShowToast(title, Loc.TrF("campus_build.saved_cost", CText("saved"), cost), Godot.Colors.Teal);
                }
                catch (CampusPlanError error) { ShowToast(title, BuildReason(error), Godot.Colors.IndianRed); }
            };
            dialog.PopupCentered();
        }
        catch (CampusPlanError error) { ShowToast(title, BuildReason(error), Godot.Colors.IndianRed); }
    }

    internal static void AddTerminal(CampusBuildPlan draft,int space,string kind,int tier=0,int count=1,CampusPoint? at=null) {
        int i=draft.Terminals.FindIndex(t=>t.Space==space&&t.Kind==kind&&t.Tier==tier);
        if(i<0)draft.Terminals.Add(new(space,kind,tier,count){At=at});else draft.Terminals[i]=draft.Terminals[i] with{At=at??draft.Terminals[i].At,Count=checked(draft.Terminals[i].Count+count)};
    }
    internal static void MakeSafe(CampusBuildPlan draft,int id,IEnumerable<string> missing,bool replaceDoor=false) {
        foreach(string kind in missing) {
            if(kind=="fire_door") {
                if(!replaceDoor || draft.Openings.Any(e=>(e.From==id||e.To==id)&&e.Kind==kind))continue;
                int edge=draft.Openings.FindIndex(e=>(e.From==id||e.To==id)&&CampusConstructionProjection.In(e.Kind,CampusConstructionProjection.Doors));
                if(edge>=0)draft.Openings[edge]=draft.Openings[edge] with{Kind="fire_door"};
            } else if(!draft.Terminals.Any(t=>t.Space==id&&t.Kind==kind))AddTerminal(draft,id,kind);
        }
    }
    internal static void FitConstructionFire(CampusBuildPlan draft, CampusBuildRules rules, int year, string location, int? level, bool replaceDoors)
    {
        var required = rules.Requirements(year, location);
        var buildings = draft.Levels.ToDictionary(f => f.Id, f => f.Building);
        foreach (var room in draft.Spaces.Where(r => (level == null || r.Level == level) && rules.Rooms[r.Kind].Staffed)) {
            var missing = required.Where(kind => (kind != "alarm_panel" ||
                !draft.Terminals.Any(t => t.Kind == kind && draft.Spaces.Any(r => r.Id == t.Space && buildings[r.Level] == buildings[room.Level]))));
            MakeSafe(draft, room.Id, missing.ToArray(),replaceDoors);
        }
    }

}
