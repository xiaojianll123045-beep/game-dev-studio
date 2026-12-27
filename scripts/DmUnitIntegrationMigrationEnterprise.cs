using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record DmEnterpriseMigrationReceipt(int SourceFormat, string SourceSha256,
    int SourceClockMonth, int SourceKernelMonth);

public sealed partial class DmEnterpriseState : IJsonOnSerializing, IJsonOnDeserializing
{
    internal const int CurrentRulesVersion = 1;
    [JsonRequired] public int EnterpriseRulesVersion { get; set; } = CurrentRulesVersion;
    [JsonRequired] public int EffectiveMonth { get; set; }
    [JsonRequired] public int LastCommittedMonth { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DmEnterpriseMigrationReceipt Migration { get; set; }
    [JsonIgnore] internal int? OpenMonth { get; private set; }

    void IJsonOnDeserializing.OnDeserializing()
    {
        Units = null;
        Prefix = null;
        Risk = null;
        Capacity = null;
    }

    void IJsonOnSerializing.OnSerializing()
    {
        if (OpenMonth.HasValue) throw new InvalidOperationException("Cannot serialize an open enterprise month");
    }

    internal bool Begin(int month, int kernelMonth)
    {
        if (OpenMonth == month) return false;
        if (OpenMonth.HasValue || LastCommittedMonth != kernelMonth || (long)kernelMonth + 1 != month || month < EffectiveMonth)
            throw new InvalidOperationException("Enterprise settlement must advance one committed month at a time");
        OpenMonth = month;
        return true;
    }

    internal void Commit(int month)
    {
        if (LastCommittedMonth == month && !OpenMonth.HasValue) return;
        if (OpenMonth != month) throw new InvalidOperationException("No matching enterprise month to commit");
        ValidateBooks(month);
        LastCommittedMonth = month;
        OpenMonth = null;
    }

    internal void Validate(int kernelMonth)
    {
        if (EnterpriseRulesVersion != CurrentRulesVersion || OpenMonth.HasValue || LastCommittedMonth != kernelMonth ||
            EffectiveMonth < 1 || EffectiveMonth > (long)LastCommittedMonth + 1 ||
            (Migration == null ? EffectiveMonth != 1 : !DmUnitIntegrationMigration.ValidEnterpriseReceipt(Migration, EffectiveMonth)))
            throw new JsonException("Invalid enterprise rules, migration, or committed watermark");
        ValidateBooks(kernelMonth);
    }

    private void ValidateBooks(int month)
    {
        ValidateUnits(month);
        ValidatePrefix(month);
        ValidateRisk(month);
        ValidateCapacity(month);
        ValidateDmFirmHardwareStockout(month);
    }

    partial void ValidateUnits(int committedMonth);
    partial void ValidatePrefix(int committedMonth);
    partial void ValidateRisk(int committedMonth);
    partial void ValidateCapacity(int committedMonth);
    partial void ValidateDmFirmHardwareStockout(int month);
}

internal static partial class DmUnitIntegrationMigration
{
    private static void UpgradeEnterprise(JsonElement original, SavedStudioClock clock, IndustryKernelState kernel, int sourceFormat)
    {
        var market = kernel.DynamicMarket;
        if (market.Version != DmCoreState.ConsumerVersion || market.Enterprise != null || kernel.InFlight.HasValue)
            throw new JsonException("Enterprise migration requires a committed consumer-era save");

        var bytes = Utf8.GetBytes(original.GetRawText());
        string hash = Convert.ToHexString(SHA256.HashData(bytes));
        var receipt = new DmEnterpriseMigrationReceipt(sourceFormat, hash, clock.Month, kernel.Month);
        var next = new DmEnterpriseState
        {
            EffectiveMonth = checked(kernel.Month + 1),
            LastCommittedMonth = kernel.Month,
            Migration = receipt
        };
        string before = kernel.Digest();
        try
        {
            market.Enterprise = next;
            market.Version = DmCoreState.CurrentVersion;
            try { market.Validate(kernel.Month); }
            finally
            {
                market.Version = DmCoreState.ConsumerVersion;
                market.Enterprise = null;
            }
            if (kernel.Digest() != before)
                throw new JsonException("Enterprise migration changed the legacy kernel ledger");
            PreserveCheckpoint(hash, bytes);
        }
        catch (Exception error)
        {
            throw new InvalidDataException($"Enterprise migration failed for {hash} at M{kernel.Month}: {error.Message}", error);
        }
        market.Enterprise = next;
        market.Version = DmCoreState.CurrentVersion;
    }

    internal static bool ValidEnterpriseReceipt(DmEnterpriseMigrationReceipt receipt, int effectiveMonth) =>
        receipt.SourceFormat is DmCoreState.LegacyVersion or DmCoreState.ConsumerVersion &&
        ValidHash(receipt.SourceSha256) && receipt.SourceKernelMonth >= 0 &&
        receipt.SourceClockMonth >= receipt.SourceKernelMonth &&
        (long)receipt.SourceKernelMonth + 1 == effectiveMonth;

    internal static byte[] ReadEnterpriseRollbackCheckpoint(DmEnterpriseMigrationReceipt receipt)
    {
        if (receipt == null || receipt.SourceKernelMonth == int.MaxValue ||
            !ValidEnterpriseReceipt(receipt, receipt.SourceKernelMonth + 1))
            throw new InvalidDataException("No valid enterprise rollback checkpoint reference");
        return ReadCheckpoint(receipt.SourceSha256);
    }
}
