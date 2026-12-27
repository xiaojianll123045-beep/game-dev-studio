using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record RoomAttendance(ClimateSpace Space, Employee[] Staff, int Group, (string Owner,int Count)[] Cohorts, int GroupAbsent)
    {
        internal int Present => Staff.Count(e => e.SickDays <= 0) + Group - GroupAbsent;
    }
    private sealed record RoomLoad(ClimateSpace Space, int Present, double Free, double DegreesPerKwh, double Heat, double Cold,
        ThermalEquipment LocalHeat, ThermalEquipment LocalCold, ThermalEquipment HeatEnd, ThermalEquipment Outlet, ThermalEquipment Damper, double RunHours, bool HeatTerminalOff, bool CoolTerminalOff);
    private sealed record RoomTemperature(ClimateRoomReading Reading, double Heat, double Cold);
    private static double BoundEnergy(ThermalEquipment eq, ClimateSpace room, double hours) => eq == null ? 0 :
        Math.Min(eq.Kw, room.Area * HeatRules.MaxKwPerArea) * hours;
    private static double TerminalFraction(ThermalEquipment end) => end?.Efficiency ?? HeatRules.BareTerminal;

    private static bool ClimateExteriorWall(CampusPoint[] room, CampusPoint[] envelope) =>
        CampusBoundary.Edges(room).Any(edge => CampusFootprint.Shared(edge.A, edge.B, envelope).Any());

    private void RunClimateBuilding(ClimateSpace[] spaces, ClimateAsset[] assets, ILookup<ClimateSeat,Employee> people,
        ILookup<ClimateSeat,(string Owner,int Count)> groups, ThermalPeriod p, int day)
    {
        string region = spaces[0].Floor.Region;
        var bill = p.CampusUsage(ClimateCampus(spaces[0]), region);
        var attendance = spaces.Select(s => {
            var cohorts = groups[s.Seat].ToArray();
            int aggregate = cohorts.Sum(c => c.Count);
            return new RoomAttendance(s, people[s.Seat].ToArray(), aggregate, cohorts, GroupAlreadySick(s.Id, aggregate, day));
        }).ToArray();
        var installed = assets.ToDictionary(a => (a.Room, ThermalData.Equipment[a.Item].Group), a => ThermalData.Equipment[a.Item]);
        double outside = Weather(region, p.Service).At(day - _calendar.Start(p.Service));
        bool windowWeather = outside >= HeatRules.Low && outside <= HeatRules.High;
        var airTerminals = spaces[0].Seat.Floor < 0 ? OperatingCampusAirTerminals(spaces[0]) : null;
        var readings = SolveClimateDay(spaces, installed, attendance.ToDictionary(a => a.Space.Id, a => a.Present),
            spaces.ToDictionary(s => s.Id, s => (HeatBook.Rooms.GetValueOrDefault(s.Id) is { } prior ? prior.NightAir ?? prior.Air : HeatRules.Initial)), p.Service,
            outside, bill,
            assets.Where(a => a.Stopped).Select(a => (a.Room, ThermalData.Equipment[a.Item].Group)).ToHashSet());
        foreach (var a in attendance)
        {
            int room = a.Space.Id;
            var temperature = readings[room];
            var reading = temperature.Reading;
            HeatBook.Rooms[room] = reading;
            // Preserve legacy room behaviour. Surveyed rooms model outdoor and filtered air separately.
            bool opensWindow = a.Space.OpensWindow && a.Space.Id != 1 && a.Space.Facility is not ("garage_desk" or "garage" or "server");
            double airRisk = a.Space.Seat.Floor < 0 ? CampusAirSickRisk(CampusAirQuality(a.Space.Area, a.Present,
                opensWindow && windowWeather, CampusRoomCleanAir(airTerminals, a.Space.Seat.Ordinal)).CleanAir) : 0;
            Expose(a, p, reading, day, airRisk);
            reading.People -= reading.SickStarts;
            if (!p.Rooms.TryGetValue(room, out var row)) p.Rooms[room] = row = new();
            row.Days++; row.AirSum += reading.Air; row.HeatKwh += temperature.Heat; row.ColdKwh += temperature.Cold;
            row.StaffStressDays += reading.People * reading.Stress; row.SickStarts += reading.SickStarts;
        }
    }

    private Dictionary<int,RoomTemperature> SolveClimateDay(ClimateSpace[] spaces,
        Dictionary<(int Room, string Group), ThermalEquipment> installed, Dictionary<int,int> people,
        Dictionary<int,double> previous, int month, double outside, ClimateUsage bill, IReadOnlySet<(int Room,string Group)> stopped)
    {
        int length = _calendar.MonthLength(month);
        foreach (var eq in installed.Values)
        {
            double maintenance = eq.Maintenance / length;
            if (eq.Group is "cool" or "vent" or "damper") bill.Cooling += maintenance;
            else bill.Maintenance += maintenance;
        }
        var working = SolveClimatePhase(spaces, installed, stopped, people, previous, month, outside, bill, false);
        var night = SolveClimatePhase(spaces, installed, stopped, people,
            working.ToDictionary(x => x.Key, x => x.Value.Reading.Air), month, outside, bill, true);
        foreach (var (id, day) in working.ToArray())
        {
            day.Reading.NightAir = night[id].Reading.Air;
            working[id] = day with { Heat = day.Heat + night[id].Heat, Cold = day.Cold + night[id].Cold };
        }
        return working;
    }

    private Dictionary<int,RoomTemperature> SolveClimatePhase(ClimateSpace[] spaces,
        Dictionary<(int Room,string Group), ThermalEquipment> installed, IReadOnlySet<(int Room,string Group)> stopped,
        Dictionary<int,int> people, Dictionary<int,double> previous, int month, double outside, ClimateUsage bill, bool night)
    {
        string region = spaces[0].Floor.Region;
        var zone = ThermalData.Regions[region];
        var rules = HeatRules;
        double hours = night ? rules.Hours - rules.OperatingHours : rules.OperatingHours;
        ThermalEquipment EquipmentAt(int room, string group) => stopped.Contains((room, group)) ? null : installed.GetValueOrDefault((room, group));
        var centralHeat = EquipmentAt(0, "heat");
        var centralCool = EquipmentAt(0, "cool");
        double electricPrice = zone.Electricity;
        ReadClimateEnergyPrice(region, month, ref electricPrice);
        double fuelMultiplier = (double)(EconomyServiceRegion(region, month)?.Next.EnergyPriceMultiplier ?? 1);

        var loads = new List<RoomLoad>(spaces.Length);
        foreach (var s in spaces)
        {
            int present = night ? 0 : people[s.Id];
            var schedule = ClimateScheduleFor(s);
            double runHours = night && schedule == ClimateSchedule.WorkHours ? 0 : hours;
            var shell = ClimateShell(s);
            double k = rules.ConductancePerArea * s.Area * shell.Insulation *
                (rules.WallShare * shell.Wall + rules.WindowShare * shell.Window + rules.RoofShare * shell.Roof);
            bool ventilate = s.OpensWindow && s.Id != 1 && s.Facility is not ("garage_desk" or "garage" or "server") && outside >= rules.Low && outside <= rules.High;
            if (ventilate) k += rules.NaturalVentilationConductancePerArea * s.Area;
            double memory = Math.Exp(-hours * k / (rules.CapacityPerArea * s.Area));
            double response = (1 - memory) / (hours * k);
            double free = outside + (previous[s.Id] - outside) * memory + present * rules.StaffGainKw * hours * response;
            double setback = night && schedule == ClimateSchedule.NightSetback ? rules.NightSetbackDegrees : 0;
            ThermalEquipment At(string group) => EquipmentAt(s.Id, group);
            var targets = ClimateTargets(s.Id);
            loads.Add(new(s, present, free, response, ventilate ? 0 : Math.Max(0, targets.Winter - setback - free) / response,
                ventilate && free <= rules.High ? 0 : Math.Max(0, free - targets.Summer - setback) / response, At("heat"), At("cool"), At("emitter"), At("vent"), At("damper"), runHours,
                stopped.Contains((s.Id, "emitter")), stopped.Contains((s.Id, "vent")) || stopped.Contains((s.Id, "damper"))));
        }
        double HeatRequest(RoomLoad l) => l.LocalHeat == null && l.HeatEnd?.Energy != "electric" && !l.HeatTerminalOff ?
            Math.Min(l.Heat, (l.HeatEnd?.Kw ?? l.Space.Area * rules.MaxKwPerArea) * l.RunHours * TerminalFraction(l.HeatEnd)) : 0;
        double ColdRequest(RoomLoad l) => l.LocalCold == null && !l.CoolTerminalOff ? Math.Min(l.Cold,
            (l.Outlet?.Kw ?? l.Space.Area * rules.MaxKwPerArea) * l.RunHours * Math.Min(1,TerminalFraction(l.Outlet) * (l.Damper?.Efficiency ?? 1))) : 0;
        double PlantShare(ThermalEquipment plant, double total) => plant == null || total <= 0 ? 0 : Math.Min(1, plant.Kw * hours / total);
        double heatShare = PlantShare(centralHeat, loads.Sum(HeatRequest));
        double coolShare = PlantShare(centralCool, loads.Sum(ColdRequest));
        var result = new Dictionary<int,RoomTemperature>();
        foreach (var l in loads)
        {
            var s = l.Space;
            var source = l.LocalHeat ?? (l.HeatEnd?.Energy == "electric" ? l.HeatEnd : centralHeat);
            double heat = source == centralHeat ? HeatRequest(l) * heatShare : Math.Min(l.Heat, BoundEnergy(source,s,l.RunHours));
            var cooler = l.LocalCold ?? centralCool;
            double cold = cooler == centralCool ? ColdRequest(l) * coolShare : Math.Min(l.Cold, BoundEnergy(cooler,s,l.RunHours));
            bool fan = cooler?.Relief > 0;
            double air = l.Free + (heat - (fan ? 0 : cold)) * l.DegreesPerKwh;
            double relief = fan && cold > 0 ? Math.Min(cooler.Relief * (cooler.Id == "evaporative" ? zone.Dryness : 1),
                cooler.Relief * rules.ReliefPerSeat / Math.Max(1, l.Present)) : 0;
            double felt = air > rules.High ? Math.Max(rules.High, air - relief) : air;
            if (!night && l.Present > 0 && outside < rules.CoatBelow && felt < rules.Low)
                felt = Math.Min(rules.Low, felt + rules.CoatReliefDegrees);
            double deviation = Math.Max(0, Math.Max(rules.Low - felt, felt - rules.High));
            double density = Math.Min(rules.MaxCrowd, l.Present * rules.AreaPerPerson / s.Area);
            double stress = Math.Min(1, deviation / rules.StressDegrees * (1 + density * rules.CrowdWeight));
            var reading = new ClimateRoomReading { Air = air, Felt = felt, Stress = stress, People = l.Present };
            result.Add(s.Id, new(reading, heat, fan ? 0 : cold));
            bill.DeliveredHeat += heat;
            if (!fan) bill.DeliveredCold += cold;
            Meter(source, heat);
            Meter(cooler, cold);
        }
        return result;

        void Meter(ThermalEquipment eq, double energy)
        {
            if (eq == null || energy <= 0) return;
            double input = energy / eq.Efficiency;
            switch (eq.Energy)
            {
                case "district": bill.DistrictKwh += input; bill.Heating += input * eq.UnitRate; break;
                case "electric": bill.Kwh += input; bill.Electricity += input * electricPrice * eq.UnitRate; break;
                default: bill.FuelKwh += input; bill.FuelCost += input * eq.UnitRate * fuelMultiplier; break;
            }
        }
    }

    private int CurrentGroupSick(int room, int count, int day) => HeatBook.GroupSickUntil.TryGetValue(room, out var absences) ?
        Math.Min(count, absences.Where(pair => pair.Key >= day).Sum(pair => pair.Value)) : 0;

    private int GroupAlreadySick(int room, int count, int day)
    {
        if (!HeatBook.GroupSickUntil.TryGetValue(room, out var ends)) return 0;
        foreach (int end in ends.Keys.Where(end => end < day).ToArray()) ends.Remove(end);
        if (ends.Count == 0) HeatBook.GroupSickUntil.Remove(room);
        return Math.Min(count, ends.Values.Sum());
    }
    private static void PruneClimateHistory(Dictionary<int,List<ClimateDailyExposure>> history, int day)
    {
        int cutoff = day - HeatRules.SickExposureDays;
        foreach (var (id, exposures) in history.ToArray())
        {
            exposures.RemoveAll(sample => sample.Day <= cutoff);
            if (exposures.Count == 0) history.Remove(id);
        }
    }

    private static double ClimateSickRisk(Dictionary<int,List<ClimateDailyExposure>> history, int id, int day, double stress)
    {
        if (stress > 0)
        {
            if (!history.TryGetValue(id, out var samples)) history.Add(id, samples = new());
            samples.Add(new(day, stress));
        }
        if (!history.TryGetValue(id, out var exposures) || exposures.Count < 2) return 0;
        return HeatRules.SickChance * Math.Min(1, exposures.Sum(sample => sample.Stress) / HeatRules.SickExposureDays);
    }

    internal static double ThermalSatisfactionExposure(double stress)
    {
        var rules = HeatRules;
        double severe = Math.Max(0, stress - rules.SatisfactionStressThreshold) / (1 - rules.SatisfactionStressThreshold);
        return stress * rules.MildSatisfactionExposureWeight + severe * (1 - rules.MildSatisfactionExposureWeight);
    }

    private void Expose(RoomAttendance load, ThermalPeriod p, ClimateRoomReading r, int day, double airRisk)
    {
        var rules = HeatRules;
        ulong seed = Industry.Replay.DomainSeed("campus.climate/illness");
        foreach (var e in load.Staff)
        {
            if (e.IsFounder) continue;
            if (e.SickDays > 0) continue;
            double risk = CombinedRoomSickRisk(ClimateSickRisk(HeatBook.StaffHeatHistory, e.Id, day, r.Stress), airRisk);
            ulong draw = IndustryReplayState.Mix(seed ^ ((ulong)(uint)day << 32) ^ (uint)e.Id);
            if ((draw >> 11) * (1.0 / 9007199254740992.0) < risk)
            {
                e.SickDays = rules.SickMinDays + (int)(IndustryReplayState.Mix(draw) % (uint)(rules.SickMaxDays - rules.SickMinDays + 1));
                HeatBook.SickUntil[e.Id] = day + e.SickDays - 1;
                p.SickAttendance[e.Id] = p.SickAttendance.GetValueOrDefault(e.Id) + 1;
                p.SickStarts[e.Id] = p.SickStarts.GetValueOrDefault(e.Id) + 1;
                r.SickStarts++;
            }
            else if (r.Stress > 0)
            {
                p.Exposure[e.Id] = p.Exposure.GetValueOrDefault(e.Id) + r.Stress;
                double exposure = ThermalSatisfactionExposure(r.Stress);
                p.SatisfactionExposure[e.Id] = p.SatisfactionExposure.GetValueOrDefault(e.Id) + exposure;
            }
        }
        if (load.Group <= 0) return;
        int present = load.Group - load.GroupAbsent;
        int cases = 0;
        double groupRisk = present > 0 ? CombinedRoomSickRisk(ClimateSickRisk(HeatBook.GroupHeatHistory, load.Space.Id, day, r.Stress), airRisk) : 0;
        if (groupRisk > 0)
        {
            // One systematic sample per cohort bounds rounding error without iterating anonymous people.
            var rng = ClimateRandom(FormattableString.Invariant($"cohort/{load.Space.Id}/{day}"));
            cases = Math.Min(present, (int)Math.Floor(present * groupRisk + rng.NextDouble()));
            if (cases > 0)
            {
                int through = day + rng.Next(rules.SickMinDays, rules.SickMaxDays + 1) - 1;
                if (!HeatBook.GroupSickUntil.TryGetValue(load.Space.Id, out var ends)) HeatBook.GroupSickUntil[load.Space.Id] = ends = new();
                ends[through] = ends.GetValueOrDefault(through) + cases;
                r.SickStarts += cases;
            }
        }
        double lost = load.GroupAbsent + cases + (present - cases) * r.Stress * rules.OutputLoss;
        if (!Industry.ClimateGroupSickDays.TryGetValue(p.Service, out var sickDays))
            Industry.ClimateGroupSickDays[p.Service] = sickDays = new();
        foreach (var (owner,count) in load.Cohorts)
        {
            p.GroupLostDays[owner] = p.GroupLostDays.GetValueOrDefault(owner) + lost * count / load.Group;
            sickDays[owner] = sickDays.GetValueOrDefault(owner) + (load.GroupAbsent + cases) * (double)count / load.Group;
        }
    }
}
