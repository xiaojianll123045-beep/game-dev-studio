using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private int _competitorSection;
    private int _competitorRosterSelection;
    private static string CompetitionText(string key, params object[] values) => values.Length == 0
        ? Loc.Tr("industry.competition." + key) : Loc.TrF("industry.competition." + key, values);

    private void BuildIndustryRivals(VBoxContainer body)
    {
        var links = WorkspaceUi.Actions();
        links.AddChild(WorkspaceUi.ActionButton(DirectoryLabel("world_dir.companies"), () => ShowWorldDirectoryDesk()));
        links.AddChild(WorkspaceUi.ActionButton(DirectoryLabel("world_dir.products"), () => ShowWorldDirectoryDesk(true)));
        body.AddChild(links);
        var sections = new (string Id, Action<VBoxContainer> Draw)[] {
            ("market", BuildCompetitorMarketDirectory),
            ("directory", BuildCompetitorCorporateDirectory),
            ("disclosures", BuildCompetitorIntelligence),
            ("diplomacy", BuildCompetitorDiplomacy),
            ("court", BuildCompetitorLiquidation)
        };
        var chooser = new OptionButton { Name = "CompetitorSection", FitToLongestItem = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AccessibilityName = Loc.Tr("industry.tab.rivals") };
        foreach (var section in sections) chooser.AddItem(CompetitionText(section.Id));
        chooser.Select(_competitorSection);
        body.AddChild(chooser);
        var page = WorkspaceUi.Stack();
        body.AddChild(page);
        void Draw(int index) {
            _competitorSection = index;
            WorkspaceUi.Clear(page);
            var section = sections[index];
            section.Draw(page);
            if (section.Id != "diplomacy")
                RegisterIndustryGuide(body, "rivals_" + section.Id, CompetitionText(section.Id));
            else if (page.GetChildCount() == 0)
                RegisterLesson(body, "diplomacy", "tut.window.diplomacy");
        }
        chooser.ItemSelected += selected => Draw((int)selected);
        Draw(_competitorSection);
    }

}
