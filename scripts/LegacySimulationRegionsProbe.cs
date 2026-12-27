#if DEBUG
using System;
using System.Linq;
using System.Text.Json;

internal static class LegacySimulationRegionsProbe
{
    internal static void VerifySyntheticFixture()
    {
        VerifyVoucherIntegrity();
        string fixture = """
            {
              "meta":{"Month":12,"Money":48125.75,"CampaignKind":"industry","CampaignStartYear":1980},
              "opening":{"Region":"EM","HeadquartersRegion":"EM","Balance":"48125.75"},
              "industryCampaign":{
                "Replay":{"Seed":9007199254740993},
                "Population":{"Active":[
                  {"Id":37,"Name":"EM","CashBook":{"Opening":12123.17},"RegisteredOffice":{"Region":"EM"},"Divisions":[{"Hub":"EM"}]},
                  {"Id":38,"RegisteredOffice":{"Region":"EM","CountryCode":"KAZ"}},
                  {"Id":39,"RegisteredOffice":{"Region":"EM","City":"Tashkent"}}
                ]},
                "ExternalChannels":{
                  "Invoices":[{"Region":"EM","Origin":"EM","Due":16,"Amount":108.72}],
                  "Shelves":[{"Region":"EM","Origin":"EM","Device":73,"Units":109}],
                  "MarkdownAccounts":{"EM":{"Due":27.99,"Received":7.01}}
                },
                "MarketLifecycle":{"Channels":{"Accounts":[{"OwnerId":"0","RegionId":"EM","PaidThrough":12}]}},
                "OsProjects":{"DriverMarketInstalls":[{"Region":"EM","SystemId":"test/os","Month":10,"Units":27659}]},
                "InternetMarket":{"PricePlans":[{"ProviderId":"0/net/EM","RegionId":"EM","MonthlyPrice":100}]},
                "Internet":{"Networks":[{"Id":"0/net/EM","OwnerId":"0","RegionId":"EM","AccessLines":366}]} ,
                "F02Publication":{
                  "Reviews":{"1:01:b15:rating/EM/Media":{"Quote":{"Route":"rating/EM/Media","Owner":"0","Build":"b","Work":"w","Review":75}}},
                  "Listings":["1:01:w15:rating/EM/Media"]
                }
              },
              "modData":{"third.party":{"Region":"EM","Id":"unchanged"}}
            }
            """;
        static void Need(bool success, string label)
        {
            if (!success) throw new InvalidOperationException("Legacy region migration: " + label);
        }

        using var original = JsonDocument.Parse(fixture);
        var oldRoot = original.RootElement;
        var clock = SavedStudioClock.Read(oldRoot);
        var root = LegacySimulationRegions.Upgrade(oldRoot, clock);
        var campaign = root.GetProperty("industryCampaign");
        var companies = campaign.GetProperty("Population").GetProperty("Active");
        Need(companies.GetArrayLength() == 3 && companies[0].GetProperty("Id").GetInt32() == 37 && companies[0].GetProperty("Name").GetString() == "EM" &&
             companies[0].GetProperty("CashBook").GetProperty("Opening").GetDecimal() == 12123.17m, "company identity and starting cash");
        string Office(int index) => companies[index].GetProperty("RegisteredOffice").GetProperty("Region").GetString();
        Need(Office(0) == "SAS" && Office(1) == "CAS" && Office(2) == "CAS", "missing, country, and city anchors");
        Need(companies[0].GetProperty("Divisions")[0].GetProperty("Hub").GetString() == "SAS", "single division remains attached");
        var channels = campaign.GetProperty("ExternalChannels");
        var invoices = channels.GetProperty("Invoices");
        Need(invoices.GetArrayLength() == 1 && invoices[0].GetProperty("Due").GetInt32() == 16 &&
             invoices[0].GetProperty("Region").GetString() == "SAS" && invoices[0].GetProperty("Amount").GetDecimal() == 108.72m, "invoice unique and unchanged");
        var shelves = channels.GetProperty("Shelves");
        Need(shelves.GetArrayLength() == 1 && shelves[0].GetProperty("Device").GetInt32() == 73 && shelves[0].GetProperty("Units").GetInt32() == 109 &&
             shelves[0].GetProperty("Region").GetString() == "SAS" && shelves[0].GetProperty("Origin").GetString() == "SAS", "physical stock unique and unchanged");
        var accounts = channels.GetProperty("MarkdownAccounts");
        Need(accounts.EnumerateObject().Count() == 1 && accounts.GetProperty("SAS").GetProperty("Due").GetDecimal() == 27.99m, "receivable unique and unchanged");
        var permissions = campaign.GetProperty("MarketLifecycle").GetProperty("Channels").GetProperty("Accounts");
        Need(permissions.GetArrayLength() == 1 && permissions[0].GetProperty("RegionId").GetString() == "SAS" &&
             permissions[0].GetProperty("PaidThrough").GetInt32() == 12, "paid channel unchanged");
        var stock = campaign.GetProperty("OsProjects").GetProperty("DriverMarketInstalls").EnumerateArray().ToArray();
        Need(stock.Length > 1 && stock.Sum(row => row.GetProperty("Units").GetInt64()) == 27659 && stock.All(row =>
            EconomicRegionCatalog.IsEmerging(row.GetProperty("Region").GetString())), "installed units distributed and exactly conserved");
        var network = campaign.GetProperty("Internet").GetProperty("Networks")[0];
        var price = campaign.GetProperty("InternetMarket").GetProperty("PricePlans")[0];
        Need(network.GetProperty("Id").GetString() == price.GetProperty("ProviderId").GetString() && network.GetProperty("Id").GetString() == "0/net/EM" &&
             network.GetProperty("RegionId").GetString() == "SAS" && price.GetProperty("RegionId").GetString() == "SAS", "provider ID and contract remain linked");
        var publication = campaign.GetProperty("F02Publication");
        Need(publication.GetProperty("Reviews").GetProperty("1:01:b16:rating/SAS/Media").GetProperty("Quote").GetProperty("Review").GetInt32() == 75 &&
             publication.GetProperty("Listings")[0].GetString() == "1:01:w16:rating/SAS/Media", "paid certification route matches migrated key");
        Need(campaign.GetProperty("Replay").GetProperty("Seed").GetUInt64() == 9007199254740993UL &&
             root.GetProperty("meta").GetProperty("Money").GetDecimal() == 48125.75m &&
             root.GetProperty("modData").GetProperty("third.party").GetProperty("Region").GetString() == "EM", "replay, money and opaque mod data preserved");
        using var savedAgain = JsonDocument.Parse(root.GetRawText());
        Need(LegacySimulationRegions.Upgrade(savedAgain.RootElement, clock).GetRawText() == root.GetRawText() &&
             oldRoot.GetProperty("industryCampaign").GetProperty("ExternalChannels").GetProperty("Shelves")[0].GetProperty("Region").GetString() == "EM",
             "second load is a no-op and old payload stays intact");
    }

    private static void VerifyVoucherIntegrity()
    {
        const decimal exact = -37.0416666666667m;
        var voucher = new StudioCashVoucher(1, StudioCashKind.Expense, "qa/warehouse", (double)exact, StudioCashRounding.Nearest) { ExactAmount = exact };
        var book = new StudioCashBook { Origin = "qa", Opening = 1000f, Vouchers = [voucher] };
        var saved = JsonSerializer.SerializeToElement(book);
        var loaded = saved.Deserialize<StudioCashBook>();
        if (loaded.ReplayWallet(true).ChangeFrom(new StudioWallet(book.Opening, 0m)) != exact)
            throw new InvalidOperationException("Exact voucher changed wallet amount on reload");

        var tampered = voucher with { Amount = Math.BitIncrement(voucher.Amount) };
        book.Vouchers[0] = tampered;
        loaded = JsonSerializer.SerializeToElement(book).Deserialize<StudioCashBook>();
        try { loaded.ReplayWallet(true); }
        catch (JsonException error) when (error.Message.StartsWith("Inconsistent bank voucher amount", StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException("A one-ULP edit to a saved voucher should be rejected");
    }
}
#endif
