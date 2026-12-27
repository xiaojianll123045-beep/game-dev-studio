using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using IoAccess = System.IO.FileAccess;

public partial class WorldAnnualCacheStore : Node
{
    private const string CacheDirectory = "user://world_annual_cache";
    private const string EntryPrefix = "entry-";
    private const string EntrySuffix = ".wac";
    private const int FormatVersion = 1;
    private const uint Magic = 0x31434157; // WAC1
    private const int MaxHeaderBytes = 8192;
    private const int DigestBytes = 32;
    private static readonly object Gate = new();
    private static readonly Identity SeedIdentity = new(1, "default-seed", 0, "seed", "seed");
    private static ulong? _defaultSeed;
    private static bool _workerCacheAccess;
    private bool _numericPruned;

    public readonly record struct Identity(int CacheVersion, string GameVersion, ulong WorldSeed,
        string NumericFingerprint, string ModFingerprint);

    public static Identity CreateIdentity(ulong worldSeed, string numericFingerprint, string modFingerprint) =>
        new(FormatVersion, ModManager.GameVersion, worldSeed, numericFingerprint, modFingerprint);

    public override void _Ready()
    {
        _workerCacheAccess = AnnualWorker.IsWorkerLaunch();
        if (_workerCacheAccess)
        {
            SetProcess(false);
            return;
        }
        // The game and format versions are known before the catalog is available.
        SetProcess(PruneEntries(null, null));
    }

    public override void _Process(double delta)
    {
        if (!DlcManager.HasScanned) return;
        if (_numericPruned && !SteamManager.Initialized) return;
        try
        {
            // Init reads the enabled configuration and scans manifests. Applying Mods
            // and opening a career are left to the existing game entry points.
            if (SteamManager.Initialized) ModManager.Init();
            var supported = new HashSet<string>(StringComparer.Ordinal)
            {
                WorldAnnualEngine.CacheNumericFingerprint(WorldAnnualEngine.FictionalLanguageRulesVersion),
                WorldAnnualEngine.CacheNumericFingerprint(),
                WorldAnnualEngine.CacheNumericFingerprint(WorldAnnualEngine.PooledRulesVersion)
            };
            PruneEntries(supported, SteamManager.Initialized ? GameManager.AnnualOpeningModFingerprint() : null);
            _numericPruned = true;
            if (SteamManager.Initialized) SetProcess(false);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[World annual cache] Startup compatibility check skipped: {ex.Message}");
            SetProcess(false);
        }
    }

    public static bool TryLoad<T>(string key, Identity identity, out T value, JsonSerializerOptions options = null)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(key) || !IsCurrent(identity)) return false;
        lock (Gate)
        {
            try { return TryRead(EntryPath(key, identity), identity, out value, options); }
            catch (Exception ex) when (IsCacheFailure(ex)) { return false; }
        }
    }

    public static bool TrySave<T>(string key, Identity identity, T value, JsonSerializerOptions options = null)
    {
        if (string.IsNullOrWhiteSpace(key) || !IsCurrent(identity) || value is null) return false;
        lock (Gate)
        {
            try { return TryWrite(EntryPath(key, identity), identity, value, options, overwrite: true); }
            catch (Exception ex) when (IsCacheFailure(ex)) { return false; }
        }
    }

    internal static void RemoveEntry(string key, Identity identity)
    {
        lock (Gate)
        {
            string path = EntryPath(key, identity);
            try
            {
                if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    throw new IOException("Unexpected annual cache entry type");
                File.Delete(path);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    /// <summary>Clears the published history entries and reports whether all could be removed.</summary>
    public static bool ClearHistory()
    {
        lock (Gate)
        {
            bool cleared = true;
            try
            {
                foreach (string path in Directory.EnumerateFileSystemEntries(CacheRoot(), EntryPrefix + "*" + EntrySuffix))
                {
                    if (!IsEntryName(Path.GetFileName(path))) continue;
                    try
                    {
                        FileAttributes attributes = File.GetAttributes(path);
                        if ((attributes & FileAttributes.ReparsePoint) != 0) cleared = false;
                        else if ((attributes & FileAttributes.Directory) == 0) File.Delete(path);
                    }
                    catch (FileNotFoundException) { }
                    catch (Exception ex) when (IsCacheFailure(ex)) { cleared = false; }
                }
            }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) when (IsCacheFailure(ex)) { return false; }
            return cleared;
        }
    }

    /// <summary>Reuses the profile default across openings and sessions. An I/O failure uses a process-local seed.</summary>
    public static ulong GetOrCreateDefaultWorldSeed()
    {
        lock (Gate)
        {
            if (_defaultSeed is ulong existing) return existing;
            ulong seed = BinaryPrimitives.ReadUInt64LittleEndian(System.Security.Cryptography.RandomNumberGenerator.GetBytes(sizeof(ulong)));
            try
            {
                string path = Path.Combine(CacheRoot(), "default-seed.wac");
                if (TryRead(path, SeedIdentity, out ulong stored, null)) seed = stored;
                else if (!TryWrite(path, SeedIdentity, seed, null, overwrite: false) &&
                    TryRead(path, SeedIdentity, out stored, null)) seed = stored;
            }
            catch (Exception ex) when (IsCacheFailure(ex)) { }
            _defaultSeed = seed;
            return seed;
        }
    }

    /// <summary>Prunes entries against initialized inputs. A null fingerprint leaves that field unchecked.</summary>
    public static void PruneIncompatible(string numericFingerprint, string modFingerprint) =>
        PruneEntries(numericFingerprint == null ? null : new HashSet<string>(StringComparer.Ordinal) { numericFingerprint }, modFingerprint);

    private static bool PruneEntries(IReadOnlySet<string> numericFingerprints, string modFingerprint)
    {
        if (_workerCacheAccess) return false;
        lock (Gate)
        {
            bool compatibleEntriesRemain = false;
            try
            {
                string directory = CacheRoot();
                if (!Directory.Exists(directory)) return false;
                string version = ModManager.GameVersion;
                foreach (string path in Directory.EnumerateFiles(directory, EntryPrefix + "*" + EntrySuffix))
                {
                    if (!IsEntryName(Path.GetFileName(path))) continue;
                    try
                    {
                        Identity stored;
                        using (var stream = OpenRead(path)) stored = ReadHeader(stream);
                        if (stored.CacheVersion != FormatVersion || stored.GameVersion != version ||
                            (numericFingerprints != null && !numericFingerprints.Contains(stored.NumericFingerprint)) ||
                            (modFingerprint != null && stored.ModFingerprint != modFingerprint))
                            DeleteCacheFile(path);
                        else compatibleEntriesRemain = true;
                    }
                    catch (Exception ex) when (IsInvalidData(ex)) { DeleteCacheFile(path); }
                    catch (Exception ex) when (IsCacheFailure(ex)) { }
                }
            }
            catch (Exception ex) when (IsCacheFailure(ex)) { }
            return compatibleEntriesRemain;
        }
    }

    private static bool TryRead<T>(string path, Identity identity, out T value, JsonSerializerOptions options)
    {
        value = default;
        try
        {
            using var stream = OpenRead(path);
            if (ReadHeader(stream) != identity) throw new InvalidDataException("Annual cache identity mismatch.");
            Span<byte> expected = stackalloc byte[DigestBytes];
            stream.ReadExactly(expected);
            long payload = stream.Position;
            Span<byte> digest = stackalloc byte[DigestBytes];
            if (payload >= stream.Length || SHA256.HashData(stream, digest) != DigestBytes ||
                !expected.SequenceEqual(digest))
                throw new InvalidDataException("Annual cache checksum mismatch.");
            stream.Position = payload;
            using var gzip = new GZipStream(stream, CompressionMode.Decompress);
            T result = JsonSerializer.Deserialize<T>(gzip, options);
            if (result is null) throw new InvalidDataException("Missing annual cache payload.");
            value = result;
            return true;
        }
        catch (Exception ex) when (IsInvalidData(ex))
        {
            // A live parent may replace a damaged entry after the worker opened it.
            if (!_workerCacheAccess) DeleteCacheFile(path);
            return false;
        }
        catch (Exception ex) when (IsCacheFailure(ex)) { return false; }
    }

    private static bool TryWrite<T>(string path, Identity identity, T value, JsonSerializerOptions options, bool overwrite)
    {
        string temporary = null;
        try
        {
            byte[] header = JsonSerializer.SerializeToUtf8Bytes(identity);
            if (header.Length > MaxHeaderBytes) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            using (var stream = new FileStream(temporary, FileMode.CreateNew, IoAccess.ReadWrite, FileShare.None))
            {
                Span<byte> prefix = stackalloc byte[8];
                BinaryPrimitives.WriteUInt32LittleEndian(prefix, Magic);
                BinaryPrimitives.WriteInt32LittleEndian(prefix[4..], header.Length);
                stream.Write(prefix);
                stream.Write(header);
                long digestOffset = stream.Position;
                Span<byte> digest = stackalloc byte[DigestBytes];
                digest.Clear();
                stream.Write(digest);
                // Hash exactly the compressed payload, including the GZip trailer, as it is written.
                using var hash = SHA256.Create();
                using var sink = new CryptoStream(stream, hash, CryptoStreamMode.Write, leaveOpen: true);
                using (var gzip = new GZipStream(sink, CompressionLevel.Fastest, leaveOpen: true))
                    JsonSerializer.Serialize(gzip, value, options);
                sink.FlushFinalBlock();
                hash.Hash.AsSpan().CopyTo(digest);
                stream.Position = digestOffset;
                stream.Write(digest);
                stream.Flush(flushToDisk: true);
            }
            // Both paths are in the same directory. The published file is never opened for writing.
            File.Move(temporary, path, overwrite);
            return true;
        }
        catch (Exception ex) when (IsCacheFailure(ex)) { return false; }
        finally { if (temporary != null) DeleteCacheFile(temporary); }
    }

    private static Identity ReadHeader(FileStream stream)
    {
        Span<byte> prefix = stackalloc byte[8];
        stream.ReadExactly(prefix);
        int length = BinaryPrimitives.ReadInt32LittleEndian(prefix[4..]);
        if (BinaryPrimitives.ReadUInt32LittleEndian(prefix) != Magic || length <= 0 || length > MaxHeaderBytes ||
            stream.Length - stream.Position <= length + DigestBytes)
            throw new InvalidDataException("Invalid annual cache header.");
        Span<byte> header = stackalloc byte[length];
        stream.ReadExactly(header);
        var identity = JsonSerializer.Deserialize<Identity>(header);
        if (!HasFingerprints(identity)) throw new InvalidDataException("Incomplete annual cache identity.");
        return identity;
    }

    private static bool HasFingerprints(Identity identity) => !string.IsNullOrWhiteSpace(identity.GameVersion) &&
        !string.IsNullOrWhiteSpace(identity.NumericFingerprint) && !string.IsNullOrWhiteSpace(identity.ModFingerprint);

    private static bool IsCurrent(Identity identity) => HasFingerprints(identity) &&
        identity.CacheVersion == FormatVersion && identity.GameVersion == ModManager.GameVersion;

    private static string EntryPath(string key, Identity identity)
    {
        // A digest keeps the caller key out of the filesystem and lets seeds coexist.
        byte[] encoded = JsonSerializer.SerializeToUtf8Bytes(new { Key = key, Identity = identity });
        return Path.Combine(CacheRoot(), EntryPrefix + Convert.ToHexString(SHA256.HashData(encoded)) + EntrySuffix);
    }

    private static bool IsEntryName(string name)
    {
        if (name.Length != EntryPrefix.Length + DigestBytes * 2 + EntrySuffix.Length ||
            !name.StartsWith(EntryPrefix, StringComparison.Ordinal) || !name.EndsWith(EntrySuffix, StringComparison.Ordinal))
            return false;
        foreach (char digit in name.AsSpan(EntryPrefix.Length, DigestBytes * 2))
            if (!Uri.IsHexDigit(digit)) return false;
        return true;
    }

    private static string CacheRoot()
    {
        string path = ProjectSettings.GlobalizePath(CacheDirectory);
        var directory = new DirectoryInfo(path);
        if (directory.LinkTarget != null || (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0))
            throw new IOException("The annual cache directory cannot be a filesystem link.");
        return directory.FullName;
    }

    private static FileStream OpenRead(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The annual cache entry cannot be a filesystem link.");
        return new FileStream(path, FileMode.Open, IoAccess.Read, FileShare.Read | FileShare.Delete);
    }

    private static void DeleteCacheFile(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsInvalidData(Exception ex) => ex is InvalidDataException or EndOfStreamException or JsonException;
    private static bool IsCacheFailure(Exception ex) => IsInvalidData(ex) || ex is IOException or UnauthorizedAccessException
        or ArgumentException or InvalidOperationException or NotSupportedException;
}
