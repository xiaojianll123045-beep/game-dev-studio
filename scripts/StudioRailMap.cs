using System;

public partial class GameManager
{
    private (string Kind, string Impact) RailClassify(StudioEvent item)
    {
        if (item.IndustrySource is { } source) return RailClassifyIndustry(item, source);

        switch (item.ReportType)
        {
            case "month-dispatch":
                // The published title is localized. The dispatch key keeps the event code.
                string code = item.Key?.Split('/', 3) is ["month-dispatch", _, var id]
                    ? id.Split(':', 2)[0] : null;
                return code switch {
                    "cash" => ("finance", "bad"),
                    "takeover" => ("company", "bad"),
                    "respin" => ("tech", "bad"),
                    "ai-breakthrough" => ("tech", "good"),
                    _ => ("report", "bad")
                };
            case "insurance":
                return ("finance", item.ReportSubtype switch {
                    "paid" or "payable" => "good",
                    "denied" or "incident" => "bad",
                    "renewal" => "warning",
                    _ => "neutral"
                });
            case "finance": return ("finance", "neutral");
            case "talent":
                return ("talent", item.ReportSubtype switch {
                    "poached" => "good", "poach_failed" => "bad", _ => "neutral"
                });
            case "staff": return ("talent", "neutral");
            case "release":
                return ("market", item.ReportSubtype is "media-exposure" or "annual-nomination" ? "good" : "neutral");
            case "performance": return ("company", item.ReportSubtype == "milestone" ? "good" : "neutral");
            case "automation" or "ai-difficulty": return ("company", "neutral");
        }

        if (item.Notice?.TitleKey is "career.retirement_plan_title" or "sim.longterm.health_title")
            return ("talent", "warning");
        if (item.Notice?.TitleKey is "story.industry_news" or "trend.popup_title")
            return ("market", "neutral");

        // Existing invariant keys cover decisions whose producers have no report metadata.
        string key = item.Key;
        string family = key?.Split([':', '/'], 2)[0];
        return family switch {
            "emergency_contract" => ("finance", "opportunity"),
            "salary-review" or "group-raise" or "morale" or "career" => ("talent", "warning"),
            "story-team-building" or "staff-auto-team-building" => ("talent", "opportunity"),
            "fan-petition" or "marketing" or "story" => ("market", "opportunity"),
            "social" => ("market", "neutral"),
            "liveops" or "campus" => ("company", "warning"),
            "sprint" or "corporate" => ("company", "neutral"),
            "franchise" when key.EndsWith(":defect", StringComparison.Ordinal) => ("company", "warning"),
            "franchise" => ("company", "neutral"),
            "crisis" when key.EndsWith("/publisher_intervention", StringComparison.Ordinal) ||
                key.EndsWith("/publisher_backlash", StringComparison.Ordinal) => ("company", "warning"),
            "crisis" => ("tech", "warning"),
            "black_swan" => key switch {
                "black_swan:tech_leap" => ("tech", "opportunity"),
                "black_swan:platform_boom" or "black_swan:genre_revival" or "black_swan:indie_spring" => ("market", "opportunity"),
                "black_swan:openworld_fatigue" or "black_swan:economic_crisis" or "black_swan:piracy_wave" => ("market", "bad"),
                _ => ("market", "neutral")
            },
            _ => (item.CanMarkRead ? "report" : "company", RailToneImpact(item.Tone))
        };
    }

    private (string Kind, string Impact) RailClassifyIndustry(StudioEvent item, IndustryInboxSource source) =>
        source.Kind switch {
            "lottery-prize" => ("finance", source.Detail == "deadline" ? "warning" :
                source.Value > 0 ? "good" : "neutral"),
            "hardware-first" => ("market", int.TryParse(source.Detail, out int id) &&
                Hardware.Products.Find(p => p.Id == id)?.FirstSale is { } first && first.Month == source.Month
                    ? RailAmountImpact(first.NetCash) : "neutral"),
            "office" => ("report", OfficePacing.Reports.FindLast(r => r.EndMonth == source.Month && r.Cycle == source.Cycle) is { } report
                ? RailAmountImpact((double)report.Revenue - report.Expense) : "neutral"),
            "incident" => ("market", source.Detail == "warning" ? "warning" : "neutral"),
            "audit" or "antitrust" => ("law", "bad"),
            "date-choice" => ("tech", "warning"),
            "rollover" => ("tech", Crisis.Rollover switch { "clear" => "good", "late" or "recall" => "bad", _ => RailToneImpact(item.Tone) }),
            "rescue" or "insolvency" => ("finance", "bad"),
            "holiday" => ("market", "opportunity"),
            "holiday-report" => ("report", RailAmountImpact(Crisis.HolidayBonus - Crisis.HolidaySpend - Crisis.HolidayPublisherShare)),
            "governance" => ("company", source.Detail switch {
                "transition.offer" => "opportunity",
                var detail when detail?.StartsWith("crisis.", StringComparison.Ordinal) == true => "warning",
                _ => "neutral"
            }),
            "board" => ("company", "warning"),
            "division" => ("tech", "neutral"),
            "technology" => ("tech", item.Tone == IndustryAlertTone.Red ? "warning" : "opportunity"),
            "equipment" or "design-win" => ("market", "opportunity"),
            "strike" => ("tech", "bad"),
            "empire" => source.Detail switch {
                "npe_claim" or "antitrust_open" => ("law", "warning"),
                "frand" or "antitrust_divest" or "antitrust_order" => ("law", "bad"),
                "legal_policy" => ("law", "neutral"),
                "y2k" or "defect" => ("tech", "warning"),
                "outage" or "breach" or "rework" => ("tech", "bad"),
                "takeover" or "bid_loss" => ("company", "bad"),
                "transition" => ("company", "neutral"),
                "substitute_hiring" => ("talent", "neutral"),
                _ => ("company", RailToneImpact(item.Tone))
            },
            _ => ("report", RailToneImpact(item.Tone))
        };

    private (string Kind, string Impact) RailClassify(InboxItem item)
    {
        string kind = item.Kind switch {
            InboxEventKind.CompanyMonthResults => "report",
            InboxEventKind.AutomationHiringShortage or InboxEventKind.AutomationWageCap or
                InboxEventKind.AutomationLayoffs or InboxEventKind.AutomationPoachingResponse => "talent",
            _ => item.Route switch {
                InboxRoute.Finance => "finance",
                InboxRoute.Staff => "talent",
                InboxRoute.Market or InboxRoute.Licensing => "market",
                InboxRoute.Regulation => "law",
                InboxRoute.Language or InboxRoute.OperatingSystem => "tech",
                InboxRoute.Automation or InboxRoute.Campus => "company",
                _ => "report"
            }
        };
        string impact = item.Kind switch {
            // The same notice can concern the player or another company.
            InboxEventKind.AntitrustOpened or InboxEventKind.AntitrustEnforced
                when item.SubjectId?.StartsWith("pressure:regulation/", StringComparison.Ordinal) == true &&
                     !item.SubjectId.StartsWith("pressure:regulation/0/", StringComparison.Ordinal) => "neutral",
            InboxEventKind.AntitrustOpened or InboxEventKind.AntitrustEnforced => "bad",
            InboxEventKind.AntitrustClosed => "neutral",
            // Outgoing recruiting outcomes share a kind and do not store whether the bid won.
            InboxEventKind.TalentPoaching when item.OccurrenceId?.StartsWith("outgoing/", StringComparison.Ordinal) == true => "neutral",
            InboxEventKind.CompanyDefault or InboxEventKind.CompanyRestructuring or InboxEventKind.CompanyLiquidation or
                InboxEventKind.AutomationLayoffs or InboxEventKind.TalentDeparted or InboxEventKind.TalentContractExpired or
                InboxEventKind.MarketObsolescence => "bad",
            InboxEventKind.LanguageReleased or InboxEventKind.LanguageToolCompleted or
                InboxEventKind.OsReleased or InboxEventKind.OsVersionReleased => "good",
            InboxEventKind.MarketPressureUpdate when item.SubjectId?.StartsWith("pressure:licensing/", StringComparison.Ordinal) == true => "good",
            InboxEventKind.MarketPressureUpdate when item.OccurrenceId?.StartsWith("eol/", StringComparison.Ordinal) == true => "warning",
            InboxEventKind.OsSupportEnded when item.OccurrenceId?.StartsWith("eol/", StringComparison.Ordinal) == true => "bad",
            InboxEventKind.CompanySubsidyAssessment or InboxEventKind.CompanyFundAssessment => item.Detail switch {
                "company.operations.funding.approved" or "company.operations.funding.completed" => "good",
                "company.operations.funding.declined" or "company.operations.funding.clawback" => "bad",
                "company.operations.funding.corrective" => "warning",
                _ => "neutral"
            },
            _ => item.Severity switch {
                InboxSeverity.Critical => "bad", InboxSeverity.Warning => "warning", _ => "neutral"
            }
        };
        return (kind, impact);
    }

    private static string RailToneImpact(IndustryAlertTone tone) => tone switch {
        IndustryAlertTone.Red => "bad", IndustryAlertTone.Amber => "warning", _ => "neutral"
    };

    private static string RailAmountImpact(double amount) => amount switch {
        > 0 => "good", < 0 => "bad", _ => "neutral"
    };
}
