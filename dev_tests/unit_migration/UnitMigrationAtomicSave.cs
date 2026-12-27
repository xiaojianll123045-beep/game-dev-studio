#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text;

public partial class UnitMigrationProbe
{
    private const int AccessDenied = unchecked((int)0x80070005);
    private const int SharingViolation = unchecked((int)0x80070020);

    private static void VerifyAtomicSave(GameManager game)
    {
        Check(OperatingSystem.IsWindows(), "the atomic replacement test requires Windows file-sharing semantics");
        const string directory = "user://atomic-save";
        const string source = directory + "/source.json";
        const string target = directory + "/target.json";
        string folder = StudioSaveLibrary.FullPath(directory);
        string targetFile = StudioSaveLibrary.FullPath(target);
        Check(!Directory.Exists(folder), "start with a fresh isolated atomic-save directory");
        Directory.CreateDirectory(folder);
        Check(game.QaUnitMigrationSave(source), "save the candidate through the formal save entry point");
        byte[] sourceBytes = File.ReadAllBytes(StudioSaveLibrary.FullPath(source));
        string original = Encoding.UTF8.GetString(sourceBytes);
        SaveFileIO.WriteAtomic(target, original);
        SameBytes(target, sourceBytes, "initial atomic write publishes the valid candidate byte for byte");
        CheckNoTemporaryFiles();

        // A trailing newline changes the replacement bytes without changing the valid campaign.
        string replacement = original + "\n";
        byte[] replacementBytes = Encoding.UTF8.GetBytes(replacement);
        using (File.Open(targetFile, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read))
        {
            SaveFileIO.ValidateForWrite(replacement);
            bool blocked = false;
            try { SaveFileIO.WriteAtomic(target, replacement); }
            catch (IOException error) when (error.HResult is SharingViolation or AccessDenied) { blocked = true; }
            catch (UnauthorizedAccessException error) when (error.HResult == AccessDenied) { blocked = true; }
            Check(blocked, "valid preflight is followed by a Windows replacement failure while delete sharing is denied");
            SameBytes(target, sourceBytes, "failed replacement leaves the original destination bytes intact");
            CheckNoTemporaryFiles();
        }

        SaveFileIO.WriteAtomic(target, replacement);
        SameBytes(target, replacementBytes, "unlocked retry atomically publishes the distinct replacement bytes");
        Check(SaveFileIO.Inspect(target, out _, out bool draft) && !draft, "retried save is a valid career slot");
        SameBytes(source, sourceBytes, "atomic write and retry leave the candidate source unchanged");
        CheckNoTemporaryFiles();

        void CheckNoTemporaryFiles() => Check(!Directory.EnumerateFiles(folder, "*.tmp").Any(),
            "no atomic-write temporary file remains in the isolated destination directory");
    }
}
#endif
