using System;
using System.Collections.Generic;
using System.Linq;


public partial class GameManager
{
    private sealed record IncidentRoom(CampusSpaceFact Room, bool TheftTarget, double Value, int Security,
        double EquipmentDensity, double FireRisk, bool Sprinkler);
    private static bool AtRiskEquipment(string kind) => CampusConstructionProjection.In(kind,
        "debug_terminal build_rack pen_display projector tv printer copier synth devkit debugkit");
    private static bool FireRiskEquipment(string kind) => AtRiskEquipment(kind) || CampusConstructionProjection.In(kind,
        "ups generator network pbx fax phone monitors coffee_machine microwave fridge vending");
    private static bool IncidentSecurityDevice(string kind) => CampusConstructionProjection.In(kind, "lock alarm camera access safe");

    private IEnumerable<(string Socket, ComputerAsset Asset)> IncidentWorkstations(CampusTitle site, CampusSpaceFact room)
    {
        if (_computers == null || room.Use != "Office") yield break;
        for (int number = 1; number <= room.Capacity; number++) {
            string socket = $"site/{site.Id}/{room.Id}/{number}";
            if (InstalledComputer(socket) is {} installed) yield return (socket, installed);
            if (_workDeviceUsers.TryGetValue(socket, out int employee) &&
                _workplace?.People.GetValueOrDefault(employee) is { Approved: true, Home: false }) {
                string personal = AssignedWorkSocket(employee);
                if (InstalledComputer(personal) is {} device) yield return (personal, device);
            }
        }
    }

    private static double IncidentComputerValue(ComputerAsset asset, int month) =>
        asset.Retail * Math.Pow(PC.MonthlyRetention, Math.Max(0, month - asset.Month));

    private static double IncidentComputerAge(ComputerAsset asset, int month) => Math.Clamp(
        (asset.ServiceMonths ?? month - asset.Month) / (12 * OfficeComputerReliability.Config.Value.WearReferenceYears), 0, 1);

    private (IncidentRoom[] Rooms, bool Guard, double Theft, int Security) ConstructionIncidentExposure(CampusTitle site, int month)
    {
        var policy=ConstructionPolicy;
        var occupied = site.Facts.Rooms.Where(site.Usable).ToArray();
        if (occupied.Length == 0) return ([], false, 0, 0);
        var occupiedIds = occupied.Select(r => r.Id).ToHashSet();
        var terminals = site.Layout.Terminals.Where(t => occupiedIds.Contains(t.Space)).ToLookup(t => t.Space);
        bool guard = terminals.Any(group => group.Any(t => t.Kind == "guard"));
        int securityCount = terminals.Sum(group => group.Where(t => IncidentSecurityDevice(t.Kind)).Sum(t => t.Count));
        var rooms = new List<IncidentRoom>();
        foreach (var room in occupied) {
            var placed = terminals[room.Id];
            var computers = IncidentWorkstations(site, room).Select(device => device.Asset).ToArray();
            string prefix = $"t/{room.Id}/";
            var assets = site.Assets.Where(a => a.Key.StartsWith(prefix, StringComparison.Ordinal)).Select(a => a.Value).ToArray();
            bool theftTarget = computers.Length > 0 || assets.Any(a => AtRiskEquipment(a.Spec) && a.Quantity > 0);
            double equipmentCount = assets.Where(a => FireRiskEquipment(a.Spec) &&
                (a.Commissioned ?? a.Month) < month).Sum(a => a.Quantity) + computers.Length;
            if (!theftTarget && equipmentCount == 0) continue;
            double value = assets.Where(a => AtRiskEquipment(a.Spec)).Sum(a => a.Book(month)) +
                computers.Sum(a => IncidentComputerValue(a, month));
            var equipment = assets.Where(a => FireRiskEquipment(a.Spec)).ToArray();
            double equipmentUnits = equipment.Sum(a => a.Quantity) + computers.Length;
            double age = equipmentUnits == 0 ? 0 : (equipment.Sum(a => a.Quantity *
                Math.Clamp((month - (a.Commissioned ?? month)) / (double)Math.Max(1, a.Life), 0, 1)) +
                computers.Sum(a => IncidentComputerAge(a, month))) / equipmentUnits;
            int security = placed.Where(t => IncidentSecurityDevice(t.Kind)).Sum(t => t.Count);
            int protection = placed.Where(t => CampusConstructionProjection.In(t.Kind, "extinguisher exit_sign detector sprinkler"))
                .Sum(t => t.Count) + new[] { "alarm_panel", "fire_door" }.Count(kind => HasSafety(site, room, kind));
            double density = equipmentCount / room.Area;
            double risk = equipmentCount > 0 ? policy.FireProbability(BuildRules.FireRisk, density, age, protection, guard) : 0;
            rooms.Add(new(room, theftTarget, value, security, density, risk, HasSafety(site, room, "sprinkler")));
        }
        var theftTargets = rooms.Where(r => r.TheftTarget).ToArray();
        double expectedFitout = theftTargets.Sum(r => r.Room.Area) * CR.FitoutPerArea * policy.TheftValueReference;
        double theftRisk = theftTargets.Length == 0 ? 0 : policy.TheftProbability(BuildRules.TheftRisk, site.Location,
            theftTargets.Sum(r => r.Value), expectedFitout, securityCount, guard);
        return (rooms.ToArray(), guard, theftRisk, securityCount);
    }

    private void RollConstructionIncidents(CampusTitle site)
    {
        if (GameMonth <= site.Start + 1) return;
        var (rooms, guard, theftRisk, securityCount) = ConstructionIncidentExposure(site, GameMonth);
        var policy = ConstructionPolicy;
        double Roll(string stream) => RivalDraw(MarketRivals.Seed, GameMonth, $"campus/{site.Id}/{stream}", 1000000) / 1000000d;
        if (Roll("theft") < theftRisk) {
            var target = rooms.Where(r => r.TheftTarget).OrderByDescending(r => (r.Value + r.Room.Area * CR.FitoutPerArea) *
                Math.Pow(policy.SecurityRetentionPerUnit, r.Security)).First();
            var reason = Loc.TrF("campus_build.theft_reason", Loc.Tr("campus_build.site." + site.Location),
                target.Value, securityCount, GuardLabel(guard));
            ApplyConstructionIncident(site, target, "theft", reason);
        }
        // The fire draw is independent of inspections and of the campus theft draw.
        foreach (var room in rooms.Where(r => Roll("fire/" + r.Room.Id) < r.FireRisk)) {
            string reason = Loc.TrF("campus_build.fire_reason", Loc.Tr("campus_build.room." + room.Room.Kind), room.EquipmentDensity,
                Loc.Tr("campus_build.item.sprinkler") + " " + (room.Sprinkler ? "✓" : "✗"), GuardLabel(guard));
            ApplyConstructionIncident(site,room,"fire",reason);
        }
    }

    private static string GuardLabel(bool present) => Loc.Tr("campus_build.item.guard")+" "+(present?"✓":"✗");

    private void ApplyConstructionIncident(CampusTitle site,IncidentRoom affected,string kind,string reason)
    {
        var room=affected.Room;
        var terminal=site.Work==0?site.Layout.Terminals.Where(t=>t.Space==room.Id && AtRiskEquipment(t.Kind))
            .OrderBy(t=>t.Kind,StringComparer.Ordinal).ThenBy(t=>t.Tier).FirstOrDefault():null;
        string prefix = terminal == null ? null : Batch($"t/{room.Id}/{terminal.Kind}/{terminal.Tier}");
        double terminalValue = terminal == null ? 0 : site.Assets.Where(a => a.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Sum(a => a.Value.Book(GameMonth)) / terminal.Count;
        var computer = IncidentWorkstations(site, room)
            .OrderByDescending(a => IncidentComputerValue(a.Asset, GameMonth)).ThenBy(a => a.Asset.Id).FirstOrDefault();
        double loss=0;
        string item="cash";
        if (computer.Asset != null && (terminal == null || IncidentComputerValue(computer.Asset, GameMonth) >= terminalValue)) {
            loss = WriteOffIncidentComputer(computer.Socket, computer.Asset);
            item = "computer";
        } else if(terminal!=null) {
            // Remove one physical unit and its carrying value, without demolition cash flows.
            var plan=site.Layout.Copy();
            plan.Terminals.Remove(terminal);
            if(terminal.Count>1)plan.Terminals.Add(terminal with {Count=terminal.Count-1});
            var facts=CampusConstructionProjection.Compile(plan,site.Boundary,BuildRules,CR,_=>true,out _,site.Layout);
            foreach(var key in site.Assets.Keys.Where(k=>k.StartsWith(prefix,StringComparison.Ordinal)).ToArray()) {
                var asset=site.Assets[key];
                double retain=(terminal.Count-1d)/terminal.Count;
                loss+=asset.Book(GameMonth)*(1-retain);
                if(retain==0)site.Assets.Remove(key);
                else site.Assets[key]=asset with {Quantity=asset.Quantity*retain,Cost=asset.Cost*retain};
            }
            site.Layout=plan;site.Facts=facts;item=terminal.Kind;
        } else {
            double amount=Math.Min(Math.Max(0,GovernanceCash),room.Area*CR.FitoutPerArea*BuildRules.LossFraction);
            if(amount>0)PayCampusExpense(amount,"campus_loss",null,out loss);
        }
        var incident=new CampusLoss(GameMonth,site.Id,room.Id,kind,item,loss);
        site.Losses.Add(incident);SyncConstructionFloors(site);
        if (item == "computer") ReportWorkstationLoss(site, room, incident, computer.Asset);
        else ReportConstructionLoss(incident);
        string titleKey=kind=="fire"?"campus_build.incident_fire":"campus_build.incident_theft";
        QueueStudioEvent($"campus/{site.Id}/{GameMonth}/{room.Id}/{kind}",null,Loc.Tr(titleKey),reason,Godot.Colors.IndianRed);
    }

    private double WriteOffIncidentComputer(string key, ComputerAsset computer)
    {
        var socket = Computers.Seats[key];
        socket.Active = null;
        if (socket.Next == null) Computers.Seats.Remove(key);
        double loss = 0;
        if (!computer.Disposed && !computer.Owner.HasValue && computer.Source != "lease") {
            if (computer.CapitalId == 0) loss = computer.Basis;
            else {
                int closed = KernelLastStatement?.Month ?? Kernel.Month;
                loss = Kernel.Finance.Assets.Where(a => a.Owner == computer.CapitalId)
                    .Sum(a => Kernel.Finance.CarryingValue(KernelRules, a, closed));
                Kernel.Finance.RetireEquipment(KernelRules, computer.CapitalId, closed);
            }
        }
        computer.Disposed = true;
        return loss;
    }

    private void ReportWorkstationLoss(CampusTitle site, CampusSpaceFact room, CampusLoss loss, ComputerAsset computer)
    {
        if (!double.IsFinite(loss.Amount) || loss.Amount <= 0 || loss.Amount > 1e12) return;
        decimal amount = decimal.Round((decimal)loss.Amount, 2);
        if (amount == 0) return;
        string eventId = ConstructionInsuranceEventId(loss.Site, loss.Space, loss.Month, loss.Kind);
        string roomId = FormattableString.Invariant($"room/{room.Id}");
        string assetId = FormattableString.Invariant($"{roomId}/computer/{computer.Id}");
        RecordInsuranceIncident(new(eventId, InsuranceCampusId(site.Id), roomId, loss.Month, BusinessDay, loss.Kind,
            InsuredRoomFire(site, room), InsuredRoomSecurity(room), false,
            [new(eventId + "/direct", assetId, "computer", amount, 0, eventId + "/estate")]));
    }

}
