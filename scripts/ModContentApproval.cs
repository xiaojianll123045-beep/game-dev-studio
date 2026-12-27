using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

internal static class ModContentApproval
{
    private static readonly object ReceiptWriteLock = new();

    // File names and contents are part of the approval. Installation times, directory order and location are not.
    internal static string Revision(string folder)
    {
        try
        {
            var root = new DirectoryInfo(folder);
            if (!root.Exists || (root.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            AppendFiles(root, root.FullName, digest);
            return Convert.ToHexString(digest.GetHashAndReset());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    private static void AppendFiles(DirectoryInfo directory, string root, IncrementalHash digest)
    {
        Span<byte> length = stackalloc byte[sizeof(int)];
        foreach (var entry in directory.EnumerateFileSystemInfos().OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked Mod content");
            if (entry is DirectoryInfo child) { AppendFiles(child, root, digest); continue; }
            string relative = Path.GetRelativePath(root, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
            var name = Encoding.UTF8.GetBytes(relative);
            BinaryPrimitives.WriteInt32BigEndian(length, name.Length);
            digest.AppendData(length);
            digest.AppendData(name);
            using var file = File.OpenRead(entry.FullName);
            digest.AppendData(SHA256.HashData(file));
        }
    }

    private static string Receipt(string store, string id) =>
        Path.Combine(store, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id))) + ".sha256");

    internal static bool Matches(string store, string id, string revision)
    {
        if (revision == null) return false;
        try
        {
            using var file = File.Open(Receipt(store, id), FileMode.Open, System.IO.FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(file);
            return reader.ReadToEnd() == revision;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static bool Remember(string store, string id, string folder, string shownRevision)
    {
        if (shownRevision == null || shownRevision != Revision(folder)) return false;
        string receipt = Receipt(store, id);
        string temp = receipt + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(store);
            File.WriteAllText(temp, shownRevision);
            lock (ReceiptWriteLock)
            {
                File.Move(temp, receipt, true);
            }
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            try { File.Delete(temp); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
