using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Provenance of a format upgrade. The original JSON remains a separate checkpoint.
public sealed record DmUnitMigrationReceipt(int RuleVersion, string SourceSha256,
    int SourceClockMonth, int SourceKernelMonth, int SourceMarketMonth);

internal static partial class DmUnitIntegrationMigration
{
    internal const int RuleVersion = 1;
    internal const string MarketPath = "/industryCampaign/Kernel/DynamicMarket";
    private const string CheckpointFolder = "user://studios/.dm-unit-checkpoints/";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static bool HasMarketBlock(JsonElement root) =>
        root.TryGetProperty("industryCampaign", out var campaign) &&
        campaign.TryGetProperty(nameof(IndustryCampaignData.Kernel), out var kernel) &&
        kernel.TryGetProperty(nameof(IndustryKernelState.DynamicMarket), out _);

    internal static void Upgrade(JsonElement original, SavedStudioClock clock, IndustryKernelState kernel)
    {
        var market = kernel.DynamicMarket;
        if (market.Version == DmCoreState.CurrentVersion) return;
        if (market.Version == DmCoreState.ConsumerVersion)
        {
            UpgradeEnterprise(original, clock, kernel, DmCoreState.ConsumerVersion);
            return;
        }
        if (market.Version != DmCoreState.LegacyVersion || kernel.InFlight.HasValue)
            throw new JsonException("Dynamic market migration requires a committed legacy state");

        // The already-validated candidate owns the complete legacy books and receipts.
        // Upgrade only the schema and provenance, without converting any balance or ID.
        var bytes = Utf8.GetBytes(original.GetRawText());
        string hash = Convert.ToHexString(SHA256.HashData(bytes));
        var before = kernel.Digest();
        var receipt = new DmUnitMigrationReceipt(RuleVersion, hash, clock.Month, kernel.Month, market.LastClosedMonth);
        var countryUnits = new DmCountryUnitState();
        try
        {
            market.Version = DmCoreState.ConsumerVersion;
            market.UnitRulesVersion = RuleVersion;
            market.UnitMigration = receipt;
            market.CountryUnits = countryUnits;
            market.Validate(kernel.Month);
            market.Version = DmCoreState.LegacyVersion;
            market.UnitRulesVersion = 0;
            market.UnitMigration = null;
            market.CountryUnits = null;
            if (kernel.Digest() != before)
                throw new JsonException("Migration changed the legacy kernel ledger");
            PreserveCheckpoint(hash, bytes);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"Dynamic market migration failed for {hash} at M{kernel.Month}: {ex.Message}", ex);
        }

        market.Version = DmCoreState.ConsumerVersion;
        market.UnitRulesVersion = RuleVersion;
        market.UnitMigration = receipt;
        market.CountryUnits = countryUnits;
        UpgradeEnterprise(original, clock, kernel, DmCoreState.LegacyVersion);
    }

    internal static void Validate(DmUnitMigrationReceipt receipt, int kernelMonth, int marketMonth)
    {
        if (receipt is null) return; // A new game has no predecessor.
        if (receipt.RuleVersion != RuleVersion || !ValidHash(receipt.SourceSha256) ||
            receipt.SourceKernelMonth < 0 || receipt.SourceKernelMonth > kernelMonth ||
            receipt.SourceClockMonth < receipt.SourceKernelMonth || receipt.SourceMarketMonth < -1 ||
            receipt.SourceMarketMonth > receipt.SourceKernelMonth || receipt.SourceMarketMonth > marketMonth)
            throw new JsonException("Invalid dynamic market migration receipt");
    }

    // An explicit rollback caller must start from this verified source and use legacy rules.
    // Reading the checkpoint never overwrites the migrated save.
    internal static byte[] ReadRollbackCheckpoint(DmUnitMigrationReceipt receipt)
    {
        if (receipt == null || receipt.RuleVersion != RuleVersion || !ValidHash(receipt.SourceSha256))
            throw new InvalidDataException("No valid dynamic market rollback checkpoint reference");
        return ReadCheckpoint(receipt.SourceSha256);
    }

    private static byte[] ReadCheckpoint(string hash)
    {
        string path = CheckpointPath(hash);
        var bytes = File.ReadAllBytes(path);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != hash)
            throw new InvalidDataException($"Dynamic market rollback checkpoint changed: {hash}");
        return bytes;
    }

    private static string CheckpointPath(string hash) => StudioSaveLibrary.FullPath(CheckpointFolder + hash + ".json");

    private static bool ValidHash(string hash)
    {
        if (hash?.Length != 64) return false;
        foreach (char c in hash)
            if (c is not (>= '0' and <= '9' or >= 'A' and <= 'F')) return false;
        return true;
    }

    private static void PreserveCheckpoint(string hash, byte[] bytes)
    {
        string target = CheckpointPath(hash);
        string directory = Path.GetDirectoryName(target);
        Directory.CreateDirectory(directory);
        if (!File.Exists(target))
        {
            string temp = Path.Combine(directory, Path.GetRandomFileName() + ".tmp");
            bool created = false;
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None))
                {
                    created = true;
                    stream.Write(bytes);
                    stream.Flush(flushToDisk: true);
                }
                try { File.Move(temp, target, overwrite: false); }
                catch (IOException) when (File.Exists(target)) { } // Another load retained the same source.
            }
            finally
            {
                if (created && File.Exists(temp)) File.Delete(temp);
            }
        }
        _ = ReadCheckpoint(hash);
    }
}
