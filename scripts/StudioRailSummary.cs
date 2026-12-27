using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

public partial class GameManager
{
    private const int RailSummaryLength = 220;
    private const string RailSalaryPrefix = "salary-review:";
    private static readonly Regex RailMarkup = new(
        @"\[(?:/?(?:b|i|u|s|code|color|bgcolor|fgcolor|font|font_size|outline_size|outline_color|url|hint|center|left|right|fill|indent|table|cell|ul|ol|p|lang|opentype_features|dropcap|wave|shake|rainbow|tornado|fade|pulse|img|char|lb|rb|br)(?=[\s=\]])[^\]\r\n]*)\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex RailBreaks = new(@"\r?\n|\s+·\s+|(?<=[。！？!?])|(?<=\.)\s+");
    private static readonly Regex RailSpaces = new(@"\s+");

    private string RailSummary(StudioEvent item)
    {
        string text = item.Message;
        string deadline = StudioRailDeadline(item);
        if (item.Key?.StartsWith(RailSalaryPrefix, StringComparison.Ordinal) == true &&
            int.TryParse(item.Key.AsSpan(RailSalaryPrefix.Length), out int proposalMonth))
        {
            var staff = PendingSalaryGroup(proposalMonth);
            text = string.Join("\n", staff.Select(employee =>
                $"{employee.DisplayName} {RailRequestedPay(employee.PendingRaise)}" +
                (employee.ConsideringOffer && employee.OfferCountdown > 0 ? $" ({RailOfferCountdown(employee)})" : "")));
        }
        return FormatRailSummary(string.IsNullOrWhiteSpace(text) ? item.ShortTitle : text, deadline);
    }

    private string RailSummary(InboxItem item)
    {
        string text = InboxItemMessage(item);
        string deadline = null;
        if (item.RequiresDecision && (item.Kind is InboxEventKind.TalentPoaching or InboxEventKind.TalentDepartureIntent) &&
            string.IsNullOrEmpty(item.OccurrenceId) &&
            int.TryParse(item.SubjectId, NumberStyles.None, CultureInfo.InvariantCulture, out int id) &&
            _empMgr.Employees.Find(employee => employee.Id == id) is { } staff)
        {
            if (staff.PendingRaise is { Valid: true } quote) text += "\n" + RailRequestedPay(quote);
            if (item.Kind == InboxEventKind.TalentPoaching && staff.ConsideringOffer && staff.OfferCountdown > 0)
                deadline = RailOfferCountdown(staff);
        }
        return FormatRailSummary(string.IsNullOrWhiteSpace(text) ? InboxItemTitle(item) : text, deadline);
    }

    private static string RailRequestedPay(SalaryRequest quote) => $"{Loc.Tr("pay_request.target")} ¥{quote.Target:N0}";
    private static string RailOfferCountdown(Employee staff) => $"{Loc.Tr("loan.months_left")} {staff.OfferCountdown:N0}";

    private string StudioRailDeadline(StudioEvent item)
    {
        if (item.Key == FanPetitionEventKey && ActiveFanPetition is { Petition: PetitionState.Open } post)
            return Loc.TrF("social.petition_deadline", CalendarYearAt(post.Deadline), post.Deadline % 12 + 1);

        int? lastMonth = item.IndustrySource switch {
            { Kind: "empire", Detail: "takeover" } source when source.Subject == Empire.Bidder => Empire.BidUntil,
            { Kind: "empire", Detail: "npe_claim" } => Empire.NpeDemandUntil,
            { Kind: "governance", Detail: "review.annual" } source => source.Month,
            { Kind: "equipment" } source when source.Month == IndustryYear => EquipmentClose - 1,
            _ => null
        };
        return lastMonth is int month && month >= GameMonth
            ? $"{Loc.UiText("截止", "Through")} {U05Date(month)}" : null;
    }

    private static string FormatRailSummary(string body, string deadline)
    {
        string text = CleanRailSummary(body);
        deadline = CleanRailSummary(deadline);
        string compact = RailSpaces.Replace(text, " ");
        int budget = RailSummaryLength - (deadline.Length == 0 ? 0 : deadline.Length + 1);
        if (compact.Length > budget && budget > 2)
        {
            // Prefer clauses with visible figures and keep their original order.
            var parts = RailBreaks.Split(text).Select(phrase => RailSpaces.Replace(phrase, " ").Trim())
                .Where(phrase => phrase.Length > 0).ToArray();
            var selected = new bool[parts.Length];
            int used = 0;
            foreach (int index in Enumerable.Range(0, parts.Length)
                .OrderByDescending(index => parts[index].Any(char.IsDigit)))
            {
                int added = parts[index].Length + (used == 0 ? 0 : 3);
                if (used + added > budget - 2) continue;
                selected[index] = true;
                used += added;
            }
            // Keep the original wording if every clause is already longer than the budget.
            if (used > 0) compact = string.Join(" · ", parts.Where((_, index) => selected[index])) + " …";
        }
        return compact.Length == 0 || deadline.Length == 0 ? compact + deadline : compact + "\n" + deadline;
    }

    private static string CleanRailSummary(string text) => string.IsNullOrWhiteSpace(text) ? string.Empty :
        RailMarkup.Replace(text, tag => tag.Value.ToLowerInvariant() switch {
            "[lb]" => "[", "[rb]" => "]", "[br]" or "[/p]" => "\n", _ => string.Empty
        }).Trim();
}
