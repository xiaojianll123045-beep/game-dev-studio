#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class DmAccessQa
{
    private Control desk;
    private static IEnumerable<Node> Nodes(Node root)
    {
        yield return root;
        foreach (Node child in root.GetChildren())
            foreach (Node node in Nodes(child)) yield return node;
    }
    private T Widget<T>(string key) where T : Control
    {
        var widget = Nodes(desk).OfType<T>().FirstOrDefault(c => c.Name.ToString() == "Dm_" + key && c.IsVisibleInTree());
        Require(widget != null, "visible control " + key);
        return widget;
    }
    private void Press(string key)
    {
        var button = Widget<Button>(key);
        Require(!button.Disabled, "enabled action " + key);
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }
    private void PickOption(string key, int index)
    {
        var option = Widget<OptionButton>(key);
        Require(index < option.ItemCount, "option index " + key);
        option.Select(index);
        option.EmitSignal(OptionButton.SignalName.ItemSelected, index);
    }
    private string[] Labels() => Nodes(desk).OfType<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text).ToArray();
    private void Heading(string key) => Require(Labels().Contains(Loc.Tr("dm.ui." + key)), "visible destination " + key);

    private async Task OpenResearch()
    {
        if (GodotObject.IsInstanceValid(desk)) return;
        Call(game, "ShowDmResearch");
        await Frame();
        desk = Nodes(game).OfType<Control>().FirstOrDefault(c => c.Name.ToString() == "DmResearch");
        Require(desk != null && desk.IsVisibleInTree(), "market research window opened");
    }
    private async Task Navigate()
    {
        await OpenResearch();
        var routes = new (string Entry, string[] Pages)[]
        {
            ("opportunities", ["overview", "demand", "consumers", "hardware", "software", "advice"]),
            ("reputation", ["brand", "product"]),
            ("competition", ["rivals", "trends"]),
            ("orders", ["shop", "contracts", "library"])
        };
        foreach (var (entry, pages) in routes)
        {
            Press(entry); Heading(entry);
            foreach (string page in pages) { Press(page); Heading(page); }
            Log($"NAV {entry} {string.Join(",", pages)}");
        }
        Press("overview"); Press("filters");
        Require(Widget<OptionButton>("region").ItemCount == 17 && Widget<OptionButton>("country").ItemCount > 17, "global plus 16 regional filters and countries");
        PickOption("region", 1);
        Require(Widget<OptionButton>("region").Selected == 1, "selected region preserved on redraw");
        PickOption("region", 0);
    }

    private async Task Presets()
    {
        await OpenResearch();
        Press("manage");
        for (int i = 0; i < 6; i++)
        {
            var preset = (DmAdvisorPreset)i;
            Require(Widget<OptionButton>("preset").ItemCount == 6, "six automation options");
            PickOption("preset", i);
            Widget<CheckBox>("enabled").ButtonPressed = true;
            Widget<SpinBox>("budget").Value = i == 0 ? 0 : 3000;
            Widget<LineEdit>("renewal").Text = seller;
            Widget<SpinBox>("limit").Value = 3000;
            Press("preview");
            Require(Labels().Any(l => l.Contains(Loc.Tr("dm.ui.committed"), StringComparison.Ordinal)), "visible authorization preview " + preset);
            int prior = game.GetDmAdvisorPolicy(Buyer).Version;
            Press("confirm");
            var policy = game.GetDmAdvisorPolicy(Buyer);
            Require(policy.Preset == preset && policy.Enabled && policy.Version == prior + 1 && policy.RenewalSuppliers.SequenceEqual([seller]), "saved policy " + preset);
            int m = Next;
            Close(m);
            game.CloseDmAdvisorMonth(m);
            Close(m + 1);
            game.CloseDmAdvisorMonth(m + 1);
            Require(game.DynamicMarket.Advisor.LastRuns.GetValueOrDefault(Buyer) == m + 1 &&
                game.GetDmAdvisorActivity(Buyer).Where(a => a.Version == policy.Version).GroupBy(a => a.Month).All(g => g.Sum(a => a.Cents) <= policy.BudgetCents), "two monthly runs within budget " + preset);
            Log($"PRESET {preset} version={policy.Version} month={m}/{m + 1} budget={policy.BudgetCents}");
        }
        var custom = game.GetDmAdvisorPolicy(Buyer);
        Require(game.SetDmAdvisorPolicy(Buyer, custom with { Enabled = false }, custom.Version), "disable QA preset after run");
    }

    private async Task Access()
    {
        await OpenResearch();
        int m = Next;
        const string id = "dm-access-private";
        Sign(id, Terms(m));
        // Signing switched the control lease twice. Let the production frame handler rebind the open desk.
        await Frame();
        await Frame();
        Press("library");
        Heading("library");
        Require(!game.GetDmSurveyReports(Buyer, null, m - 1).Any(r => r.Sources.Contains("dm-access-source")), "unpublished sample not readable");
        Close(m, 400, history: true);
        string reportId = Period(id).ReportId;
        var delivered = game.GetDmSurveyReports(Buyer, null, m).Single(r => r.Id == reportId);
        Require(delivered.Confidence == DmSurveyConfidence.Representative, "new evidence confidence");
        Press("refresh");
        string renderedEstimate = delivered.Estimate.Value.ToString("P1");
        Require(Labels().Any(l => l.Contains(renderedEstimate, StringComparison.Ordinal)), "refresh includes accepted buyer report: " + string.Join(" | ", Labels()));
        Press("evidence");
        Require(Labels().Any(l => l.Contains("dm-access-source", StringComparison.Ordinal)), "authorized evidence drilldown");
        var hidden = game.CheatCompanyRows().First(r => r.Id > 0 && r.Id != sellerId && game.CanCommandControl(r.Id)).Id;
        var stale = Widget<Button>("evidence");
        Require(game.TryCommandControl(hidden, out _), "switch to unrelated company");
        stale.EmitSignal(BaseButton.SignalName.Pressed);
        await Frame();
        Require(game.GetDmSurveyReports(Buyer, null, m).Count == 0 &&
            !game.GetDmSurveyReports(game.DmSurveySessionCompany, null, m).Any(r => r.Id == reportId) &&
            !Labels().Any(l => l.Contains("dm-access-source", StringComparison.Ordinal) || l.Contains(renderedEstimate, StringComparison.Ordinal)), "stale control and old report hidden after switch");
        Require(game.TryReturnCommandControl(), "restore buyer");
        await Frame();
        Press("review");
        Widget<LineEdit>("contract").Text = id;
        Press("apply");
        Require(game.DmHistoryDecisions(Buyer, 8, contractId: id).Length == 1, "contract decision archived");
        string originalClipboard = DisplayServer.ClipboardGet();
        try
        {
            string[] Review(string mode)
            {
                Press(mode);
                Press("export");
                string export = DisplayServer.ClipboardGet();
                Press("evidence");
                var lines = Labels();
                return [export, string.Join("\n", lines)];
            }
            var thenBefore = Review("then");
            var afterBefore = Review("after");
            Require(thenBefore[0].Contains(id, StringComparison.Ordinal) && afterBefore[0].Contains(reportId, StringComparison.Ordinal), "current report appears in retrospective export");
            int grantIndex = Book.Grants.FindIndex(g => g.ReportId == reportId && g.Company == Buyer);
            Require(grantIndex >= 0, "buyer grant exists");
            var grant = Book.Grants[grantIndex];
            Book.Grants[grantIndex] = grant with { RevokedMonth = m };
            Require(!game.GetDmSurveyReports(Buyer, null, m).Any(r => r.Id == reportId), "report requery respects revocation");
            string QueryPair() => JsonSerializer.Serialize(game.DmHistoryDecisions(Buyer, 8, contractId: id)
                .SelectMany(d => new[] { DmHistoryReplayView.AtDecision, DmHistoryReplayView.Retrospective }
                .Select(v => game.QueryDmHistoryReplay(Buyer, d.Id, v))));
            string revokedData = QueryPair();
            var revokedThen = Review("then");
            var revokedAfter = Review("after");
            var report = Book.Reports[reportId];
            Book.Grants.RemoveAt(grantIndex);
            Book.Reports.Remove(reportId);
            try
            {
                Require(QueryPair() == revokedData && revokedThen.SequenceEqual(Review("then")) && revokedAfter.SequenceEqual(Review("after")),
                    "revoked versus absent report timeline, order, drilldown and clipboard equality");
                Require(!revokedThen.Concat(revokedAfter).Any(x => x.Contains(reportId, StringComparison.Ordinal)), "revoked report id hidden in replay");
            }
            finally { Book.Reports.Add(reportId, report); Book.Grants.Insert(grantIndex, grant with { RevokedMonth = m }); }
            Log($"ACCESS then_chars={thenBefore[0].Length} after_chars={afterBefore[0].Length} revoked_chars={revokedAfter[0].Length}");
        }
        finally { DisplayServer.ClipboardSet(originalClipboard); }
    }
}
#endif
