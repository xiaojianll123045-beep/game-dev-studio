using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public partial class GameManager
{
    private static void RivalLine(Container box, string key, params object[] args) => box.AddChild(WorkspaceUi.Text(RivalText(key, args)));
    private static void RivalButton(Container box, string text, Action action, bool enabled = true)
    {
        var button = WorkspaceUi.ActionButton(text, action);
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        button.Disabled = !enabled;
        box.AddChild(button);
    }
    private string EntryDate(int key) => Industry.Competitors.ArrivalMonths.TryGetValue(key, out int month)
        ? $"{CalendarYearAt(month):0000}-{month % 12 + 1:00}" : RivalDate(Empire.EntryDue[key]);
    private string RivalDate(int q) => RivalText("quarter", CalendarYearAt(q * 3), 1 + q % 4);
    private void BuildCompetitorMarketDirectory(VBoxContainer body)
    {
        U08Regulation(body);
        BuildRivalComparison(body);
        var state = MarketRivals;
        var summary = WorkspaceUi.Card(body);
        RivalLine(summary, "market", state.PerformanceShare, state.ValueShare, state.WaitingShare);
        DrawPoachingReceipts(summary);
        DrawTeardownHistory(summary);
        foreach (string shock in ActiveRivalMarketSignals())
            summary.AddChild(WorkspaceUi.Text(RivalText("shock." + shock)));
        foreach (var incident in Crisis.ScheduledIncidents().Where(i => GameMonth >= i.Warning && GameMonth < i.Starts))
            RivalLine(summary, "forecast.shock", RivalText("shock." + incident.Kind), RivalDate(incident.Starts / 3));
        var allocation = state.Wafers.FirstOrDefault(a => a.Quarter == RivalQuarter + 3);
        if (allocation != null && allocation.Lead.Length > 0)
            RivalLine(summary, "wafer", RivalDate(allocation.Quarter), allocation.Lead, allocation.Units[allocation.Lead], allocation.Units.GetValueOrDefault(RivalPlayer));
        GovernanceButton(summary, BusinessText("世界与资本", "World & capital"), () => ShowEmpireDesk("world"));
        BuildRivalTechnologyMarket(summary);
        foreach (var e in EmpireRules.Value.Entrants.Where(e => Empire.EntryDue.ContainsKey(e.Key) && !state.Entries.Contains(e.Legacy)))
            RivalLine(summary, "forecast.entry" + e.Legacy, state.EntryNames[e.Legacy], EntryDate(e.Key));
        if (state.Complainant.Length > 0 && IndustryEndlessRuleEnabled("antitrust"))
        {
            var review = WorkspaceUi.Card(body);
            RivalLine(review, "review", state.Complainant);
            foreach (var member in state.Coalition.Where(name => name != state.Complainant)) RivalLine(review, "complainant", member);
            foreach (string remedy in new[] { "license", "access", "split" })
                RivalButton(review, RivalText("remedy." + remedy), () => { ResolveRivalReview(remedy); ShowIndustryDesk("rivals"); },
                    remedy != "split" || CanDivestTo(state.Complainant));
        }
        var firms = state.Firms.Where(f => RivalStudio(f.Name) != null).OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        if (firms.Length == 0)
        {
            RivalLine(summary, "empty");
            if (IndustryTalentMarketOpen) BuildRivalTalentDesk(body);
            return;
        }
        var card = WorkspaceUi.Card(body);
        RivalLine(card, "directory");
        var list = new OptionButton { Name = "RivalProfilePicker", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        card.AddChild(list);
        foreach (var f in firms) list.AddItem(f.Name);
        var detail = WorkspaceUi.Stack(6);
        card.AddChild(detail);
        void DrawFirm(int index)
        {
            foreach (var node in detail.GetChildren()) { detail.RemoveChild(node); node.QueueFree(); }
            var f = firms[index];
            var studio = RivalStudio(f.Name);
            if (studio == null) return;
            var belief = ObserveCompetitorIntelligence(RivalPlayer, f.Name);
            if (belief is { RetailPrice: > 0 }) RivalLine(detail, "profile", f.Name, RivalText("type." + f.Type),
                belief.PlatformShare is {} share ? DisplayIntelRange(share.Range, "P1") : "—", belief.RetailPrice);
            RivalLine(detail, "strategy." + f.Type);
            DrawCompetitorBelief(detail,f.Name);
            U08Introduction(detail,f.Name,()=>DrawFirm(index));
            DrawRivalTeardownOrders(detail, f);
            if (f.Parent.Length > 0) RivalLine(detail, "owned", f.Parent == RivalPlayer ? StudioShares.PlayerLabel(Founder) : f.Parent);
            DrawLeadershipIntel(detail, f);
            if (IndependentRival(f))
            {
                RivalLine(detail, "asset." + f.Asset);
                DrawAcquisitionEntry(detail, f, distressed: false);
            }
        }
        list.ItemSelected += i => DrawFirm((int)i);
        DrawFirm(0);
        var reports = WorkspaceUi.Card(body);
        RivalLine(reports, "signals");
        foreach (var report in state.Reports.AsEnumerable().Reverse().Where(r => r.Subject.Length > 0 && r.Channel is "result" or "trade").Take(8))
            RivalLine(reports, "bulletin", RivalDate(report.Quarter), RivalText("channel." + report.Channel), report.Studio, RivalText("move." + report.Subject));
        if (IndustryTalentMarketOpen) BuildRivalTalentDesk(body);
    }
    private void BuildRivalTalentDesk(VBoxContainer body)
    {
        var card = WorkspaceUi.Card(body);
        RivalLine(card, "talent", MarketRivals.Scientists.Count, IndustryRivalChiefs);
        RivalButton(card, RivalText("campus"), () => { TrySponsorIndustryTalentResearch(); ShowIndustryDesk("rivals"); },
            CanSponsorIndustryTalentResearch);
        if (!IndustryCanRecruitChief || _roomMgr.FreeWorkstations == 0) RivalLine(card, "talent.block");
        foreach (var s in MarketRivals.Scientists)
        {
            string source = s.Employer == RivalPlayer ? StudioShares.PlayerLabel(Founder) : s.Employer.Length == 0 ? RivalText("talent.independent") : s.Employer;
            if (s.Mentor && s.VacancyUntil == 0) RivalLine(card, "talent.mentor", s.Name, source);
            if (s.AppointmentDue >= RivalQuarter && s.Recruiter == RivalPlayer) RivalLine(card, "talent.appointment", s.Recruiter, s.Name, RivalDate(s.AppointmentDue));
            if (!AvailableScientist(s)) continue;
            RivalButton(card, RivalText("talent.offer", s.Name, source, ScientistOffer(s), s.Employer.Length > 0 ? 21000 : 16000),
                () => { TryHireRivalScientist(s); ShowIndustryDesk("rivals"); }, CanHireRivalScientist(s));
        }
    }

}
