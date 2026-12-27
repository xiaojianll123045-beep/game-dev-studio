using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;

internal static class IndustryReplayLocalization
{
    internal const string RivalWarning = "industry.rivals.history.warning";
    internal const string Quarter = "industry.rivals.quarter";

    // Old slots contain the rendered due date. Only upgrade exact translations of a real quarter.
    internal static void UpgradeRivalWarnings(List<IndustryMilestone> entries)
    {
        for (int i = 0; i < entries.Count; i++) {
            var entry = entries[i];
            if (entry.Key != RivalWarning || entry.Names.Length != 2) continue;
            string date = entry.Names[1];
            var year = Regex.Match(date, @"(?<![0-9])[0-9]{4}(?![0-9])");
            if (!year.Success) continue;
            for (int q = 1; q <= 4; q++) {
                string quarter = q.ToString(CultureInfo.InvariantCulture);
                bool matches = false;
                for (int lang = 0; lang < Loc.LangNames.Length && !matches; lang++)
                    matches = date == Loc.FormatForLanguage(lang, Quarter, year.Value, quarter);
                if (!matches) continue;
                entries[i] = entry with { Names = [entry.Names[0], year.Value, quarter] };
                break;
            }
        }
    }
}

// Stores the identity and inputs of a notification, including every figure the player saw.
internal sealed record IndustryReplayNotice(string TitleKey, string BodyKey, string Speaker = null,
    string SubjectKey = null, double[] Numbers = null, string[] Boosts = null, string[] Penalties = null, IndustryReplayPerson[] People = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string SpeakerKey = null)
{
    internal static readonly IndustryReplayNotice Health = new("sim.longterm.health_title", "sim.longterm.health_body");
    internal string Message()
    {
        if (TitleKey == "ach.unlock_title")
            return $"[{Loc.Tr(SubjectKey)}]\n{Loc.Tr(BodyKey)}\n{Loc.Tr(BodyKey + "_desc")}";
        if (People != null) {
            if (BodyKey is "career.retirement_notice" or "career.retirement_departed") {
                string names = string.Join(Loc.Tr("career.name_separator"), People.Take(5).Select(p => p.RosterName()));
                if (People.Length > 5) names = Loc.TrF("career.more_retired", names, People.Length);
                return Loc.TrF(BodyKey, names);
            }
            return Loc.TrF(BodyKey, People.Select(p => Employee.FormatDisplayName(p.Name,p.PayBand)).ToArray());
        }
        if (Boosts != null) {
            string Join(string[] keys) => string.Join(Loc.CurrentLang == 0 ? "、" : ", ", keys.Select(Loc.Tr));
            var effects = Loc.TrF("sim.market.trend_effects", Join(Boosts), Join(Penalties));
            return $"{Loc.Tr(BodyKey)}\n{Loc.Tr(BodyKey + "_desc")}\n\n{effects}";
        }
        if (Numbers != null) return Loc.TrF(BodyKey, Numbers.Cast<object>().ToArray());
        if (SubjectKey != null) return Loc.TrF(BodyKey, SpeakerKey == null ? Speaker : Loc.Tr(SpeakerKey), Loc.Tr(SubjectKey));
        return Speaker != null ? Loc.TrF(BodyKey, Speaker) : Loc.Tr(BodyKey);
    }
}

internal sealed record IndustryReplayPerson(int Id, string Name, int PayBand, int Rank, bool Zero)
{
    internal static IndustryReplayPerson Of(Employee e) => new(e.Id, e.Name, e.MatchedPayRank, e.CurrentTalentRank, e.IsZeroTalent);
    internal string RosterName() => GameManager.TalentRosterLabel(Employee.FormatDisplayName(Name,PayBand),Rank,Zero);
}

public partial class GameManager
{
    internal void ShowReplayToast(IndustryReplayNotice notice, Color color) => ShowToast(Loc.Tr(notice.TitleKey), notice.Message(), color);

    internal void ShowReplayNotice(IndustryReplayNotice notice, Color color, bool important = false)
    {
        ShowReplayToast(notice, color);
    }

    private IndustryReplayNotice LegacyHealthNotice(StudioReport report)
    {
        if (ReplayStreams == null || report.IndustrySource != null || report.Important || report.Color != Colors.Red.ToHtml()) return null;
        var health = IndustryReplayNotice.Health;
        for (int lang = 0; lang < Loc.LangNames.Length; lang++)
            if (report.Title == Loc.TrForLanguage(lang, health.TitleKey) && report.Message == Loc.TrForLanguage(lang, health.BodyKey)) return health;
        return null;
    }
}
