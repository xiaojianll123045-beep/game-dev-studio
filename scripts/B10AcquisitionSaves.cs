using System;
using System.IO;
using System.Text.Json;

public partial class GameManager
{
    internal static string B10AcquisitionCheckpointFor(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || IronmanJournal.HasMarker(root) ||
            !B10SaveMember(root, "industryCampaign", out var industry) || !B10SaveMember(industry, "Replay", out var replay) ||
            !B10SaveMember(replay, "Seed", out var seed) || seed.ValueKind != JsonValueKind.Number || !seed.TryGetUInt64(out ulong value) ||
            !B10SaveMember(root, "founder", out var founder) || !B10SaveMember(founder, "name", out var name) || name.ValueKind != JsonValueKind.String)
            return null;
        return B10AcquisitionCheckpointPath(value, name.GetString());
    }

    private static bool B10SaveMember(JsonElement node, string key, out JsonElement member)
    {
        member = default;
        return node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out member);
    }

    private string B10CurrentAcquisitionCheckpoint()
    {
        if (!HasIndustryCampaign || IsIronmanCareer || GlobalSettings.MultiplayerCareerSaves || AcquisitionCheckpointRank(Acquisition) == 0)
            return null;
        string path = AcquisitionCheckpointPath(Industry, Founder.Name);
        return Godot.FileAccess.FileExists(path) ? path : null;
    }
}

internal static partial class StudioSaveLibrary
{
    internal static bool B10IsAcquisitionCheckpoint(string path)
    {
        const string prefix = Folder + "acquisition-";
        const string suffix = ".checkpoint";
        if (path == null || path.Length != prefix.Length + 64 + suffix.Length ||
            !path.StartsWith(prefix, StringComparison.Ordinal) || !path.EndsWith(suffix, StringComparison.Ordinal)) return false;
        foreach (char digit in path.AsSpan(prefix.Length, 64))
            if (digit is not (>= '0' and <= '9' or >= 'A' and <= 'F')) return false;
        return true;
    }

    private static string B10AcquisitionSaveName(string path)
    {
        try {
            using var doc = SaveFileIO.Read(path);
            if (GameManager.B10AcquisitionCheckpointFor(doc.RootElement) == path &&
                doc.RootElement.GetProperty("founder").TryGetProperty("company", out var company) && company.ValueKind == JsonValueKind.String)
                return $"{company.GetString()} ({Loc.Tr("set.autosave_slot")})";
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { }
        return Path.GetFileNameWithoutExtension(path);
    }

    private static void B10DeleteRelatedCheckpoint(string path)
    {
        if (GlobalSettings.MultiplayerCareerSaves || IsIronmanPath(path) || B10IsAcquisitionCheckpoint(path)) return;
        string checkpoint;
        try {
            using var doc = SaveFileIO.Read(path);
            checkpoint = GameManager.B10AcquisitionCheckpointFor(doc.RootElement);
        } catch (Exception error) when (error is JsonException or InvalidDataException) {
            return; // An unreadable slot has no reliable career identity.
        }
        if (checkpoint == null || !System.IO.File.Exists(FullPath(checkpoint))) return;
        if ((System.IO.File.GetAttributes(FullPath(Folder)) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The save library is a directory link.");
        System.IO.File.Delete(FullPath(checkpoint));
        LastOpened.Remove(checkpoint);
        GlobalSettings.ForgetPlayedSave(checkpoint, -1);
    }
}
