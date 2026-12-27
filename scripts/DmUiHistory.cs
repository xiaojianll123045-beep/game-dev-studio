using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed partial class DmUi
    {
        private string historyMode = "then", decisionId, contractId, productId, projectId;
        private int? year;
        private DmHistoryKind? kind;
        private static readonly string[] Kinds = ["decision", "public", "constraint", "fulfillment", "result", "turn",
            "release", "inspiration", "contact", "adoption", "technology", "channel", "signal"];

        private void ReviewContract(string id)
        {
            contractId = id;
            decisionId = projectId = null;
            historyMode = "after";
            Go("review");
        }

        private DmHistoryGroup[] Timeline()
        {
            if (historyMode == "trace")
            {
                if (productId == null) return [];
                var tree = game.QueryDmHistoryLineage(company, productId);
                if (tree == null) return [];
                return tree.References.Concat(tree.FirstContacts).Concat(tree.Adoption).Concat(tree.Releases)
                    .OrderBy(e => e.Node.EventMonth).Select(e => new DmHistoryGroup(e, [])).ToArray();
            }
            if (historyMode is "owner" or "world")
                return game.QueryDmHistoryAnnual(company, year ?? game.CalendarYearAt(game.GameMonth),
                    historyMode == "owner" ? company : null)?.Milestones.ToArray() ?? [];
            if (decisionId == null) return [];
            return game.QueryDmHistoryReplay(company, decisionId, historyMode == "then" ?
                DmHistoryReplayView.AtDecision : DmHistoryReplayView.Retrospective, 8, kind)?.Timeline.ToArray() ?? [];
        }

        private string NodeText(DmHistoryNode n)
        {
            string claim = n.Claim switch { DmHistoryClaim.Fact => "fact", DmHistoryClaim.SupportedImpact => "impact", _ => "hypothesis" };
            return Join(T(Kinds[(int)n.Kind]), T(claim), Display(n.Summary), Field("event", Date(n.EventMonth)),
                Field("visible", Date(n.VisibleMonth)), n.RecognizedMonth is int m ? Field("recognized", Date(m)) : null);
        }

        private IEnumerable<string> HistoryDetail(DmHistoryGroup group)
        {
            foreach (var entry in group.Related.Prepend(group.Primary))
            {
                var n = entry.Node;
                if (entry != group.Primary) yield return NodeText(n);
                if (n.Coverage is { } scope) yield return Join(scope.RegionId, scope.EconomyId, scope.PlatformId, scope.CategoryId, scope.AudienceId);
                if (!n.InspirationSourceIds.IsDefaultOrEmpty) yield return Field("inspiration", string.Join(", ", n.InspirationSourceIds));
                if (n.ObservedCoverage is decimal c) yield return Field("coverage", c.ToString("P1"));
                if (n.AdoptionThreshold is decimal t) yield return Field("adoption", t.ToString("P1"));
                if (n.WeakSignal is { } s) yield return Join(s.Source, $"{Date(s.FromMonth)} – {Date(s.ToMonth)} × {s.Count}");
                foreach (var proof in entry.Evidence) yield return Field("evidence", NodeText(proof));
            }
        }

        private void Review(Container body)
        {
            var tabs = Row(body);
            foreach (string mode in new[] { "then", "after", "owner", "world", "trace" })
                Button(tabs, mode, () => { historyMode = mode; Go(page); }, historyMode == mode);
            var controls = Row(body);
            if (historyMode == "trace")
            {
                var product = Input(controls, "productId", productId);
                Button(controls, "apply", () => { productId = Clean(product.Text); Go(page); });
            }
            else if (historyMode is "owner" or "world")
            {
                int latest = game.CalendarYearAt(game.GameMonth);
                var field = Number(controls, "year", year ?? latest, game.CalendarYearAt(0), latest);
                Button(controls, "annual", () => { year = (int)field.Value; Go(page); });
            }
            else
            {
                var project = Input(controls, "project", projectId);
                var contract = Input(controls, "contract", contractId);
                Button(controls, "apply", () =>
                {
                    projectId = Clean(project.Text); contractId = Clean(contract.Text); decisionId = null; Go(page);
                });
                var choices = game.DmHistoryDecisions(company, 8, projectId, contractId).ToArray();
                if (!choices.Any(c => c.Id == decisionId)) decisionId = choices.Length == 0 ? null : choices[0].Id;
                var selection = Row(body);
                Pick(selection, "decision", choices.Select(c => Join(Date(c.Month), c.DecisionVersion, c.ContractId, c.ProjectId)).ToArray(),
                    Array.FindIndex(choices, c => c.Id == decisionId), i => { decisionId = choices[i].Id; Go(page); });
                Pick(selection, "filters", Kinds.Select(T).Prepend(T("all")).ToArray(), kind.HasValue ? (int)kind.Value + 1 : 0,
                    i => { kind = i == 0 ? null : (DmHistoryKind)(i - 1); Go(page); });
            }
            // Never copy a cached timeline: authorization may change while the panel is open.
            Button(controls, "export", () =>
            {
                var current = Timeline();
                if (current.Length > 0) DisplayServer.ClipboardSet(string.Join("\n", current.SelectMany(g => HistoryDetail(g).Prepend(NodeText(g.Primary.Node)))));
                Draw();
            });
            foreach (var group in Slice(body, Timeline()))
            {
                var card = WorkspaceUi.Card(body);
                var node = group.Primary.Node;
                Text(card, NodeText(node));
                Button(Row(card), "evidence", () => Toggle(node.Id), expanded == node.Id);
                if (expanded == node.Id) foreach (string line in HistoryDetail(group)) Text(card, line, WorkspaceUi.Muted);
            }
        }
    }
}
