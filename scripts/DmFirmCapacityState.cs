using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record DmFirmAssemblyInvestment(int CompanyId, int Model, int LineId, int Process,
    int SignedMonth, int ReadyMonth, decimal Paid, int InstalledMonth = 0);

public sealed record DmFirmDesktopValidation(int CompanyId, int Model, int Month, string ProjectId,
    int SignedMonth, string DiscoveryId, string DesignDigest, string Target);

public sealed class DmFirmCapacityState
{
    public List<DmFirmAssemblyInvestment> Investments { get; set; } = new();
    public List<DmFirmDesktopValidation> DesktopValidations { get; set; } = new();

    internal void Validate(int month)
    {
        if (Investments == null || Investments.Any(row => row == null || row.CompanyId <= 0 || row.Model <= 0 ||
                row.LineId <= 0 || row.Process is < 1 or > 8 || row.SignedMonth <= 0 || row.SignedMonth > month ||
                row.ReadyMonth <= row.SignedMonth || row.Paid <= 0 || row.InstalledMonth < 0 ||
                row.InstalledMonth != 0 && (row.InstalledMonth < row.ReadyMonth || row.InstalledMonth > month)) ||
            Investments.Select(row => row.LineId).Distinct().Count() != Investments.Count ||
            Investments.Where(row => row.InstalledMonth == 0).Select(row => row.CompanyId).Distinct().Count() !=
                Investments.Count(row => row.InstalledMonth == 0))
            throw new JsonException("Invalid firm capacity evidence or investment");
        if (DesktopValidations == null || DesktopValidations.Any(row => row == null || row.CompanyId <= 0 || row.Model <= 0 ||
                row.Month <= 0 || row.Month > month || row.SignedMonth <= 0 || row.SignedMonth >= row.Month ||
                row.Target != "computer.business" || row.ProjectId != System.FormattableString.Invariant($"research/{row.CompanyId}/mask/{row.SignedMonth}") ||
                row.DiscoveryId != row.ProjectId + "/discovery" ||
                row.DesignDigest is not { Length: 64 } || row.DesignDigest.Any(c => !System.Uri.IsHexDigit(c))) ||
            DesktopValidations.Select(row => (row.CompanyId, row.Model)).Distinct().Count() != DesktopValidations.Count ||
            DesktopValidations.Select(row => row.ProjectId).Distinct().Count() != DesktopValidations.Count)
            throw new JsonException("Invalid desktop validation evidence");
    }
}

public sealed partial class DmEnterpriseState
{
    public DmFirmCapacityState Capacity { get; set; } = new();

    partial void ValidateCapacity(int committedMonth)
    {
        if (Capacity == null) throw new JsonException("Missing firm capacity state");
        Capacity.Validate(committedMonth);
    }
}
