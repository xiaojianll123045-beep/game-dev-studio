using System;
using System.Linq;
using System.Globalization;
using Dict = Godot.Collections.Dictionary;

public partial class GameManager
{
    partial void ReadModClimateSnapshot(string subjectId, ref ModWorldRead result)
    {
        if (!HasIndustryCampaign) return;
        var data = new Dict { ["business_day"] = BusinessDay };
        if (subjectId.Length == 0)
        {
            data["region_ids"] = ThermalData.Regions.Keys.Order(StringComparer.Ordinal).ToArray();
            data["room_ids"] = HeatBook.Rooms.Keys.Order().Select(id => "room/" + id.ToString(CultureInfo.InvariantCulture)).ToArray();
        }
        else if (subjectId.StartsWith("room/", StringComparison.Ordinal) &&
                 int.TryParse(subjectId.AsSpan("room/".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int roomId) &&
                 HeatBook.Rooms.TryGetValue(roomId, out var room))
        {
            data["room_id"] = roomId;
            data["air_c"] = room.Air;
            data["felt_c"] = room.Felt;
            data["people"] = room.People;
        }
        else if (ThermalData.Regions.TryGetValue(subjectId, out var region))
        {
            var weather = Weather(subjectId, GameMonth);
            int dayOfMonth = Math.Clamp(BusinessDay - _calendar.Start(GameMonth), 1, _calendar.MonthLength(GameMonth));
            data["region_id"] = subjectId;
            data["southern_hemisphere"] = region.South;
            data["monthly_normal_c"] = region.Monthly;
            data["outdoor_c"] = weather.At(dayOfMonth);
            if (weather.Delta != 0 && dayOfMonth >= weather.From - HeatRules.Weather.LeadDays && dayOfMonth <= weather.Through)
                data["weather_event"] = new Dict
                {
                    ["id"] = weather.Event, ["first_day"] = weather.From, ["last_day"] = weather.Through,
                    ["delta_c"] = weather.Delta
                };
        }
        else
        {
            result = ModWorldRead.NotFound;
            return;
        }
        result = ModWorldRead.Ok("campus_climate", GameMonth, data);
    }
}
