using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.Text.Json.Serialization;

public sealed partial record PlaytestDecision
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlaytestLegacyReceipt Legacy { get; init; }
    public double? WorkingLoad { get; init; }
}

// Stored in the existing playtest receipt, alongside the fee and release hold. Old reviews have no legacy.
public sealed record PlaytestLegacyReceipt(string WorkId, int DecisionMonth, bool CollisionSeam, bool SplitOpening)
{
    public int FirstRunMonth { get; set; } = -1;
    public int FirstMapMonth { get; set; } = -1;
    public int LastMeetMonth { get; set; } = -1;
    public int? CasualFanDifference { get; set; }
    public int? DiehardFanDifference { get; set; }
    public int Runners { get; set; }
    public int MapAuthors { get; set; }
}

internal static class IndustryPlaytestLegacy
{
    internal const int KeptStabilityCost = 3;
    private const string Prefix = "industry.playtest_legacy.";

    private static bool Original(GameProject p) => p is { PostRelease: PostReleaseType.None, BaseProject: null } &&
        !GameDevManager.IsSequelProject(p) && !string.IsNullOrWhiteSpace(p.DesktopId);

    private static uint Draw(string id, string purpose, int year = 0)
    {
        var input = Encoding.UTF8.GetBytes(FormattableString.Invariant($"playtest/v1/{id}/{purpose}/{year}"));
        return BinaryPrimitives.ReadUInt32LittleEndian(SHA256.HashData(input));
    }

    internal static bool HasShortcut(GameProject p) => Original(p) && (p.Blueprint?.Has(DesignBlueprint.PhysicsShortcuts) == true ||
        p.EquippedComponents?.Contains("physics_play") == true || p.EquippedComponents?.Contains("destruction") == true) &&
        Draw(p.DesktopId, "seam") % 5 == 0;

    internal static bool HasAudienceSplit(GameProject p) => Original(p) && p.Blueprint?.Has(DesignBlueprint.Permadeath) == true;

    internal static void Resolve(GameProject p, int month)
    {
        if (p?.Playtest is not { Legacy: null } decision || p.IsReleased) return;
        bool seam = HasShortcut(p), split = HasAudienceSplit(p);
        if (!seam && !split) return;
        p.Playtest = decision with { Legacy = new(p.DesktopId, month, seam, split) };
        if (seam && decision.Choice == PlaytestChoice.Keep)
        {
            p.StabilityScore = Math.Max(0, p.StabilityScore - KeptStabilityCost);
            // A late review may follow a QA run. Keep its recorded technical assessment in sync.
            if (p.QAWorksheet?.Scores is { } scores && scores.TryGetValue("stability", out float grade))
                scores["stability"] = Math.Max(0, grade - KeptStabilityCost / 100f);
        }
    }

    internal static int FactionAdjustment(GameProject p, AudienceFaction faction)
    {
        int positional = 0;
        if (p?.Blueprint?.Engineering is { } a)
        {
            double preference = faction switch {
                AudienceFaction.CoreGamers => (a.Difficulty + a.Session) / 200d,
                AudienceFaction.Casuals => 1 - (a.Difficulty + a.Session + a.Social) / 300d,
                AudienceFaction.StoryLovers => a.Narrative / 100d, AudienceFaction.SocialPlayers => a.Social / 100d, _ => .5 };
            positional = (int)Math.Round((preference - .5) * DesignBlueprint.Rules.AudienceWeight);
        }
        if (p?.Playtest?.Legacy is not { SplitOpening: true } legacy || legacy.WorkId != p.DesktopId) return positional;
        return positional + ((p.Playtest.Choice, faction) switch
        {
            (PlaytestChoice.Keep, AudienceFaction.CoreGamers) => 9,
            (PlaytestChoice.Keep, AudienceFaction.Casuals) => -8,
            (PlaytestChoice.Rework, AudienceFaction.CoreGamers) => 5,
            (PlaytestChoice.Rework, AudienceFaction.Casuals) => 4,
            (PlaytestChoice.Trim, AudienceFaction.CoreGamers) => -4,
            (PlaytestChoice.Trim, AudienceFaction.Casuals) => 7,
            _ => 0
        });
    }

    // Adjust the existing launch conversions before the fan manager books them.
    internal static void ApplyLaunchAudience(GameProject p, ref int casualGain, ref int diehardGain)
    {
        if (p.Playtest?.Legacy is not { SplitOpening: true } r || r.WorkId != p.DesktopId) return;
        int casual = (int)(casualGain * (FactionAdjustment(p, AudienceFaction.Casuals) / 20d));
        int diehard = (int)(diehardGain * (FactionAdjustment(p, AudienceFaction.CoreGamers) / 20d));
        r.CasualFanDifference = casual;
        r.DiehardFanDifference = diehard;
        casualGain += casual;
        diehardGain += diehard;
    }

    // The first independently verified run needs a released build with actual players. Each of eight
    // anniversaries gets one small chance; reopening a panel or retrying a month cannot reroll it.
    internal static int AdvanceCommunity(GameProject p, int month, out bool firstRun, out bool firstMap)
    {
        firstRun = firstMap = false;
        if (p?.Playtest is not { Choice: PlaytestChoice.Keep, Legacy: { CollisionSeam: true } r } ||
            !Original(p) || r.WorkId != p.DesktopId || !p.IsReleased || p.Sales < 1 ||
            r.DecisionMonth > p.OriginalReleaseMonth || month <= r.LastMeetMonth) return 0;
        int age = month - p.OriginalReleaseMonth;
        if (age < 36 || age % 12 != 0) return 0;
        int year = age / 12;
        if (r.FirstRunMonth < 0 && (year > 10 || Draw(r.WorkId, "route", year) % 160 != 0)) return 0;

        if (r.Runners is < 0 or > 256 || r.MapAuthors is < 0 or > 32) return 0;
        int available = p.Sales - r.Runners - r.MapAuthors;
        if (available <= 0) return 0;
        firstRun = r.FirstRunMonth < 0;
        if (firstRun) r.FirstRunMonth = month;

        int authors = 0;
        // A real shipped mod kit lets members publish practice maps at a later meet, including
        // when the player funds the kit many years after the original run was verified.
        if (!firstRun && p.HasModKit && r.MapAuthors < 32)
        {
            authors = Math.Min(available, Math.Min(32 - r.MapAuthors, 1 + (int)(Draw(r.WorkId, "authors", year) % 3)));
            firstMap = r.FirstMapMonth < 0;
            if (firstMap) r.FirstMapMonth = month;
        }
        int runners = Math.Min(available - authors, Math.Min(256 - r.Runners, 3 + (int)(Draw(r.WorkId, "runners", year) % 12)));
        r.LastMeetMonth = month;
        r.Runners += runners;
        r.MapAuthors += authors;
        return runners + authors;
    }

    internal static double? WorkingLoad(GameProject p, PlaytestChoice choice)
    {
        if (p?.Blueprint?.Engineering == null || !p.PerformanceAttention) return null;
        return choice switch { PlaytestChoice.Rework => DesignBlueprint.Rules.ReworkLoad,
            PlaytestChoice.Trim => DesignBlueprint.Rules.TrimLoad, _ => null };
    }

    internal static string ChoiceText(GameProject project, PlaytestChoice choice)
    {
        string text = Describe(HasShortcut(project), HasAudienceSplit(project), "offer", choice);
        if (WorkingLoad(project, choice) is double factor)
            text = string.Join("\n", new[] { text, EngineeringText.Get("load", factor) }.Where(line => line.Length > 0));
        return text;
    }

    private static string Describe(bool seam, bool split, string stage, PlaytestChoice choice)
    {
        string route = seam ? Loc.TrF($"{Prefix}{stage}.route.{choice}", KeptStabilityCost) : "";
        string opening = split ? Loc.Tr($"{Prefix}{stage}.opening.{choice}") : "";
        return seam && split ? route + "\n" + opening : route + opening;
    }

    internal static string ArchiveText(GameProject p, GameManager gm)
    {
        if (p?.Playtest?.Legacy is not { } r || r.WorkId != p.DesktopId) return "";
        string Date(int month) => Loc.TrF("industry.date", gm.CalendarYearAt(month), month % 12 + 1);
        var text = new StringBuilder(Loc.TrF(Prefix + "decision", Date(r.DecisionMonth),
            Describe(r.CollisionSeam, r.SplitOpening, "archive", p.Playtest.Choice)));
        if (r.CasualFanDifference is int casual && r.DiehardFanDifference is int diehard)
            text.AppendLine().Append(Loc.TrF(Prefix + "archive.fans", casual, diehard));
        if (r.FirstRunMonth >= 0) text.AppendLine().Append(Loc.TrF(Prefix + "archive.runners", Date(r.FirstRunMonth), r.Runners));
        if (r.FirstMapMonth >= 0) text.AppendLine().Append(Loc.TrF(Prefix + "archive.authors", Date(r.FirstMapMonth), r.MapAuthors));
        return text.ToString();
    }
}
