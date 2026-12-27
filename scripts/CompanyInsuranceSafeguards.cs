using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record InsuranceSafeguardNotice(string PolicyId, string SiteId, string Facility, int IssuedDay, int DueDay)
{
    public int? RestoredDay { get; set; }
}

public partial class GameManager
{
    private static InsuranceDeclaration DeclareActualInsuranceSite(InsuranceSite site) => new(site.Fire, site.Security, site.Notice);

    private static IEnumerable<CampusSpaceFact> InsuranceBuildingRooms(CampusTitle site) =>
        site.Facts.Rooms.Where(room => !site.PrivateRoom(room));

    private static string InsuranceSafeguards(CampusTitle site) => string.Join('|', InsuranceBuildingRooms(site)
        .SelectMany(r => InsuranceFireSystems.Where(key => HasSafety(site, r, key)).Select(key => $"fire/{r.Id}/{key}")
            .Concat(InsuranceSecuritySystems.Where(r.Systems.Contains).Select(key => $"theft/{r.Id}/{key}")))
        .Order(StringComparer.Ordinal));

    private string InsuranceExpiredRules(CampusTitle site) => string.Join('|', site.Notices
        .Where(notice => GameMonth > notice.Due || notice.Enforced)
        .Where(notice => InsuranceBuildingRooms(site).Any(r => r.Id == notice.Space &&
            BuildRules.Requirements(IndustryYear, site.Location).Any(key => !HasSafety(site, r, key))))
        .Select(notice => $"room/{notice.Space}").Order(StringComparer.Ordinal));

    private string InsuranceSiteProtectionText(InsuranceSite selected)
    {
        string yesNo = Loc.TrF("insurance.policy.declaration", Flag(selected.Fire), Flag(selected.Security), Flag(selected.Notice));
        if (!HasIndustryCampaign || Estate.Construction == null) return yesNo;
        var sites = Estate.Sites().Where(x => x.Available && InsuranceSiteCovers(selected.Id, InsuranceCampusId(x.Id)));
        var buildings = sites.SelectMany(site => {
            var owned = InsuranceBuildingRooms(site).Where(r => r.Staffed).ToLookup(r => r.Level);
            return site.Facts.Floors.GroupBy(level => level.Building).Select(building => {
                var rooms = building.SelectMany(level => owned[level.Id]).ToArray();
                var missing = BuildRules.Requirements(IndustryYear, site.Location)
                    .Where(key => rooms.Any(room => !HasSafety(site, room, key))).ToArray();
                return (Site: site.Id, Building: building.Key, Rooms: rooms.Length, Missing: missing);
            });
        }).Where(b => b.Rooms > 0).ToArray();
        if (buildings.Length == 0) return yesNo;
        var rows = new List<string> { yesNo, Loc.TrF("insurance.fire_summary", buildings.Length, buildings.Count(b => b.Missing.Length == 0)) };
        rows.AddRange(buildings.Where(b => b.Missing.Length > 0).Select(b => Loc.TrF("insurance.fire_missing", b.Site, b.Building,
            string.Join(" / ", b.Missing.Select(key => Loc.Tr("campus_build.item." + key))))));
        return string.Join('\n', rows);
    }

    private static bool InsuranceSiteCovers(string policySite, string lossSite) => policySite == lossSite || policySite == CompanyInsuranceSiteId;

    private void TrackInsuranceSafeguards()
    {
        if (_insurance.Policies.Count == 0) return;
        var locations = InsurableSites().ToDictionary(site => site.Id, StringComparer.Ordinal);
        foreach (var policy in _insurance.Policies.Values.Where(p => p.Signed.AutomaticDeclaration && p.Effective(_calendar.MonthOf(BusinessDay), BusinessDay)))
            foreach (var signed in policy.DeclaredLocations.Values)
                if (locations.TryGetValue(signed.Id, out var current)) TrackInsuranceSafeguards(policy, signed, current);
    }

    private void TrackInsuranceSafeguards(InsurancePolicy policy, InsuranceSite signed, InsuranceSite current)
    {
        var installed = SafeguardTokens(current.Safeguards).ToHashSet(StringComparer.Ordinal);
        var pending = _insurance.SafeguardNotices.Where(n => n.PolicyId == policy.Id && n.SiteId == current.Id && n.RestoredDay == null).ToArray();
        foreach (var notice in pending.Where(n => installed.Contains(n.Facility)))
        {
            notice.RestoredDay = BusinessDay;
            _insuranceRevision++;
        }
        foreach (string removed in SafeguardTokens(signed.Safeguards).Except(installed, StringComparer.Ordinal))
        {
            string peril = removed[..removed.IndexOf('/')];
            if (!policy.Signed.Product.Perils.Contains(peril) || pending.Any(n => n.Facility == removed)) continue;
            int dueMonth = GameMonth + InsuranceRiskData.Current.SafeguardGraceMonths;
            int offset = Math.Clamp(BusinessDay - _calendar.Start(GameMonth), 1, _calendar.MonthLength(dueMonth));
            var notice = new InsuranceSafeguardNotice(policy.Id, current.Id, removed, BusinessDay, _calendar.Start(dueMonth) + offset);
            _insurance.SafeguardNotices.Add(notice);
            _insuranceRevision++;
            string item = Loc.Tr("campus_build.item." + removed[(removed.LastIndexOf('/') + 1)..]);
            QueueStudioReport("insurance", "safeguard", GameMonth,
                System.Text.Json.JsonSerializer.Serialize(new[] { current.Id, policy.Id, removed, BusinessDay.ToString(System.Globalization.CultureInfo.InvariantCulture) }),
                InsuranceName("desk"), Loc.TrF("insurance.safeguard_notice", policy.Id, InsuranceSiteName(current), item, InsuranceDay(notice.DueDay)), Theme.Warning);
        }
    }

    private string[] InsuranceLapsesAtOccurrence(InsuranceOccurrence facts, string[] policies)
    {
        if (facts.Peril is not ("fire" or "theft") || policies.Length == 0 || facts.Day != BusinessDay) return [];
        var current = InsurableSites().FirstOrDefault(site => site.Id == facts.SiteId);
        if (current == null) return [];
        var affected = new List<string>();
        foreach (string id in policies)
        {
            var policy = _insurance.Policies[id];
            if (!policy.Signed.AutomaticDeclaration || !policy.Signed.Product.Perils.Contains(facts.Peril)) continue;
            if (policy.DeclaredLocations.TryGetValue(current.Id, out var signed)) TrackInsuranceSafeguards(policy, signed, current);
            bool pastGrace = _insurance.SafeguardNotices.Any(n => n.PolicyId == id && n.SiteId == facts.SiteId &&
                n.DueDay < facts.Day && n.RestoredDay == null && n.Facility.StartsWith(facts.Peril + "/", StringComparison.Ordinal) &&
                (facts.RoomId == null || facts.RoomId.StartsWith("room/", StringComparison.Ordinal) &&
                    n.Facility[(facts.Peril.Length + 1)..].StartsWith(facts.RoomId[5..] + "/", StringComparison.Ordinal)));
            if (pastGrace || facts.Peril == "fire" && SafeguardTokens(current.ExpiredFireRules).Any(r => facts.RoomId == null || r == facts.RoomId)) affected.Add(id);
        }
        return affected.ToArray();
    }

    private static IEnumerable<string> SafeguardTokens(string value) => string.IsNullOrEmpty(value) ? [] : value.Split('|');
}
