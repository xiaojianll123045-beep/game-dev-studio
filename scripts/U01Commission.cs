using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private string U01CommissionTerms(long fee, int due, int scheduled) =>
        Loc.TrF("ui.money", fee) + " · " + Loc.Tr("r2.u01.arrival") + " " + CommissionDate(due) +
        (scheduled == due ? "" : " → " + CommissionDate(scheduled));

    private void U01Commission(Container card, GameProject project, Action refresh)
    {
        card.AddChild(WorkspaceUi.Text(Loc.Tr("industry.outsourcing.localization")));
        var regions = RegionalMarket.Regions.ToArray();
        var region = new OptionButton();
        foreach (var id in regions) region.AddItem(CampusRegionName(id));
        region.Select(Math.Max(0, Array.IndexOf(regions, HomeRegion)));
        var language = new OptionButton();
        var voice = new CheckBox { Text = Loc.Tr("comp.voice_acting") };
        var qa = new CheckBox { Text = "QA", ButtonPressed = true };
        global::Theme.StyleToggle(voice);
        global::Theme.StyleToggle(qa);
        foreach (var node in new Control[] { region, language, voice, qa }) card.AddChild(node);
        var owner = new OptionButton { Name = "TranslationOwner" };
        var options = new System.Collections.Generic.List<TranslationOwner>();
        card.AddChild(owner);
        string[] languages = [];
        var saved = WorkspaceUi.Text("");
        card.AddChild(WorkspaceUi.ActionButton(TalentT("保存该设置", "Save this setting"), () => {
            saved.Text = SaveTranslationOwner(languages[language.Selected], options[owner.Selected])
                ? MarketText("saved") : Loc.Tr("fix.f17.unavailable");
        }));
        card.AddChild(saved);
        var detail = WorkspaceUi.Text("");
        card.AddChild(detail);
        GameLocalizationQuote quote = null;
        var confirm = WorkspaceUi.ActionButton(Loc.Tr("ui.confirm"), () => { OrderGameLocalization(project, quote); refresh(); });
        confirm.Name = "U01Translate";
        region.Name = "U01Region";
        card.AddChild(confirm);
        void Owners()
        {
            string code = languages[language.Selected];
            saved.Text = "";
            owner.Clear();
            options.Clear();
            owner.AddItem(TalentT("自动委外", "Automatic outsourcing"));
            options.Add(null);
            foreach (var team in _teamMgr.Teams.Where(t => t.Members.Any(e => ServiceLanguages(e).Contains(code))))
            {
                owner.AddItem(TalentT("团队", "Team") + " · " + team.Name);
                options.Add(new(TeamId: team.DesktopId));
            }
            foreach (string vendor in CommissionMarketProviders())
            {
                owner.AddItem(TalentT("外包公司", "Vendor") + " · " + vendor);
                options.Add(new(Vendor: vendor));
            }
            var previous = SavedTranslationOwner(code);
            int selected = options.IndexOf(previous);
            if (selected < 0)
            {
                selected = options.Count;
                owner.AddItem(Loc.Tr("fix.f17.unavailable") + " · " + (previous.Vendor ?? previous.TeamId));
                options.Add(previous);
            }
            owner.Select(selected);
            Preview();
        }
        void Preview()
        {
            quote = PreviewGameLocalization(project, new(regions[region.Selected], languages[language.Selected], voice.ButtonPressed, qa.ButtonPressed)
                { Owner = options[owner.Selected] });
            detail.Text = Loc.TrF("r2.u01.volume", quote.Words, quote.VoiceWords, quote.QaHours) + $" · +{quote.ConversionBoost:P0}\n" +
                U01CommissionTerms(quote.Fee, quote.Due, quote.Scheduled) + " " + quote.DisabledReason;
            confirm.Disabled = !quote.CanOrder;
        }
        void Region()
        {
            languages = GameLocalizationLanguages(regions[region.Selected]).ToArray();
            language.Clear();
            foreach (string id in languages) language.AddItem(Loc.LangLabels[Array.IndexOf(Loc.LangNames, id)]);
            language.Select(0);
            Owners();
        }
        region.ItemSelected += _ => Region();
        language.ItemSelected += _ => Owners();
        owner.ItemSelected += _ => { saved.Text = ""; Preview(); };
        voice.Toggled += _ => Preview();
        qa.Toggled += _ => Preview();
        Region();
        card.AddChild(WorkspaceUi.Text(Loc.Tr("fix.f06.audio_commission")));
        var scope = new SpinBox { MinValue = 1, MaxValue = 100, Value = 100, Suffix = "%" };
        var audio = WorkspaceUi.Text("");
        AudioCommissionPreview displayed = null;
        var submit = WorkspaceUi.ActionButton(Loc.Tr("ui.confirm"), () => {
            float share = (float)scope.Value / 100;
            if (displayed == PreviewAudioCommission(project, share)) PlaceAudioCommission(project, share);
            refresh();
        });
        card.AddChild(scope);
        card.AddChild(audio);
        submit.Name = "U01Audio";
        card.AddChild(submit);
        void Audio()
        {
            var q = displayed = PreviewAudioCommission(project, (float)scope.Value / 100);
            audio.Text = (q.Order is {} o ? U01CommissionTerms(o.Fee, o.Due, o.Scheduled) + $" · {q.ModuleShare:P0} · {Loc.Tr("review.audio")} +{q.ExpectedQuality:0.#}" : "") + " " + q.BlockedReason;
            submit.Disabled = q.BlockedReason != null;
        }
        scope.ValueChanged += _ => Audio();
        Audio();
    }
}
