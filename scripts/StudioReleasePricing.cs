using System;
using System.Globalization;
using Godot;

public partial class GameManager
{
    private static string PricingText(string key) => Loc.Tr("development.release_price." + key);

    private void AddReleasePricingEntry(Container row, GameProject project)
    {
        if (_devMgr.GetReleasePricing(project) == null) return;
        var open = WorkspaceUi.ActionButton(PricingText("manage"), () => OpenReleasePricing(project));
        open.Name = "OpenReleasePricing";
        row.AddChild(open);
    }

    private void OpenReleasePricing(GameProject project)
    {
        var status = _devMgr.GetReleasePricing(project);
        if (status == null) return;
        var window = MakeWorkspaceWindow(PricingText("manage"), new(680, 555), new(350, 270));
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var body = WorkspaceUi.Stack();
        scroll.AddChild(body);
        body.AddChild(ReleaseCatalogue.Title(project, UiTheme.Size("section")));
        var editor = WorkspaceUi.Stack();
        body.AddChild(editor);
        RegisterDistributionGuide(window, project);
        void Draw(string notice = "")
        {
            WorkspaceUi.Clear(editor);
            status = _devMgr.GetReleasePricing(project);
            if (status == null) { CloseManagementPanel(window); return; }
            var summary = WorkspaceUi.Card(editor, WorkspaceUi.Soft);
            summary.AddChild(WorkspaceUi.Text(PricingText("current") + "  ·  " + ReleaseTermsText(status.Current)));
            string date = Loc.TrF("date.year_month_fmt", CalendarYearAt(status.NextSettlementMonth), status.NextSettlementMonth % 12 + 1);
            var next = WorkspaceUi.Text(Loc.TrF("development.release_price.next", date) + "  ·  " + ReleaseTermsText(status.NextSettlement));
            next.Name = "ReleasePricingNext";
            summary.AddChild(next);
            AddTitleCopyProtection(summary, project);
            if (notice.Length > 0) summary.AddChild(WorkspaceUi.Text(notice, color: WorkspaceUi.Accent));
            var actions = WorkspaceUi.Actions();
            editor.AddChild(actions);
            var form = WorkspaceUi.Stack();
            editor.AddChild(form);
            var appeal = new ConsumerAppealDesk(this, editor, "RepriceAppeal");
            var group = new ButtonGroup();
            var baseline = status.NextSettlement;
            bool paid = baseline.Model == PriceModel.BuyToPlay;
            void Choice(GameReleasePriceAction action, string label)
            {
                var button = WorkspaceUi.ActionButton(label, () => Edit(action));
                button.Name = "ReleaseAction" + action;
                button.ToggleMode = true;
                button.ButtonGroup = group;
                actions.AddChild(button);
                if (actions.GetChildCount() == 1) { button.ButtonPressed = true; Edit(action); }
            }
            void Edit(GameReleasePriceAction action)
            {
                WorkspaceUi.Clear(form);
                var inputs = WorkspaceUi.Actions();
                form.AddChild(inputs);
                LineEdit value = null, duration = null;
                LineEdit Field(string name, string label, double initial)
                {
                    var stack = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
                    inputs.AddChild(stack);
                    stack.AddChild(WorkspaceUi.Text(label, UiTheme.Size("body")));
                    var input = LUI.Input(width: 130);
                    input.Name = name;
                    input.Text = initial.ToString("0.##", U01Numbers.Culture);
                    input.SelectAllOnFocus = true;
                    input.VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.NumberDecimal;
                    stack.AddChild(input);
                    return input;
                }
                if (action == GameReleasePriceAction.SetPrice)
                    value = Field("ReleasePriceValue", U01Numbers.Format($"{PricingText("list")} (¥{GameReleasePricing.MinPaidPrice}–{GameReleasePricing.MaxPaidPrice:N0})"), baseline.ListPrice);
                if (action == GameReleasePriceAction.SetDiscount)
                {
                    value = Field("ReleasePriceValue", PricingText("percent"), baseline.DiscountFraction > 0 ? baseline.DiscountFraction * 100 : 50);
                    duration = Field("ReleaseDiscountMonths", Loc.Tr("devmenu.months_unit"), Math.Max(1, baseline.DiscountMonthsRemaining));
                }
                if (action is GameReleasePriceAction.MakeFree or GameReleasePriceAction.SetMonetization)
                    value = Field("ReleasePriceValue", Loc.Tr("dev.ad_intensity") + " (0–100%)", baseline.MonetizationIntensity * 100);
                if (action == GameReleasePriceAction.MakeFree) form.AddChild(WorkspaceUi.Text(PricingText("permanent"), color: WorkspaceUi.Warn));
                var preview = WorkspaceUi.Text("");
                preview.Name = "ReleasePricePreview";
                form.AddChild(preview);
                var buttons = WorkspaceUi.Actions();
                form.AddChild(buttons);
                GameReleasePricePreview quote = null;
                var confirm = WorkspaceUi.ActionButton(Loc.Tr("ui.confirm"), () =>
                {
                    bool applied = _devMgr.ApplyReleasePriceChange(project, quote);
                    Draw(PricingText(applied ? "saved" : "stale"));
                }, primary: true);
                confirm.Name = "ReleasePriceConfirm";
                buttons.AddChild(confirm);
                var cancel = WorkspaceUi.ActionButton(Loc.Tr("ui.cancel"), () => CloseManagementPanel(window));
                cancel.Name = "ReleasePriceCancel";
                buttons.AddChild(cancel);
                void Update()
                {
                    GameReleasePriceChange change = null;
                    if (action == GameReleasePriceAction.EndDiscount) change = GameReleasePriceChange.EndDiscount();
                    else if (TryPricingNumber(value.Text, out double number))
                    {
                        change = action switch
                        {
                            GameReleasePriceAction.SetPrice => GameReleasePriceChange.SetPrice(number),
                            GameReleasePriceAction.SetDiscount when int.TryParse(duration.Text, out int months) => GameReleasePriceChange.SetDiscount(number / 100, months),
                            GameReleasePriceAction.MakeFree => GameReleasePriceChange.MakeFree(number / 100),
                            GameReleasePriceAction.SetMonetization => GameReleasePriceChange.SetMonetization(number / 100),
                            _ => null
                        };
                    }
                    quote = change == null ? null : _devMgr.PreviewReleasePriceChange(project, change);
                    // The displayed settlement date and starting terms must match this quote.
                    if (quote != null && (quote.EffectiveMonth != status.NextSettlementMonth || quote.Before != baseline)) quote = null;
                    confirm.Disabled = quote == null;
                    var terms = quote?.After ?? baseline;
                    appeal.Update(project.Genre, project.Theme, terms.SalePrice,
                        project.ReleaseReviewScore, terms.Model == PriceModel.Free, project.ExistingDesktopId,
                        valid: quote != null || (action == GameReleasePriceAction.SetPrice && TryPricingNumber(value.Text, out var unchanged) && unchanged == baseline.ListPrice));
                    preview.Text = quote == null ? PricingText("edit_hint") : ReleaseTermsText(quote.Before) + "  →  " + ReleaseTermsText(quote.After) + "\n" +
                        Loc.TrF("development.release_price.review", quote.ReviewDelta);
                    if (quote != null)
                        foreach (var adjustment in _devMgr.PreviewGameDealerMarkdown(project, quote))
                            preview.Text += U01Numbers.Format($"\n{CampusRegionName(adjustment.Region)} · {adjustment.Dealer} · {Loc.Tr("r2.u01.protection")} ¥{adjustment.Allowance:N2} · {Loc.Tr("r2.u01.returns")} {adjustment.Returned:N0}");
                }
                if (value != null) value.TextChanged += _ => Update();
                if (duration != null) duration.TextChanged += _ => Update();
                Update();
            }
            if (paid)
            {
                Choice(GameReleasePriceAction.SetPrice, PricingText("list"));
                if (baseline.ListPrice > 0) Choice(GameReleasePriceAction.SetDiscount, PricingText("discount"));
                if (baseline.DiscountMonthsRemaining > 0) Choice(GameReleasePriceAction.EndDiscount, PricingText("end"));
                if (_devMgr.PreviewReleasePriceChange(project, GameReleasePriceChange.MakeFree()) != null)
                    Choice(GameReleasePriceAction.MakeFree, PricingText("free"));
            }
            else Choice(GameReleasePriceAction.SetMonetization, Loc.Tr("dev.ad_intensity"));
            U01Trade(editor, project, () => Draw());
            U01Advertising(editor, project, () => Draw());
        }
        Draw();
        var timer = new Timer { WaitTime = .5, Autostart = true };
        window.AddChild(timer);
        timer.Timeout += () =>
        {
            if (window.IsVisibleInTree() && !WorkspaceUi.HasPendingButtonPress(editor) && _devMgr.GetReleasePricing(project) != status)
                Draw(PricingText("stale"));
        };
    }

    private static bool TryPricingNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint, U01Numbers.Culture, out value) ||
        double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    private static string ReleaseTermsText(GameReleasePriceTerms terms)
    {
        if (terms.Model == PriceModel.Free) return U01Numbers.Format($"¥{0:N2} · {Loc.Tr("dev.free_play")} · {terms.MonetizationIntensity:P0}");
        if (terms.DiscountMonthsRemaining == 0) return U01Numbers.Format($"¥{terms.SalePrice:N2}");
        return U01Numbers.Format($"¥{terms.ListPrice:N2} → ¥{terms.SalePrice:N2} (−{terms.DiscountFraction:P0} · {terms.DiscountMonthsRemaining} {Loc.Tr("devmenu.months_unit")})");
    }
}
