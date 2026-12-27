using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private static IndustryInfluenceWork PlayerInfluenceSource(IndustryInfluenceEvent entry) =>
        entry?.Origin.StudioId == IndustryInfluence.PlayerStudioId ? entry.Origin :
        entry?.Source.StudioId == IndustryInfluence.PlayerStudioId ? entry.Source : null;

    private string InfluenceDate(int month) => Loc.TrF("industry.date", CalendarYearAt(month), month % 12 + 1);

    internal static string InfluenceModule(int id) => id switch
    {
        DesignBlueprint.Exploration3D => EngineeringText.Get("exploration3d"),
        DesignBlueprint.OnlineCoop => EngineeringText.Get("onlinecoop"),
        DesignBlueprint.PrecisionTrials => Loc.Tr("creative.precision"),
        DesignBlueprint.LargeMaps => Loc.Tr("blueprint.maps"),
        DesignBlueprint.LocalCoop => Loc.Tr("blueprint.coop"),
        DesignBlueprint.Permadeath => Loc.Tr("blueprint.permadeath"),
        DesignBlueprint.EnvironmentalNarrative => Loc.Tr("blueprint.narrative"),
        DesignBlueprint.PhysicsShortcuts => Loc.Tr("blueprint.physics"),
        DesignBlueprint.GarageScrolling => Loc.Tr("garage.module.name"),
        _ => "—"
    };

    internal static string InfluenceGenreName(string title, int module) => Loc.TrF("industry.history.genre_name", title, InfluenceModule(module));

    private static string InfluenceRecognition(IndustryInfluenceEvent entry) =>
        InfluenceGenreName(entry.Origin.Title, entry.ModuleId) + "\n" + Loc.TrF("industry.social.recognition", entry.IndependentStudios, InfluenceModule(entry.ModuleId), entry.Origin.Title, entry.Origin.Genre.Name());

    private static void AddInfluenceDetails(Container card, IndustryInfluenceEvent entry)
    {
        card.AddChild(WorkspaceUi.Text(Loc.TrF("industry.archive.copied", InfluenceModule(entry.ModuleId), entry.Source.Title, entry.Source.StudioName), 14));
        if (entry.Origin.WorkId != entry.Source.WorkId)
            card.AddChild(WorkspaceUi.Text(Loc.TrF("industry.archive.origin", entry.Origin.Title, entry.Origin.StudioName), 13, WorkspaceUi.Muted));
        if (entry.Kind == IndustryInfluenceKind.Variation) AddInfluenceVariation(card, entry.AddedModules);
    }

    private static void AddInfluenceVariation(Container card, int addedMask)
    {
        if (addedMask == 0) return;
        var added = IndustryInfluence.Modules.Where(module => (addedMask & module) != 0).Select(InfluenceModule);
        card.AddChild(WorkspaceUi.Text(Loc.TrF("industry.archive.variation", string.Join(Loc.Tr("career.name_separator"), added)), 14, WorkspaceUi.Accent));
    }

    private void AddInfluenceWitnesses(Container card, IndustryInfluenceEvent entry)
    {
        card.AddChild(WorkspaceUi.Text(Loc.TrF("industry.archive.origin", entry.Origin.Title, entry.Origin.StudioName), 13));
        if (entry.SupportingWorks.IsDefaultOrEmpty) return;
        card.AddChild(WorkspaceUi.Text(Loc.Tr("industry.archive.witnesses"), 13, WorkspaceUi.Accent));
        foreach (var work in entry.SupportingWorks)
        {
            string release = Loc.TrF("industry.archive.release", work.StudioName, work.Title);
            card.AddChild(WorkspaceUi.Text(Loc.TrF("social.post_meta", release, InfluenceDate(work.ReleaseMonth)), 13, WorkspaceUi.Muted));
            if (entry.VariationWork?.WorkId == work.WorkId && entry.VariationSource is { } model)
                AddInfluenceVariation(card, work.ModuleMask & ~model.ModuleMask);
        }
    }

    private Action AddProjectInfluenceHistory(Container body, GameProject game)
    {
        var card = WorkspaceUi.Card(body, rail: WorkspaceUi.Accent);
        card.Name = "ProjectInfluenceHistory";
        const int pageSize = 2;
        int page = 0, revision = -1, language = -1;
        bool recognition = false;

        void Draw()
        {
            revision = _influenceRevision;
            language = Loc.CurrentLang;
            WorkspaceUi.Clear(card);
            card.AddChild(WorkspaceUi.Text(Loc.Tr("industry.archive.title"), 17));
            if (IndustryPlaytestLegacy.ArchiveText(game, this) is { Length: > 0 } playtest)
                card.AddChild(WorkspaceUi.Text(playtest, 14));
            var history = _competitor?.GetInfluenceHistory(game);
            if (history == null || history.Count == 0)
            {
                card.AddChild(WorkspaceUi.Text(Loc.Tr("industry.archive.empty"), 13, WorkspaceUi.Muted));
                return;
            }

            int milestones = history.Count(e => e.Kind == IndustryInfluenceKind.CulturalHistory);
            int releases = history.Count - milestones;
            if (releases == 0 || milestones == 0) recognition = releases == 0;
            if (releases > 0 && milestones > 0)
            {
                var tabs = WorkspaceUi.Actions();
                card.AddChild(tabs);
                void Tab(string key, int count, bool culture) => tabs.AddChild(WorkspaceUi.ActionButton(Loc.TrF(key, count), () => {
                    if (culture == recognition) return;
                    recognition = culture;
                    page = 0;
                    Draw();
                }, primary: recognition == culture));
                Tab("industry.archive.count", releases, false);
                Tab("industry.archive.recognitions", milestones, true);
            }
            else card.AddChild(WorkspaceUi.Text(Loc.TrF(recognition ? "industry.archive.recognitions" : "industry.archive.count", history.Count), 13, WorkspaceUi.Accent));

            var entries = history.Reverse().Where(e => (e.Kind == IndustryInfluenceKind.CulturalHistory) == recognition);
            int pages = ((recognition ? milestones : releases) + pageSize - 1) / pageSize;
            page = Math.Min(page, pages - 1);
            foreach (var entry in entries.Skip(page * pageSize).Take(pageSize))
            {
                card.AddChild(new HSeparator());
                var row = WorkspaceUi.Stack(3);
                card.AddChild(row);
                row.AddChild(WorkspaceUi.Text(InfluenceDate(entry.Month), 12, WorkspaceUi.Muted));
                if (recognition)
                {
                    row.AddChild(WorkspaceUi.Text(InfluenceRecognition(entry), 15));
                    AddInfluenceWitnesses(row, entry);
                }
                else
                {
                    row.AddChild(WorkspaceUi.Text(Loc.TrF("industry.archive.release", entry.Adopter.StudioName, entry.Adopter.Title), 15));
                    AddInfluenceDetails(row, entry);
                }
            }
            if (pages <= 1) return;
            var paging = WorkspaceUi.Actions();
            card.AddChild(paging);
            var back = WorkspaceUi.ActionButton(Loc.Tr("social.previous"), () => { page--; Draw(); });
            var next = WorkspaceUi.ActionButton(Loc.Tr("social.next"), () => { page++; Draw(); });
            back.Disabled = page == 0;
            next.Disabled = page == pages - 1;
            paging.AddChild(back);
            paging.AddChild(WorkspaceUi.Text(Loc.TrF("social.page", page + 1, pages), color: WorkspaceUi.Muted));
            paging.AddChild(next);
        }

        Draw();
        return () => {
            if ((revision != _influenceRevision || language != Loc.CurrentLang) && !WorkspaceUi.HasPendingButtonPress(card)) Draw();
        };
    }
}
