using System;
using System.Collections.Generic;
using System.Linq;

public partial class IndustryCampaignData
{
    public Dictionary<int, HashSet<string>> F22CommercialProducts { get; set; } = new();
}

public partial class GameManager
{
    private void RecordF22ProductReceipt(int owner, string key, double amount, bool license, bool trackProduct = true)
    {
        if (!(amount > 0 && double.IsFinite(amount))) return;
        if (trackProduct)
        {
            if (!Industry.F22CommercialProducts.TryGetValue(owner, out var products))
                Industry.F22CommercialProducts.Add(owner, products = new(StringComparer.Ordinal));
            products.Add(key);
        }
        if (!license) return;
        var list = CompanyFinanceBook(owner).LicenseReceipts;
        list.RemoveAll(r => r.Month <= GameMonth - 12);
        int index = list.FindIndex(r => r.Id == key && r.Month == GameMonth);
        if (index < 0) list.Add(new(key, GameMonth, amount));
        else list[index] = list[index] with { Receipts = list[index].Receipts + amount };
    }

    private IEnumerable<CompanyTechnologyValue> PublishedTechnologyEvidence(AIStudio studio, int? month = null)
    {
        int through = month ?? GameMonth;
        string company = studio == null ? ProductResearchCompany : CompetitorAI.IndustryStudioId(studio);
        string party = TechParty(studio);
        var own = WorldTechnology.RecipientEvidence(party).Where(e => e.Month <= through).ToLookup(e => e.TechId);
        bool Open(string id) => own[id].Any(row => WorldTechOpenSource.IsPublication(row) && !WorldTechnology.IsPublicationWithdrawn(row));
        foreach (string id in TechAvailability.AvailableLanguageIds.Where(id => TechAvailability.GetLanguagePublisher(id) == company))
            yield return new(CompanyTechnologyKind.Language, id, 0,
                AdoptionPercent: (double)LanguageAdoption(id, CalendarYearAt(GameMonth)),
                OpenSource: F11LanguageLicense(id, company) == FixF11License.Open);
        foreach (var item in B06OsTechnologyEvidence(company, through))
            yield return item;
        foreach (var chip in HardwareDevelopment.Chips.Where(p => p.Spec.OwnerId == party && p.PublishedMonth <= through)) {
            yield return new(CompanyTechnologyKind.ChipArchitecture, chip.Id, 0, OpenSource: Open(chip.Id));
            if (own[chip.Spec.Architecture.Id].Any(WorldTechOpenSource.HasTitle) ||
                !HardwareDevelopment.Chips.Any(p => p.Spec.Architecture.Id == chip.Spec.Architecture.Id &&
                    p.Spec.OwnerId != party && p.PublishedMonth < chip.PublishedMonth))
                yield return new(CompanyTechnologyKind.ChipArchitecture, chip.Spec.Architecture.Id, 0, OpenSource: Open(chip.Spec.Architecture.Id));
            if (chip.Spec.InstructionSet.Mode == IndustryInstructionSetMode.New)
                yield return new(CompanyTechnologyKind.ChipArchitecture, chip.Spec.InstructionSet.Id, 0, OpenSource: Open(chip.Spec.InstructionSet.Id));
        }
        foreach (var holding in own.Where(g => g.Any(WorldTechOpenSource.HasTitle))) {
            var definition = WorldTechCatalog.BuiltIn.Find(holding.Key);
            if (definition?.Domain == "processor_architecture")
                yield return new(CompanyTechnologyKind.ChipArchitecture, holding.Key, 0, OpenSource: Open(holding.Key));
        }
        if (studio != null) yield break;
        for (int i = 0; i < Engines.Count; i++) {
            var engine = Engines[i];
            if (!engine.IsDeveloping) yield return new(CompanyTechnologyKind.Engine, "player-engine/" + i, 0,
                OpenSource: engine.BizModel == EngineBizModel.OpenSource);
        }
        if (OsProduct.Release is {} embedded && embedded.Revision > OsProduct.LastTransferredRevision)
            yield return new(CompanyTechnologyKind.OperatingSystem, "player-os", 0, InstalledDevices: OsProduct.LicensedBase,
                OpenSource: embedded.Distribution == IndustryOsDistribution.OpenCore);
    }

    private int RivalOtherCommercialProducts(AIStudio studio)
    {
        int id = CompetitorCompanyId(studio.Name);
        var products = new HashSet<string>(Industry.F22CommercialProducts.GetValueOrDefault(id) ?? [], StringComparer.Ordinal);
        if (FindRivalFirm(studio.Name)?.Manufacturing is {} factory)
            foreach (var device in factory.Models.Where(p => p.FirstSale?.HardwareGross > 0 || p.LastSale?.HardwareGross > 0))
                products.Add("hardware/" + device.Id);
        var paid = Industry.TechnologyLicenses.Where(l => l.Seller == TechParty(studio)).Select(l => l.TechId).ToHashSet(StringComparer.Ordinal);
        products.UnionWith(PublishedTechnologyEvidence(studio).Where(t => paid.Contains(t.Id)).Select(t => t.Id));
        return products.Count;
    }

    private int PlayerOtherCommercialProducts()
    {
        if (!HasIndustryCampaign) return 0;
        var products = new HashSet<string>(Industry.F22CommercialProducts.GetValueOrDefault(0) ?? [], StringComparer.Ordinal);
        foreach (var device in Hardware.Products.Where(p => p.FirstSale?.HardwareGross > 0 || p.LastSale?.HardwareGross > 0))
            products.Add("hardware/" + device.Id);
        if (OsProduct.Statement?.Royalties > 0 || GetCompanyFinance().LicenseReceipts.Any(r => r.Id == "player-os")) products.Add("player-os");
        foreach (var row in Industry.TechnologyLicenses.Where(l => l.Seller == PlayerTechCompany && l.Paid > 0)) {
            if (TechAvailability.IsLanguageAvailable(row.TechId) || OsProjects.FindProduct(row.TechId) != null ||
                HardwareDevelopment.Chips.Any(p => p.Spec.OwnerId == PlayerTechCompany && p.PublishedMonth <= GameMonth &&
                    (p.Id == row.TechId || p.Spec.Architecture.Id == row.TechId || p.Spec.InstructionSet.Id == row.TechId)) ||
                WorldTechCatalog.BuiltIn.Find(row.TechId)?.Domain == "processor_architecture") products.Add(row.TechId);
        }
        return products.Count;
    }
}
