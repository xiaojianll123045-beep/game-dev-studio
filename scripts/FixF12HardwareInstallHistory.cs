using System;
using System.Collections.Generic;

public sealed record FixF12HardwareInstallation(string SystemId, int MajorVersion, int Month);

public sealed partial record IndustryHardwareSystemSale
{
    public IReadOnlyList<FixF12HardwareInstallation> PriorInstallations { get; init; } = Array.Empty<FixF12HardwareInstallation>();

    internal FixF12HardwareInstallation InstallAt(int month)
    {
        int installed = OsInstallMonth ?? Month;
        if (installed <= month) return new(SystemId, MajorVersion, installed);
        for (int index = PriorInstallations.Count - 1; index >= 0; index--)
            if (PriorInstallations[index].Month <= month) return PriorInstallations[index];
        return new(null, 0, Month);
    }

    internal IndustryHardwareSystemSale WithInstall(string id, int major, int month, long units, string contract)
    {
        var history = new List<FixF12HardwareInstallation>(PriorInstallations);
        int previousMonth = OsInstallMonth ?? Month;
        if (previousMonth < month) history.Add(new(SystemId, MajorVersion, previousMonth));
        return this with { SystemId = id, MajorVersion = major, Units = units, OsInstallMonth = month,
            EnterpriseAgreementId = contract, PriorInstallations = history };
    }
}
