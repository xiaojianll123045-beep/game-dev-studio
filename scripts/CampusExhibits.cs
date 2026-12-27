using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const int CampusShelfSize = 16;

    private int _campusExhibitCount;
    private (int Devices, int Products, int Events, int Milestones, int Awards) _campusExhibitRevision;
    private (int, int, int, int, int) CampusCollectionRevision() => (Industry.Archive.Devices.Count, Hardware.Products.Count,
        Industry.Archive.Events.Count, Industry.Milestones.Count, _achMgr.Unlocked.Count);
    private bool CampusExhibitsChanged() => _campusGallery && _campusExhibitRevision != CampusCollectionRevision();

    private static bool CampusWallExhibit(string id) => id.StartsWith("technology:", StringComparison.Ordinal) ||
        id.StartsWith("frontier:shipped:", StringComparison.Ordinal) || id is "frontier:title" or "frontier:legend";

    private string[] CampusExhibitIds()
    {
        _campusExhibitRevision = CampusCollectionRevision();
        var cards = ArchiveCards();
        return cards.Where(c => c.Device != null || c.Event != null && CampusWallExhibit(c.Event.Entry.Id))
            .Select(c => c.Id.StartsWith("device/", StringComparison.Ordinal) && c.Kind == ArchiveKind.Chip ? "chip/" + c.Id : c.Id)
            .Concat(_achMgr.Unlocked.Order(StringComparer.Ordinal).Select(id => "award/" + id)).ToArray();
    }

    private void OpenCampusExhibit(string id)
    {
        if (id.StartsWith("award/", StringComparison.Ordinal)) {
            string key = id[6..];
            if (!_achMgr.Unlocked.Contains(key)) return;
            var award = _achMgr.AllAchievements.Find(a => a.Id == key);
            AchievementV231Catalog.ById.TryGetValue(key, out var definition);
            var body = CampusWindowBody(definition?.Title ?? award?.Name ?? Loc.Tr("workui.ach.title"), "CampusAwardFile");
            var face = WorkspaceUi.Card(body);
            WorkspaceUi.Heading(face, definition?.Title ?? award?.Name ?? Loc.Tr("workui.ach.title"), Loc.Tr("campus.archive.award_status"));
            if ((definition?.Description ?? award?.Desc) is { Length: > 0 } description) face.AddChild(WorkspaceUi.Text(description));
            if (definition?.Lore is { Length: > 0 } lore) face.AddChild(WorkspaceUi.Text(lore));
            DrawCampusAwardEvidence(face, key);
            return;
        }
        var cards = ArchiveCards();
        if (id.StartsWith("chip/device/", StringComparison.Ordinal)) id = id[5..];
        if (cards.Find(c => c.Id == id) is not { } chosen) return;
        var sheet = CampusWindowBody(chosen.Title, "CampusArchiveFile");
        DrawArchiveFile(sheet, chosen, cards, OpenCampusExhibit);
    }

    partial void DrawCampusMilestoneReview(VBoxContainer file, IndustryMilestone entry, List<ArchiveCard> cards, Action<string> select)
    {
        if (entry.Id == "campus.garage") {
            var floor = Estate.Floors.Find(f => f.Id == Estate.HeritageFloor);
            if (floor != null) {
                WorkspaceUi.Heading(file, CText("heritage"), ArchiveDate(floor.HeritageMonth) + " · " + CampusRegionName(floor.Region));
                // A leaseback clears the building's remaining capital basis. Only show a retained construction invoice.
                if (floor.HeritageCost > 0) ArchiveChart(file, ArchiveDate(floor.HeritageMonth),
                    [new(CText("heritage"), 0, -floor.HeritageCost), new(HardwareText("net"), -floor.HeritageCost, -floor.HeritageCost, Total: true)]);
            }
            return;
        }
        if (entry.Id.StartsWith("technology:", StringComparison.Ordinal) &&
            IndustryTech.Decisions.Find(d => d.ProposalId == entry.Id[11..]) is { } decision) {
            WorkspaceUi.Heading(file, Loc.Tr("campus.archive.qualification"),
                ArchiveDate(decision.StartedMonth) + " → " + ArchiveDate(decision.CompletedMonth));
            file.AddChild(WorkspaceUi.Text(Loc.Tr("campus.archive.months") + $"   {decision.CompletedMonth - decision.StartedMonth}"));
            return;
        }
        if (entry.Id == "frontier:title" && Industry.Archive.Events.GetValueOrDefault(entry.Id)?.Facts is { } facts &&
            facts.TryGetValue("publishing", out double pub) && facts.TryGetValue("licensing", out double license) && facts.TryGetValue("hardware", out double hw)) {
            double total = pub + license + hw;
            ArchiveChart(file, ArchiveDate(entry.Month), [new(Loc.Tr("campus.archive.publishing"), 0, pub),
                new(Loc.Tr("campus.archive.licensing"), pub, pub + license), new(Loc.Tr("campus.archive.hardware"), pub + license, total),
                new(Loc.Tr("ui.summary_total"), total, total, Total: true)]);
            return;
        }
        string wall = entry.Id.StartsWith("frontier:shipped:", StringComparison.Ordinal) ? entry.Id[17..] :
            entry.Id == "frontier:legend" ? Frontiers.FirstWall : null;
        if (wall == null || FrontierProject(wall) is not { Stage: IndustryFrontierStage.Shipped } project || project.ShippedMonth != entry.Month) return;
        WorkspaceUi.Heading(file, FrontierText("route." + project.Route), ArchiveDate(project.ShippedMonth));
        if (cards.Find(c => c.Id == "game/" + project.Flagship) is { } launch) {
            file.AddChild(WorkspaceUi.ActionButton(launch.Title, () => select(launch.Id)));
            if (launch.Game?.Receipt != null || launch.LegacyGame?.Market?.Receipts.Any(r => r.Age == 0) == true)
                DrawArchiveDetail(file, launch, cards, select);
        }
        double net = (double)project.Receipts - project.Spent;
        ArchiveChart(file, Loc.TrF("campus.archive.accounts_through", ArchiveDate(GameMonth)),
            [new(Loc.Tr("campus.archive.outlays"), 0, -project.Spent),
             new(Loc.Tr("campus.archive.receipts"), -project.Spent, net), new(HardwareText("net"), net, net, Total: true)]);
    }
}
