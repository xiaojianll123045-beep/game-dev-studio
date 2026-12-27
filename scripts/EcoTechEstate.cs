using System;
using System.Linq;
using System.Text.Json;

internal static class EcoTechEstate
{
    internal static bool ValidLicense(FixF11LicenseReceipt receipt, string buyer, string language, string publisher, int month) =>
        receipt.Buyer == buyer && receipt.Seller == publisher && receipt.Expires > month &&
        string.Equals(receipt.Language, language, StringComparison.OrdinalIgnoreCase);

    internal static bool SoldDivision(CompetitorCourtLot lot) => lot is
        { Kind: CompetitorLotKind.Division, Result: CompetitorLotResult.Sold, Seller: > 0, Winner: >= 0 } && lot.Seller != lot.Winner;
}

public sealed partial class TechAvailabilityState
{
    internal void ConveyPublications(bool systems, string from, string to)
    {
        var rights = systems ? _systems : _languages;
        foreach (string key in rights.Keys.Where(k => rights[k].CompanyId == from).ToArray())
            rights[key] = rights[key] with { CompanyId = to };
    }
}

public partial class GameManager
{
    // Called exclusively after the court has paid and conveyed the operating division.
    private void ConveyTechEstate(CompetitorCourtLot lot, string sellerName)
    {
        if (!EcoTechEstate.SoldDivision(lot)) return;
        var department = CourtDepartment(lot);
        if (department is not (EmpireKind.OS or EmpireKind.Compiler or EmpireKind.Software)) return;
        var seller = _competitor.Studios.Find(studio => studio.Name == sellerName);
        var buyer = lot.Winner == 0 ? null : RivalStudio(CourtName(lot.Winner));
        if (seller == null || lot.Winner != 0 && buyer == null) return;
        string from = CompetitorAI.IndustryStudioId(seller);
        string to = buyer == null ? ProductResearchCompany : CompetitorAI.IndustryStudioId(buyer);
        if (from == to) return;
        if (department == EmpireKind.Software)
        {
            var library = _rivalProductResearch.SoftwareLibrary;
            for (int i = library.Count - 1; i >= 0; i--)
            {
                var entry = library[i];
                if (entry.CompanyId != from) continue;
                if (buyer != null) library[i] = entry with { CompanyId = to };
                else
                {
                    _software.Library.Add(entry.Release);
                    library.RemoveAt(i);
                }
            }
            return;
        }
        if (department == EmpireKind.OS)
        {
            foreach (var product in OsProjects.Products.Where(p => p.CompanyId == from))
            {
                OsProjects.ReleaseProject(product)?.TransferTo(to);
                product.TransferTo(to);
            }
            TechAvailability.ConveyPublications(true, from, to);
            return;
        }
        var projects = LanguageResearch.Projects.Select(row => row.CompanyId == from && row.State == LanguageResearchState.Completed
            ? row with { CompanyId = to } : row).ToArray();
        LanguageResearch.LoadJson(JsonSerializer.Serialize(projects));
        TechAvailability.ConveyPublications(false, from, to);
        var licenses = F11Commerce.Licenses;
        for (int i = 0; i < licenses.Count; i++)
            if (licenses[i].Seller == from && licenses[i].Expires > GameMonth)
                licenses[i] = licenses[i] with { Seller = to };
    }
}
