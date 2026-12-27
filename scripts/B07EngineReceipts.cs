using System;
using System.Globalization;
using System.Text.Json;

public partial class GameManager
{
    internal const string B07EngineReceiptPrefix = "engine_contract/";

    private static bool B07ValidateEngineReceipt(WorldTechEvidence row, int month)
    {
        if (!row.EvidenceId.StartsWith(B07EngineReceiptPrefix, StringComparison.Ordinal)) return false;

        // Renewals replace the live subscription and cancellation removes it. The historical
        // receipt carries the signed model and paid month needed to validate its own term.
        var parts = row.EvidenceId.Split('/', 6);
        if (parts.Length != 6 || !Enum.TryParse<EngineBizModel>(parts[1], out var model) || Enum.GetName(model) != parts[1] ||
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out _) ||
            !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out int generation) || generation <= 0 ||
            !int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out int paidThrough) || paidThrough > month ||
            paidThrough == int.MaxValue || row.Month != paidThrough || parts[5] != row.CompanyId ||
            row.SourceCompanyId != PlayerTechCompany || row.Source != TechnologyLicenseSource ||
            row.Kind != WorldTechEvidenceKind.Acquisition ||
            row.LicenseEndMonth != (model == EngineBizModel.Subscription ? paidThrough + 1 : (int?)null))
            throw new JsonException("Invalid engine module license receipt.");
        return true;
    }
}
