using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

public partial class GameManager
{
    private const string DmFirmHouseholdDesktopTarget = "computer.business";
    private const string DmFirmDesktopFormTech = "device.Desktop";

    private static bool DmFirmHouseholdDesktop(IndustryHardwareBlueprint board) =>
        board is { Form: IndustryDevice.Desktop, Workstation: false };

    // A private design trial may be missing its own form only. The published prerequisites
    // and every other technology used by the actual bill of materials must already exist.
    private string MissingDmDesktopTechnology(IndustryHardwareBlueprint board)
    {
        if (!DmFirmHouseholdDesktop(board) || WorldTechCatalog.BuiltIn.Find(DmFirmDesktopFormTech) is not { } form)
            return DmFirmDesktopFormTech;
        foreach (string required in form.Prerequisites.Concat(RivalProductTechnologies(board))) {
            if (required == DmFirmDesktopFormTech) continue;
            if (!WorldTechnology.IsAvailable(required) || WorldTechnology.FirstEvidence(required)?.Month is int discovered && discovered > GameMonth)
                return required;
        }
        return null;
    }

    private static string DmDesktopDesignDigest(IndustryHardwareBlueprint board) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(board with { Price = 0 })));

    private bool DmDesktopResearchMatches(IndustryRivalFirm firm, IndustryHardwareProduct model,
        DmFirmDesktopValidation proof, IndependentResearchProject study)
    {
        if (proof == null || study == null || !DmFirmHouseholdDesktop(model.Blueprint) || model.Blueprint is not { Asic: true, ChipId: null } ||
            proof.CompanyId != CompetitorCompanyId(firm.Name) || proof.Model != model.Id ||
            proof.ProjectId != model.MaskResearchProjectId || proof.ProjectId != study.ProjectId ||
            study.LegalCompanyId != proof.CompanyId || study.CompanyId != RivalTechCompany(firm.Name) ||
            proof.Target != DmFirmHouseholdDesktopTarget || study.SignedMonth != proof.SignedMonth ||
            proof.SignedMonth >= proof.Month || proof.Month != model.LaunchMonth ||
            proof.Month > GameMonth || study.CompletedMonth != proof.Month || !PaidRivalMask(study) ||
            proof.ProjectId != FormattableString.Invariant($"research/{proof.CompanyId}/mask/{proof.SignedMonth}") ||
            proof.DiscoveryId != proof.ProjectId + "/discovery" || study.EvidenceId != proof.DiscoveryId ||
            proof.DesignDigest != DmDesktopDesignDigest(model.Blueprint) ||
            MissingDmDesktopTechnology(model.Blueprint) != null) return false;
        return WorldTechnology.Receipt("hardware_design", proof.DiscoveryId) is { Kind: WorldTechEvidenceKind.Actual, Source: "ai_research" } receipt &&
            receipt.CompanyId == study.CompanyId && receipt.Month == proof.Month &&
            study.Payments.Count(payment => payment.Purpose == "nre" && payment.Resource == "cash" &&
                payment.Month > proof.SignedMonth && payment.Month <= proof.Month && payment.Charge > 0 &&
                payment.ReceiptId == proof.ProjectId + "/payment/1" && payment.CashVoucherIndex is >= 0 &&
                payment.BeforeRemainder is decimal beforeTail && payment.AfterRemainder is decimal afterTail &&
                (decimal)payment.Before + beforeTail - ((decimal)payment.After + afterTail) == payment.CashCharge) == 1;
    }

    private bool CanUseValidatedDmDesktop(IndustryRivalFirm firm, IndustryHardwareBlueprint board)
    {
        if (firm == null || !DmFirmHouseholdDesktop(board) || WorldTechnology.IsAvailable(DmFirmDesktopFormTech) ||
            DynamicMarket?.Enterprise?.Capacity?.DesktopValidations is not { Count: > 0 } proofs ||
            firm.Manufacturing?.Models.Find(model => ReferenceEquals(model.Blueprint, board)) is not { } sku) return false;
        int company = CompetitorCompanyId(firm.Name);
        var matches = proofs.Where(row => row.CompanyId == company && row.Model == sku.Id).Take(2).ToArray();
        return matches.Length == 1 && proofs.Count(row => row.ProjectId == matches[0].ProjectId) == 1 &&
            DmDesktopResearchMatches(firm, sku, matches[0], Industry.IndependentResearch?.Projects.GetValueOrDefault(matches[0].ProjectId));
    }

    private void RecordValidatedDmDesktop(IndustryRivalFirm firm, IndustryHardwareProduct model, IndependentResearchProject study)
    {
        var state = OpenDmFirmCapacity ?? throw new InvalidOperationException("Desktop validation outside enterprise month");
        var proof = new DmFirmDesktopValidation(study.LegalCompanyId, model.Id, GameMonth, study.ProjectId,
            study.SignedMonth, study.EvidenceId, DmDesktopDesignDigest(model.Blueprint), DmFirmHouseholdDesktopTarget);
        if (!DmDesktopResearchMatches(firm, model, proof, study) || state.DesktopValidations.Any(row =>
            row.ProjectId == proof.ProjectId || row.CompanyId == proof.CompanyId && row.Model == proof.Model))
            throw new InvalidOperationException("Invalid or duplicate paid desktop validation");
        state.DesktopValidations.Add(proof);
        ObserveDmFirmDesktop(firm, "verified-design", new { proof.ProjectId, proof.DiscoveryId, proof.Model });
    }
}
