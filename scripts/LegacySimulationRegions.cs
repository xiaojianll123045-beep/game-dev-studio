using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class LegacySimulationRegions
{
    private const string VersionProperty = "simulationRegionsVersion";
    private const int Version = 1;
    internal const string SaveMarker = "\"" + VersionProperty + "\":1,";
    private const string Legacy = EconomicRegionCatalog.LegacyEmergingId;
    private const string Fallback = EconomicRegionCatalog.EmergingFallbackId;

    internal static JsonElement Upgrade(JsonElement root, SavedStudioClock clock)
    {
        if (root.TryGetProperty(VersionProperty, out var format))
        {
            if (format.ValueKind != JsonValueKind.Number || !format.TryGetInt32(out int version) || version != Version)
                throw new JsonException("Unsupported simulation region save format");
            return root;
        }
        if (!clock.Calendar.IsIndustry) return root;

        var candidate = JsonObject.Create(root);
        var migration = new Migration(clock.Calendar, clock.Month, candidate);
        migration.Apply();
        candidate[VersionProperty] = Version;
        return JsonSerializer.SerializeToElement(candidate);
    }

    private static string Text(JsonObject node, string name) => Text(node?[name]);
    private static string Text(JsonNode node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    private static bool Emerging(string region) => EconomicRegionCatalog.IsEmerging(region);

    private static string ResolveEconomy(string economy)
    {
        var region = EconomicRegionCatalog.ForEconomy(economy);
        return Emerging(region) ? region : null;
    }

    // Saved ISO codes take precedence over qualified city labels and known Central Asian cities.
    private static string ResolveCity(string city)
    {
        if (string.IsNullOrWhiteSpace(city)) return null;
        int separator = city.LastIndexOf(',');
        if (separator >= 0 && ResolveEconomy(city[(separator + 1)..].Trim().ToUpperInvariant()) is { } region) return region;
        return city.Trim().ToUpperInvariant() switch
        {
            "ALMATY" or "ASTANA" or "阿拉木图" or "阿斯塔纳" => ResolveEconomy("KAZ"),
            "BISHKEK" or "比什凯克" => ResolveEconomy("KGZ"),
            "DUSHANBE" or "杜尚别" => ResolveEconomy("TJK"),
            "ASHGABAT" or "阿什哈巴德" => ResolveEconomy("TKM"),
            "TASHKENT" or "塔什干" => ResolveEconomy("UZB"),
            _ => null
        };
    }

    private static string Anchor(JsonObject node) =>
        ResolveEconomy(Text(node, "Economy") ?? Text(node, "EconomyCode") ?? Text(node, "CountryCode") ?? Text(node, "Country") ??
            Text(node, "HeadquartersEconomy")) ?? ResolveCity(Text(node, "City") ?? Text(node, "CityName") ?? Text(node, "HeadquartersCity"));

    private sealed class Migration(StudioCalendar calendar, int month, JsonObject root)
    {
        private readonly Dictionary<int, decimal[]> weightsByYear = new();
        private readonly Dictionary<string, string> networkRegions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> actorRegions = new(StringComparer.Ordinal);
        private readonly string home = Home(root);

        internal void Apply()
        {
            if (root["industryCampaign"] is JsonObject campaign && campaign["Internet"] is JsonObject internet)
                BindNetworkRegions(internet);
            Visit(root, "", null);
        }

        private static string Home(JsonObject root)
        {
            if (root["opening"] is not JsonObject opening) return Fallback;
            string region = Text(opening, "HeadquartersRegion") ?? Text(opening, "Region");
            if (Emerging(region)) return region;
            if (region != Legacy) return Fallback;
            if (Text(opening, "HeadquartersRegion") != null)
                return ResolveEconomy(Text(opening, "HeadquartersEconomy")) ?? ResolveCity(Text(opening, "HeadquartersCity")) ?? Fallback;
            return ResolveEconomy(Text(opening, "HeadquartersEconomy") ?? Text(opening, "Economy")) ?? ResolveCity(Text(opening, "City")) ?? Fallback;
        }

        private decimal[] Weights(int period)
        {
            int year = Math.Clamp(calendar.YearAt(Math.Max(0, period)), 1960, 2030);
            if (weightsByYear.TryGetValue(year, out var shares)) return shares;
            var weights = EconomicRegionCatalog.EmergingIds.Select(id => (decimal)EmpireRegionalEconomyData.MarketShare(id, year)).ToArray();
            decimal total = weights.Sum();
            return weightsByYear[year] = weights.Select(weight => weight / total).ToArray();
        }

        private void Visit(JsonNode node, string path, string anchor)
        {
            // These books have their own coupled migrations or are frozen source evidence.
            if (path is "/opening" or "/assemblyMods" or "/scriptMods" or "/step6ModWrites" or
                "/industryCampaign/Economy" or "/industryCampaign/ConsumerChoice" or "/industryCampaign/ConsumerClose" or "/industryCampaign/HouseholdBook" or
                "/industryCampaign/Empire/Markets" or "/industryCampaign/Population/Regions" or "/industryCampaign/Population/Sectors" or
                "/industryCampaign/InternetMarket/LastSnapshot" or "/industryCampaign/Acquisition/Subsidiaries/[]/CompanyRecords" or
                "/industryCampaign/Climate/Last" or "/industryCampaign/Replay") return;

            if (node is JsonArray rows)
            {
                if (path == "/industryCampaign/OsProjects/DriverMarketInstalls") SplitDriverInstalls(rows);
                foreach (var row in rows) Visit(row, path + "/[]", anchor);
                return;
            }
            if (node is not JsonObject obj) return;
            if (path == "/industryCampaign/F02Publication") MigratePublication(obj);
            if (path.EndsWith("/Manufacturing", StringComparison.Ordinal))
                SplitRetail(obj["RegionalSales"] as JsonObject, obj["CutSalesByRegion"] as JsonObject, month);
            if (path.EndsWith("/Manufacturing/RecentRetail/[]", StringComparison.Ordinal))
                SplitRetail(obj["Regions"] as JsonObject, obj["CutRegions"] as JsonObject, ReadMonth(obj["Month"], month));
            if (path == "/modData")
            {
                Visit(obj["core.gameSales.v1"], path + "/core.gameSales.v1", null);
                return;
            }
            if (path is "/workplace" or "/industryCampaign/campus_spatial_summary_sim" or "/industryCampaign/Acquisition") anchor = home;
            anchor = Anchor(obj) ?? Anchor(obj["RegisteredOffice"] as JsonObject) ?? anchor;

            foreach (var (name, value) in obj.ToArray())
            {
                if (Text(value) == Legacy && (RegionField(name) || name == "Origin" && IsHardwareOrigin(path)))
                    obj[name] = BoundRegion(obj, path, anchor);
                else if (name is "ComplianceRegions" or "Hubs" && value is JsonArray list)
                    MapRegionList(list);
                else if (value is JsonObject map)
                {
                    if (name is "RegionWaiting" or "RegionalWait" or "Waiting") SplitWaiting(map, name);
                    else if (name == "RegionalMarketMonths") SplitOsMarketMonths(map);
                    else if (RegionalDictionary(name, path)) MoveKey(map, Legacy, Fallback);
                }
                Visit(obj[name], path + "/" + name, anchor);
            }
        }

        private static bool RegionField(string name) => name is
            "Region" or "region" or "RegionId" or "HomeRegion" or "HomeRegionId" or "HeadquartersRegion" or "FoundingRegion" or "Hub" or
            "ApplicantRegion" or "OriginRegion" or "SourceRegion" or "DepartureRegion" or "ClearedRegion" or "DestinationRegion" or
            "FabRegion" or "HardwareRegion" or "GameRegion" or "StartupRegion" or "ImportSource";

        private static bool IsHardwareOrigin(string path) => path.EndsWith("/StockOrigins/[]", StringComparison.Ordinal) ||
            path.EndsWith("/InTransit/[]", StringComparison.Ordinal) ||
            path.EndsWith("/Mask/Product", StringComparison.Ordinal) || path.EndsWith("/Manufacturing/Contract", StringComparison.Ordinal) ||
            path.EndsWith("/Invoices/[]", StringComparison.Ordinal) || path.EndsWith("/Shelves/[]", StringComparison.Ordinal) ||
            path.EndsWith("/Receipts/[]", StringComparison.Ordinal);

        private static bool RegionalDictionary(string name, string path) => name is
            "RegionalPublishers" or "MarkdownAccounts" or "RegionPriceTiers" or "RegionPrices" ||
            name == "Regions" && path.EndsWith("/ProductLine", StringComparison.Ordinal);

        private string BoundRegion(JsonObject row, string path, string anchor)
        {
            if (path == "/industryCampaign/InternetMarket/PricePlans/[]" && Text(row, "ProviderId") is { } provider &&
                networkRegions.GetValueOrDefault(provider) is { } plant) return plant;
            if (path == "/industryCampaign/Internet/Networks/[]" && Text(row, "Id") is { } network &&
                networkRegions.GetValueOrDefault(network) is { } region) return region;
            if (path == "/industryCampaign/Internet/Actors/[]" && Text(row, "Id") is { } id &&
                actorRegions.GetValueOrDefault(id) is { } actor) return actor;
            return anchor ?? Fallback;
        }

        private void BindNetworkRegions(JsonObject internet)
        {
            actorRegions[InternetPolicy.PlayerId] = home;
            foreach (var actor in Objects(internet["Actors"]))
                if (Text(actor, "Id") is { } id && Text(actor, "HomeRegionId") == Legacy)
                    actorRegions.TryAdd(id, Anchor(actor) ?? Fallback);
            foreach (var asset in Objects(internet["Networks"]))
                if (Text(asset, "Id") is { } id && Text(asset, "RegionId") == Legacy)
                {
                    string owner = Text(asset, "OwnerId");
                    string region = Anchor(asset) ?? (owner == null ? null : actorRegions.GetValueOrDefault(owner)) ?? Fallback;
                    networkRegions.TryAdd(id, region);
                    networkRegions.TryAdd(id + "/retail", region);
                }
            foreach (var project in Objects(internet["Projects"]))
                if (project["Order"] is JsonObject order && Text(order, "RegionId") == Legacy && Text(project, "OwnerId") is { } owner)
                {
                    string source = InternetPolicy.NetworkId(owner, Legacy);
                    order["RegionId"] = Anchor(order) ?? networkRegions.GetValueOrDefault(source) ?? actorRegions.GetValueOrDefault(owner, Fallback);
                }
        }

        private static IEnumerable<JsonObject> Objects(JsonNode node) => node is JsonArray rows ? rows.OfType<JsonObject>() : [];

        private static void MigratePublication(JsonObject publication)
        {
            var movedListings = new Dictionary<string, string>(StringComparer.Ordinal);
            void MoveReview(JsonObject review)
            {
                if (review?["Quote"] is not JsonObject quote || ActiveRatingRoute(Text(quote, "Route")) is not { } route) return;
                string oldListing = PublicationKey(Text(quote, "Owner"), Text(quote, "Work"), Text(quote, "Route"));
                movedListings[oldListing] = PublicationKey(Text(quote, "Owner"), Text(quote, "Work"), route);
                quote["Route"] = route;
            }

            foreach (var history in Objects(publication["History"])) MoveReview(history);
            if (publication["Reviews"] is JsonObject reviews)
                foreach (var (key, entry) in reviews.ToArray())
                    if (entry is JsonObject review && review["Quote"] is JsonObject quote && ActiveRatingRoute(Text(quote, "Route")) is { } route)
                    {
                        MoveReview(review);
                        MoveKey(reviews, key, PublicationKey(Text(quote, "Owner"), Text(quote, "Build"), route));
                    }
            if (publication["Accounts"] is JsonObject accounts)
                foreach (var (key, entry) in accounts.ToArray())
                    if (entry is JsonObject account && ActiveRatingRoute(Text(account, "Route")) is { } route)
                    {
                        account["Route"] = route;
                        MoveKey(accounts, key, PublicationKey(Text(account, "Owner"), route));
                    }
            if (publication["Listings"] is JsonArray listings)
                for (int index = 0; index < listings.Count; index++)
                    if (Text(listings[index]) is { } key && movedListings.TryGetValue(key, out var replacement))
                        listings[index] = replacement;
        }

        private static string PublicationKey(params string[] parts) => string.Concat(parts.Select(part => $"{part?.Length ?? 0}:{part}"));
        private static string ActiveRatingRoute(string route)
        {
            const string prefix = "rating/" + Legacy + "/";
            return route?.StartsWith(prefix, StringComparison.Ordinal) == true ? "rating/" + Fallback + "/" + route[prefix.Length..] : null;
        }

        private static void MapRegionList(JsonArray list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
                if (Text(list[i]) == Legacy)
                {
                    if (list.Any(value => Text(value) == Fallback)) list.RemoveAt(i);
                    else list[i] = Fallback;
                }
        }

        private static void MoveKey(JsonObject map, string previous, string current)
        {
            if (!map.TryGetPropertyValue(previous, out var entry)) return;
            if (map.ContainsKey(current)) throw new JsonException($"Conflicting old and new region save keys: {previous}, {current}");
            map.Remove(previous);
            map.Add(current, entry);
        }

        private static string MarketKey(string key, string field, string region)
        {
            if (field == "Waiting")
            {
                const string token = "{\"Region\":\"EM\",";
                return key.StartsWith(token, StringComparison.Ordinal) ? "{\"Region\":\"" + region + "\"," + key[token.Length..] : null;
            }
            if (key.StartsWith(Legacy + "/", StringComparison.Ordinal)) return region + key[Legacy.Length..];
            const string prefix = "generic/EM/";
            return field == "RegionWaiting" && key.StartsWith(prefix, StringComparison.Ordinal) ? "generic/" + region + "/" + key[prefix.Length..] : null;
        }

        private void SplitOsMarketMonths(JsonObject map)
        {
            foreach (var (key, old) in map.ToArray())
            {
                const string field = "RegionalMarketMonths";
                if (MarketKey(key, field, Fallback) == null || old is not JsonObject row || Text(row, "Region") != Legacy) continue;
                var weights = Weights(ReadMonth(row["Month"], month));
                map.Remove(key);
                for (int i = 0; i < weights.Length; i++)
                {
                    string region = EconomicRegionCatalog.EmergingIds[i];
                    var piece = (JsonObject)row.DeepClone();
                    piece["Region"] = region;
                    Scale(piece, "ReservedDemand", weights[i]);
                    foreach (var adoption in Objects(piece["Adoptions"])) Scale(adoption, "Units", weights[i]);
                    map.Add(MarketKey(key, field, region), piece);
                }
            }
        }

        private void SplitWaiting(JsonObject map, string field)
        {
            foreach (var (key, old) in map.ToArray())
            {
                if (MarketKey(key, field, Fallback) == null || old is not JsonObject wait) continue;
                var weights = Weights(ReadMonth(wait["LastMonth"], month));
                map.Remove(key);
                for (int i = 0; i < weights.Length; i++)
                {
                    var piece = (JsonObject)wait.DeepClone();
                    Scale(piece, "Stockout", weights[i]);
                    if (piece["Products"] is JsonObject products)
                        foreach (var offer in products.Select(entry => entry.Value).OfType<JsonObject>()) Scale(offer, "Units", weights[i]);
                    map.Add(MarketKey(key, field, EconomicRegionCatalog.EmergingIds[i]), piece);
                }
            }
        }

        private static void Scale(JsonObject record, string field, decimal weight)
        {
            if (record[field] is JsonValue value && value.TryGetValue<double>(out double amount)) record[field] = amount * (double)weight;
        }

        private static int ReadMonth(JsonNode node, int fallback) => node is JsonValue value && value.TryGetValue<int>(out int period) ? period : fallback;

        private void SplitRetail(JsonObject regions, JsonObject cutRegions, int period)
        {
            int units = ReadMonth(regions?[Legacy], -1);
            if (units < 0 || cutRegions == null) return;
            int cut = ReadMonth(cutRegions[Legacy], 0);
            if (cut < 0 || cut > units) return;
            var weights = Weights(period);
            var regularParts = SplitUnits(units - cut, weights);
            var cutParts = SplitUnits(cut, weights);
            regions.Remove(Legacy);
            cutRegions.Remove(Legacy);
            for (int i = 0; i < weights.Length; i++)
            {
                string region = EconomicRegionCatalog.EmergingIds[i];
                if (regularParts[i] + cutParts[i] > 0) regions[region] = checked(ReadMonth(regions[region], 0) + regularParts[i] + cutParts[i]);
                if (cutParts[i] > 0) cutRegions[region] = checked(ReadMonth(cutRegions[region], 0) + cutParts[i]);
            }
        }

        private static long[] SplitUnits(long units, decimal[] weights)
        {
            var quota = weights.Select(weight => units * weight).ToArray();
            var pieces = quota.Select(amount => (long)decimal.Floor(amount)).ToArray();
            long remainder = units - pieces.Sum();
            foreach (int index in Enumerable.Range(0, pieces.Length).OrderByDescending(index => quota[index] - pieces[index]).Take((int)remainder))
                pieces[index]++;
            return pieces;
        }

        private void SplitDriverInstalls(JsonArray rows)
        {
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                if (rows[i] is not JsonObject row || Text(row, "Region") != Legacy || row["Units"] is not JsonValue value ||
                    !value.TryGetValue<long>(out long units) || units <= 0) continue;
                if (Anchor(row) is { } known)
                {
                    row["Region"] = known;
                    continue;
                }
                var pieces = SplitUnits(units, Weights(ReadMonth(row["Month"], month)));
                rows.RemoveAt(i);
                for (int index = pieces.Length - 1; index >= 0; index--)
                {
                    if (pieces[index] == 0) continue;
                    var piece = (JsonObject)row.DeepClone();
                    piece["Region"] = EconomicRegionCatalog.EmergingIds[index];
                    piece["Units"] = pieces[index];
                    rows.Insert(i, piece);
                }
            }
        }
    }
}
