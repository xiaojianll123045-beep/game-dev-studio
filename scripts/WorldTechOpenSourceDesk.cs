using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string OpenSourceText(string key, params object[] args) => Loc.TrF("industry.open_source." + key, args);

    private string OpenSourceTechName(string id) => TechTreeData.AllTech.TryGetValue(id, out var tech) ? tech.Name :
        WorldTechCatalog.BuiltIn.Find(id) is {} definition ? TopologyTitle(definition) : LanguageResearch.Supplement.FindPublishedLanguage(id)?.Plan?.Name ?? id;

    private static OptionButton OpenSourcePicker(Container parent, string label)
    {
        var choices = new OptionButton { FitToLongestItem = false, AccessibilityName = label,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        Theme.StyleOptionButton(choices);
        parent.AddChild(choices);
        return choices;
    }

    private void ShowOpenSourceDesk()
    {
        var panel = MakePanel(OpenSourceText("title"));
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var list = WorkspaceUi.Stack();
        list.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(list);
        var state = WorldTechnology;
        void Settle(Func<bool> command) {
            if (!panel.IsInsideTree() || panel.IsQueuedForDeletion() || !ReferenceEquals(WorldTechnology, state)) return;
            if (!command()) ShowToast(OpenSourceText("title"), OpenSourceText("unavailable"), DeskGold);
            ShowOpenSourceDesk();
        }

        var own = WorkspaceUi.Card(list);
        WorkspaceUi.Heading(own, OpenSourceText("publish"), OpenSourceText("terms", OpenSourceBalance.Value.DeveloperFansPerTechnology));
        var eligible = PublishableOpenTechnologies(PlayerTechCompany).ToArray();
        if (eligible.Length == 0) own.AddChild(WorkspaceUi.Text(OpenSourceText("no_title")));
        else {
            var picker = OpenSourcePicker(own, OpenSourceText("publish"));
            foreach (string id in eligible) picker.AddItem(OpenSourceTechName(id));
            own.AddChild(WorkspaceUi.ActionButton(OpenSourceText("publish"), () =>
                Settle(() => PublishOpenTechnology(PlayerTechCompany, eligible[picker.Selected])), true));
        }

        var catalog = WorkspaceUi.Card(list);
        WorkspaceUi.Heading(catalog, OpenSourceText("catalog"));
        var releases = state.ToSave().Evidence.Where(row => WorldTechOpenSource.IsPublication(row) && state.IsAvailable(row.TechId))
            .OrderBy(row => row.TechId, StringComparer.Ordinal).ToArray();
        if (releases.Length == 0) { catalog.AddChild(WorkspaceUi.Text(OpenSourceText("empty"))); return; }

        var names = TopologyCompanyNames(out var active);
        var products = OpenSourcePicker(catalog, OpenSourceText("catalog"));
        foreach (var row in releases) products.AddItem(OpenSourceTechName(row.TechId));
        var detail = WorkspaceUi.Text(""); catalog.AddChild(detail);
        var recipients = OpenSourcePicker(catalog, OpenSourceText("recipient"));
        var adopt = WorkspaceUi.ActionButton(OpenSourceText("deliver"), () => Settle(() =>
            recipients.Selected >= 0 && AdoptOpenTechnology(recipients.GetItemMetadata(recipients.Selected).AsString(), releases[products.Selected].TechId, releases[products.Selected].EvidenceId)));
        catalog.AddChild(adopt);
        var notify = WorkspaceUi.ActionButton(OpenSourceText("notify_all"), () => Settle(() => NotifyOpenTechnology(releases[products.Selected].TechId, releases[products.Selected].EvidenceId)));
        catalog.AddChild(notify);
        var withdraw = WorkspaceUi.ActionButton(OpenSourceText("withdraw"), () => Settle(() => WithdrawOpenTechnology(releases[products.Selected].TechId, releases[products.Selected].EvidenceId)));
        catalog.AddChild(withdraw);
        void DrawRecipients() {
            var release = releases[products.Selected];
            int month = release.Month.Value;
            int count = state.ToSave().Evidence.Count(row => WorldTechOpenSource.AdoptedRelease(row, release));
            detail.Text = OpenSourceText("published", names.GetValueOrDefault(release.CompanyId, release.CompanyId),
                Loc.TrF("industry.date", CalendarYearAt(month), month % 12 + 1), count);
            recipients.Clear();
            foreach (string id in EligibleOpenSourceRecipients(release, active).Where(id => id == PlayerTechCompany)) {
                recipients.AddItem(names[id]); recipients.SetItemMetadata(recipients.ItemCount - 1, id);
            }
            recipients.Visible = adopt.Visible = recipients.ItemCount > 0;
            if (adopt.Visible) {
                var preview = PreviewOpenTechnologyAdoption(PlayerTechCompany, release.TechId, release.EvidenceId);
                adopt.Disabled = preview.Reason != null;
                adopt.Text = OpenSourceText("deliver") + $" · ¥{preview.IntegrationCost:N0}";
            }
            var block = WorldTechOpenSource.WithdrawalBlock(state, release, GameMonth);
            notify.Visible = block != "withdrawn";
            notify.Disabled = !PendingOpenSourceNotices(release, active).Any();
            var notices = Industry.OpenSourceNotices?.Where(n => n.Technology == release.TechId &&
                n.Publisher == release.CompanyId && n.ReleaseMonth == release.Month && (n.ReleaseId == null || n.ReleaseId == release.EvidenceId)).ToArray() ?? [];
            if (notices.Length > 0) detail.Text += "\n" + OpenSourceText("notified", notices.Length, notices.Count(n => n.Adopted));
            withdraw.Visible = release.CompanyId == PlayerTechCompany;
            withdraw.Disabled = block != null;
            if (block == "withdrawn" || withdraw.Visible && block != null) detail.Text += "\n" + OpenSourceText(block);
            else if (!EligibleOpenSourceRecipients(release, active).Any()) detail.Text += "\n" + OpenSourceText("all_adopted");
        }
        products.ItemSelected += _ => DrawRecipients();
        DrawRecipients();
    }
}
