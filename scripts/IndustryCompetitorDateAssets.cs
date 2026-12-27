using System.Collections.Generic;

public partial class GameManager
{
    internal bool RecordFundedRivalDateAsset(AIStudio studio, string kind, string id, string name)
    {
        if (studio is not { IsOperating: true } || string.IsNullOrWhiteSpace(id)) return false;
        // Funding records the installation, not the encoding. Only a signed standard supplies that fact.
        string line = kind == "billing" ? "billing/" + id : null;
        if ((kind is "bios" or "arcade") && id.StartsWith("hw/", System.StringComparison.Ordinal) &&
            int.TryParse(id[3..], out int modelId))
        {
            var model = FindRivalFirm(studio.Name)?.Manufacturing?.Models.Find(p => p.Id == modelId);
            if (model != null && FirmwareUsesDates(model.Blueprint)) line = "hardware/" + model.Blueprint.Form;
        }
        return line != null && WorldTechnology.DateStandard(RivalTechCompany(studio.Name), line) is int digits &&
            RecordIndustryRivalDateAsset(studio, kind, id, name, digits);
    }
}

public partial class LiveOpsSystem
{
    // Production settles before this month's hosting close. Use the saved close receipt, not transient seats.
    internal bool HadDateRiskActivity(GameProject game, int month)
    {
        foreach (var (key, title) in Catalogue())
            if (title == game && GameMetrics.GetValueOrDefault(key) is
                { Paused: false, ActivePlayers: > 0, LastReceipt: { Funded: true } receipt })
                return receipt.Month >= month - 1 && receipt.Month <= month;
        return false;
    }
}
