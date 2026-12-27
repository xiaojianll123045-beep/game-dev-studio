using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;

internal static class ResearchWalletCases
{
    private const string ProjectId = "research/134/assistant/5";
    private const string ReceiptId = ProjectId + "/payment/1";

    internal static ResearchPayment CheckPromotionPayment(IndustryCampaignData campaign)
    {
        var receipt = campaign.IndependentResearch.Projects[ProjectId].Payments[0];
        Check(receipt.ReceiptId == ReceiptId && receipt.Month == 6 && receipt.Charge == 3000 &&
            receipt.CashVoucherIndex == null && receipt.Before == 133236.1875 && receipt.After == 130236.1796875 &&
            receipt.After != (float)(receipt.Before - receipt.Charge), "Original 3,000 research projection mismatch disappeared");
        var before = new StudioWallet((float)receipt.Before, receipt.BeforeRemainder ?? throw new InvalidOperationException("Missing opening remainder"));
        var after = new StudioWallet((float)receipt.After, receipt.AfterRemainder ?? throw new InvalidOperationException("Missing closing remainder"));
        Check(before.Available - after.Available == 3000, "Research receipt does not reconcile to an exact 3,000 debit");
        GD.Print($"ARCHETYPE {ReceiptId}: exact {before.Available} -> {after.Available}, projected {receipt.Before:R} -> {receipt.After:R}");
        return receipt;
    }

    internal static void CheckFunding(Func<string, object[], object> invoke)
    {
        var studio = new AIStudio { Money = 3000, CashRemainder = -0.0001m };
        var project = new IndependentResearchProject { ProjectId = "funding-test" };
        bool Pay(double amount) => (bool)invoke("PostResearchCash", [studio, project, 6, amount, "capsule"]);
        var before = studio.Wallet;
        Check(!Pay(3000) && studio.Wallet == before && project.Payments.Count == 0,
            "A rounded-up display financed an unaffordable research charge");
        studio.Money = 134_217_728;
        studio.CashRemainder = 0;
        before = studio.Wallet;
        Check(Pay(1) && studio.Money == before.Balance && studio.Wallet.ChangeFrom(before) == -1 && project.Payments.Count == 1,
            "An affordable research charge below the display increment did not settle exactly");
    }

    internal static void CheckReloads(string work, string saved, Func<string, bool> load, Func<IndustryCampaignData> campaign)
    {
        using var savedSlot = SaveFileIO.Read(saved);
        var canonical = JsonObject.Create(savedSlot.RootElement);
        var projects = Projects(canonical);
        var audited = projects.SelectMany(project => project.Value["Payments"].AsArray().Select(payment => (project.Key, Payment: payment)))
            .First(row => row.Payment["CashVoucherIndex"] != null && row.Payment["BeforeRemainder"] != null);
        int companyId = projects[audited.Key]["LegalCompanyId"].GetValue<int>();
        int index = audited.Payment["CashVoucherIndex"].GetValue<int>();
        var before = campaign();
        Reject("charge", (_, payment) => payment["Charge"] = 2999);
        Reject("forged-projection", (_, payment) => payment["After"] = (float)(133236.1875 - 3000));
        Reject("missing-remainder", (_, payment) => payment.Remove("AfterRemainder"));
        Reject("forged-opening", (_, payment) => {
            payment["BeforeRemainder"] = 1;
            payment["AfterRemainder"] = 1;
            payment["After"] = (float)(133236.1875 - 3000);
        });
        Reject("false-voucher-link", (_, payment) => payment["CashVoucherIndex"] = 0);
        Reject("wrong-voucher-index", (save, _) => {
            var payment = Projects(save)[audited.Key]["Payments"].AsArray().Single(p =>
                p["ReceiptId"].GetValue<string>() == audited.Payment["ReceiptId"].GetValue<string>());
            payment["CashVoucherIndex"] = index + 1;
        });
        Reject("renamed-voucher", (save, _) => {
            var company = save["industryCampaign"]["Population"]["Active"].AsArray().Single(row => row["Id"].GetValue<int>() == companyId);
            company["CashBook"]["Vouchers"][index]["Source"] = "fake-investment";
        });
        string legacy = Path.Combine(work, "legacy-research-receipts.json");
        Check(load(legacy), "Could not load original pre-fix audited and unaudited research receipts");
        Check(campaign().IndependentResearch.Projects.Values.SelectMany(p => p.Payments).Any(p =>
            p.Resource == "cash" && p.CashVoucherIndex.HasValue && !p.BeforeRemainder.HasValue), "Legacy audited fixture was not covered");
        GD.Print("ARCHETYPE research wallet PASS: exact funding, historical receipts, and seven corrupt saves rejected");

        void Reject(string name, Action<JsonObject, JsonObject> modify)
        {
            var copy = canonical.DeepClone().AsObject();
            modify(copy, Projects(copy)[ProjectId]["Payments"][0].AsObject());
            string path = Path.Combine(work, "reject-research-" + name + ".json");
            File.WriteAllText(path, copy.ToJsonString());
            Check(!load(path) && ReferenceEquals(campaign(), before), "Corrupt research save changed the live career: " + name);
        }
    }

    private static JsonObject Projects(JsonObject save) => save["industryCampaign"]["IndependentResearch"]["Projects"].AsObject();
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
