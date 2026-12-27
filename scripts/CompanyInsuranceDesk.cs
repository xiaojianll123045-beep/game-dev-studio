using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    internal static string InsuranceName(string id)
    {
        string key = "insurance.name." + id;
        string name = Loc.Tr(key);
        return name == key ? id : name;
    }

    private static string InsuranceSiteName(InsuranceSite site) =>
        !string.IsNullOrWhiteSpace(site.Name) && site.Name != site.Id && !site.Name.StartsWith(site.Id + "/", StringComparison.Ordinal)
            ? site.Name : InsuranceLocationFallback(site.Id);

    private static string InsuranceLocationFallback(string siteId) => siteId switch
    {
        "studio" => Loc.Tr("insurance.site.studio"),
        InsuredComputerHosts => Loc.Tr("insurance.site.hosts"),
        CompanyInsuranceSiteId => Loc.Tr("insurance.blanket"),
        _ => siteId?.Split('/') switch
        {
            ["floor", var floor] when int.TryParse(floor, out int id) => Loc.TrF("insurance.site.floor", id),
            ["campus", var campus] when int.TryParse(campus, out int campusId) => $"{Loc.Tr("automation.site")} #{campusId}",
            _ => Loc.Tr("insurance.offer.site")
        }
    };

    private string InsuranceLocationName(string siteId)
    {
        var current = InsurableSites().FirstOrDefault(site => site.Id == siteId);
        return current == null ? InsuranceLocationFallback(siteId) : InsuranceSiteName(current);
    }

    private static string InsuranceTitle(InsuranceProduct product)
    {
        string key = "insurance.product." + product.Id;
        string title = Loc.Tr(key);
        if (title != key && InsuranceRules.UsesBuiltInProductName(product)) return title;
        return Loc.UiText(product.Zh, product.En);
    }

    private static string InsuranceCoverage(InsuranceProduct product) =>
        Loc.TrF("insurance.terms.perils", string.Join(" / ", product.Perils.Select(InsuranceName))) + "\n" +
        Loc.TrF("insurance.terms.losses", string.Join(" / ", product.LossKinds.Select(InsuranceName)));

    private static void InsurancePicker(Container parent, string label, Control picker)
    {
        var row = WorkspaceUi.Actions();
        parent.AddChild(row);
        row.AddChild(WorkspaceUi.Text(label));
        row.AddChild(picker);
    }

    private static LineEdit InsuranceAmountField(Container parent, string key, decimal value)
    {
        var input = new LineEdit { Text = value.ToString(System.Globalization.CultureInfo.InvariantCulture), CustomMinimumSize = new(135,0) };
        InsurancePicker(parent, Loc.Tr(key), input);
        return input;
    }

    private static bool ReadInsuranceAmount(LineEdit field, out decimal value) =>
        decimal.TryParse(field.Text.Trim(), System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.CurrentCulture, out value) ||
        decimal.TryParse(field.Text.Trim(), System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out value);

    internal void FillInsuranceDesk(VBoxContainer page, Action refresh)
    {
        var carriers = InsuranceOptions().ToArray();
        var sites = InsuranceOfferSites().ToArray();
        var offer = WorkspaceUi.Card(page);
        var manual = new CheckButton { Text = Loc.Tr("insurance.auto_claim"), ButtonPressed = !_insurance.ManualClaims };
        offer.AddChild(manual);
        manual.Toggled += enabled => { if (!ModDecisionReadOnly) { _insurance.ManualClaims = !enabled; _insuranceRevision++; } };
        if (_insurance.BlacklistedUntilMonth > GameMonth)
            offer.AddChild(WorkspaceUi.Text(Loc.TrF("insurance.blacklist_until", InsuranceName("blacklist"), FormatStudioDate(_insurance.BlacklistedUntilMonth, 0)), 14, Theme.Warning));
        var sitePicker = new OptionButton();
        foreach (var site in sites) sitePicker.AddItem(InsuranceSiteName(site));
        sitePicker.Select(Array.FindIndex(sites,s => s.Id == "studio"));
        InsurancePicker(offer, Loc.Tr("insurance.offer.site"), sitePicker);
        if (sites.Length == 0) offer.AddChild(WorkspaceUi.Text(Loc.Tr("insurance.offer.no_sites")));
        var carrierPicker = new OptionButton();
        foreach (var carrier in carriers) carrierPicker.AddItem(InsuranceCarrierName(carrier.InsurerId));
        carrierPicker.Select(0);
        InsurancePicker(offer, Loc.Tr("insurance.insurer_field"), carrierPicker);
        var type = new OptionButton();
        foreach (var p in carriers[0].Products) type.AddItem(InsuranceTitle(p));
        type.Select(0);
        InsurancePicker(offer, Loc.Tr("insurance.offer.product"), type);
        var limit = InsuranceAmountField(offer, "insurance.offer.limit", 0);
        var deductible = InsuranceAmountField(offer, "insurance.offer.deductible", 0);
        var autoRenew = new CheckButton { Text = Loc.Tr("insurance.auto_renew"), ButtonPressed = false };
        offer.AddChild(autoRenew);
        var disclosure = WorkspaceUi.Text(""); offer.AddChild(disclosure);
        var terms = WorkspaceUi.Text(""); offer.AddChild(terms);
        var price = WorkspaceUi.Text("", 16); offer.AddChild(price);
        var message = WorkspaceUi.Text(""); offer.AddChild(message);
        InsuranceQuote shown = null;
        Button bind = null;
        bind = WorkspaceUi.ActionButton(Loc.Tr("insurance.offer.bind"), () => {
            var result = BindInsurance(shown, carriers[carrierPicker.Selected].InsurerId, autoRenew.ButtonPressed);
            if (result == "bound") { refresh(); return; }
            message.Text = InsuranceName(result);
            UpdateQuote();
        }, primary: true);
        offer.AddChild(bind);
        void UpdateQuote()
        {
            bind.Disabled = true;
            shown = null;
            if (sitePicker.Selected < 0 || type.Selected < 0) return;
            var rules = carriers[carrierPicker.Selected];
            var p = rules.Products[type.Selected];
            var site = sites[sitePicker.Selected];
            disclosure.Text = InsuranceSiteProtectionText(site);
            terms.Text = string.Join("\n", InsuranceCoverage(p),
                Loc.TrF("insurance.terms.shares", p.UnprotectedFireShare, p.UnprotectedTheftShare),
                Loc.Tr("insurance.terms.current_exclusions"),
                Loc.TrF("insurance.terms.penalties", rules.BlacklistMonths, rules.ReputationPenalty));
            if (!ReadInsuranceAmount(limit, out var amount) || !ReadInsuranceAmount(deductible, out var excess) || !ValidInsuranceAmounts(amount, excess))
            {
                price.Text = Loc.Tr("insurance.amount_invalid");
                return;
            }
            shown = CurrentInsuranceQuote(p, site, amount, excess, _calendar.MonthOf(BusinessDay), BusinessDay, rules)
                with { AutomaticDeclaration = true };
            price.Text = string.Join("\n", Loc.TrF("insurance.quote.price", rules.TermMonths, shown.Premium),
                Loc.TrF("insurance.quote.rate", p.AnnualRate, shown.Risk, shown.Experience, shown.DeductibleFactor),
                Loc.TrF("insurance.quote.experience", shown.LossCount, shown.CleanMonths));
            bind.Disabled = ModDecisionReadOnly;
        }
        void ResetChoices()
        {
            if (type.Selected < 0) return;
            var p = carriers[carrierPicker.Selected].Products[type.Selected];
            limit.Text = p.Limits.First().ToString(System.Globalization.CultureInfo.InvariantCulture);
            deductible.Text = p.Deductibles.First().ToString(System.Globalization.CultureInfo.InvariantCulture);
            UpdateQuote();
        }
        ResetChoices();
        sitePicker.ItemSelected += _ => UpdateQuote();
        carrierPicker.ItemSelected += _ => UpdateQuote();
        type.ItemSelected += _ => ResetChoices();
        limit.TextChanged += _ => UpdateQuote();
        deductible.TextChanged += _ => UpdateQuote();
        foreach (var policy in _insurance.Policies.Values.Reverse())
        {
            var q = policy.At(BusinessDay);
            var card = WorkspaceUi.Card(page);
            bool active = policy.Effective(GameMonth, BusinessDay);
            string status = policy.Cancelled ? Loc.Tr("insurance.policy.cancelled") : policy.VoidReason != null ? InsuranceName(policy.VoidReason) :
                Loc.Tr(active ? "insurance.policy.in_force" : "insurance.policy.expired");
            card.AddChild(WorkspaceUi.Text(Loc.TrF("insurance.policy.card", policy.Id, InsuranceTitle(q.Product), InsuranceSiteName(q.Site), status), 16));
            card.AddChild(WorkspaceUi.Text(string.Join("\n",
                Loc.TrF("insurance.policy.dates", InsuranceDay(policy.Signed.Day), InsuranceDay(policy.EndDay)),
                Loc.TrF("insurance.policy.amounts", q.Premium, q.Deductible, Math.Max(0,q.Limit - _insurance.Committed(policy.Id))),
                InsuranceCoverage(q.Product),
                Loc.TrF("insurance.policy.terms", policy.Terms.Revision, InsuranceCarrierName(policy.Insurer)),
                Loc.TrF("insurance.policy.declaration", Flag(q.Declared.Fire), Flag(q.Declared.Security), Flag(q.Declared.Notice)),
                Loc.TrF("insurance.policy.shares", q.Product.UnprotectedFireShare, q.Product.UnprotectedTheftShare))));
            if (active) AddInsuranceEndorsement(card, policy, q, refresh);
            else if (policy.VoidDay == null && sites.Any(s => s.Id == q.Site.Id))
                card.AddChild(WorkspaceUi.ActionButton(Loc.Tr("insurance.policy.renew"), () => {
                    var current = q;
                    if (Array.FindIndex(carriers,r => r.InsurerId == policy.Insurer) is int i && i >= 0) carrierPicker.Select(i);
                    sitePicker.Select(Array.FindIndex(sites,s => s.Id == current.Site.Id));
                    type.Select(Array.FindIndex(carriers[carrierPicker.Selected].Products,p => p.Id == current.Product.Id));
                    limit.Text = current.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    deductible.Text = current.Deductible.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    autoRenew.SetPressedNoSignal(policy.AutoRenew);
                    UpdateQuote(); bind.GrabFocus();
                }));
        }
        var supplements = _insurance.Incidents.Values.Where(i => i.ParentId != null).ToLookup(i => i.ParentId);
        foreach (var incident in _insurance.Incidents.Values.Reverse().Where(i => i.ParentId == null))
            AddInsuranceIncidentCard(page, incident, supplements[incident.Facts.Id].ToArray(), refresh);
    }

    private void AddInsuranceEndorsement(VBoxContainer card, InsurancePolicy policy, InsuranceQuote original, Action refresh)
    {
        var renew = new CheckButton { Text = Loc.Tr("insurance.auto_renew"), ButtonPressed = policy.AutoRenew };
        card.AddChild(renew);
        renew.Toggled += enabled => { if (!ModDecisionReadOnly) { policy.AutoRenew = enabled; _insuranceRevision++; } };
        var form = WorkspaceUi.Stack(6);
        form.Hide();
        card.AddChild(WorkspaceUi.ActionButton(Loc.Tr("insurance.endorse"), () => form.Visible = !form.Visible));
        card.AddChild(form);
        var limit = InsuranceAmountField(form, "insurance.offer.limit", original.Limit);
        var deductible = InsuranceAmountField(form, "insurance.offer.deductible", original.Deductible);
        InsuranceQuote shown = null;
        var price = WorkspaceUi.Text(""); form.AddChild(price);
        var apply = WorkspaceUi.ActionButton(Loc.Tr("insurance.endorse"), () => {
            string result = EndorseInsurance(policy, shown, false);
            if (result == "bound") refresh(); else price.Text = InsuranceName(result);
        });
        form.AddChild(apply);
        void Price()
        {
            shown = ReadInsuranceAmount(limit, out var amount) && ReadInsuranceAmount(deductible, out var excess)
                ? EndorsementQuote(policy, amount, excess) : null;
            apply.Disabled = shown == null || shown.Limit == original.Limit && shown.Deductible == original.Deductible;
            price.Text = shown == null ? Loc.Tr("insurance.amount_invalid") : Loc.TrF("insurance.premium_adjustment",
                ProratedInsurancePremium(policy, shown.Premium - original.Premium));
        }
        limit.TextChanged += _ => Price(); deductible.TextChanged += _ => Price(); Price();
        var cancel = WorkspaceUi.ActionButton(Loc.Tr("insurance.cancel_policy"), () => {
            decimal refund = ProratedInsurancePremium(policy, -policy.At(BusinessDay).Premium);
            var dialog = new ConfirmationDialog { OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel"), Title = Loc.Tr("insurance.cancel_policy"), DialogText = Loc.TrF("insurance.premium_adjustment", refund) };
            dialog.Confirmed += () => {
                string result = EndorseInsurance(policy, null, true);
                if (result == "bound") refresh(); else price.Text = InsuranceName(result);
                dialog.QueueFree();
            };
            dialog.Canceled += dialog.QueueFree;
            AddChild(dialog); dialog.PopupCentered();
        });
        card.AddChild(cancel);
    }

    private static string Flag(bool set) => set ? Loc.Tr("insurance.policy.present") : Loc.Tr("insurance.policy.absent");

    private string InsuranceDay(int day) => _calendar.DateOf(day) is { } date
        ? Loc.TrF("date.studio_ymd", date.Year, date.Month, date.Day) : Loc.TrF("cashbook.day_fmt", day);

    private static string InsuranceRoomLabel(string roomId) => roomId?.Split('/') is ["room", var number] &&
        int.TryParse(number, out int id) ? $"{Loc.Tr("campus_build.field.room")} #{id}" : null;

    private static string InsuranceLossLabel(InsuranceLossLine line)
    {
        if (IsMitigationLine(line)) return Loc.Tr("insurance.loss.mitigation");
        if (line.Id.StartsWith("computer/", StringComparison.Ordinal) && line.Id.Contains("/repair/day/", StringComparison.Ordinal))
            return Loc.Tr("computer.repair");
        return InsuranceName(line.Kind);
    }

    private static string InsuranceLossObject(InsuranceLossLine line)
    {
        var parts = line.ObjectId.Split('/');
        if (line.Kind == "computer" && parts.Length >= 2 && parts[^2] == "computer" && long.TryParse(parts[^1], out long id))
            return $"{InsuranceName("computer")} #{id}";
        if (parts is ["employee", var employee] && int.TryParse(employee, out int employeeId))
            return $"{InsuranceName("employee_injury")} #{employeeId}";
        return null;
    }

    private void AddInsuranceIncidentCard(Container page, InsuranceIncident root, InsuranceIncident[] supplements, Action refresh)
    {
        var facts = root.Facts;
        var card = WorkspaceUi.Card(page);
        string title = InsuranceIncidentLabel(facts);
        if (InsuranceRoomLabel(facts.RoomId) is { } room) title = Loc.TrF("insurance.memo.detail", title, room);
        card.AddChild(WorkspaceUi.Text(title, 16));
        if (root.Policies.Length == 0) card.AddChild(WorkspaceUi.Text(Loc.Tr("insurance.claim.no_policy")));
        var mitigation = root.Facts.Lines.Concat(supplements.SelectMany(i => i.Facts.Lines)).Where(IsMitigationLine).ToArray();
        if (mitigation.Length > 0)
            card.AddChild(WorkspaceUi.Text(Loc.TrF("insurance.memo.detail", Loc.Tr("insurance.loss.mitigation"), $"¥{mitigation.Sum(l => l.Amount):N2}")));
        AddInsuranceIncidentDetails(card, root, refresh, includeMitigation: false);
        if (supplements.Length == 0 && mitigation.Length == 0) return;
        var details = WorkspaceUi.Stack(5);
        details.Hide();
        card.AddChild(WorkspaceUi.ActionButton(Loc.Tr("newgame.ui.details"), () => details.Visible = !details.Visible));
        card.AddChild(details);
        if (root.Facts.Lines.Any(IsMitigationLine)) AddInsuranceIncidentLosses(details, root, includeMitigation: true, mitigationOnly: true);
        foreach (var supplement in supplements.Reverse())
        {
            details.AddChild(WorkspaceUi.Text(InsuranceDay(supplement.RecordedDay ?? supplement.Facts.Day), 15));
            AddInsuranceIncidentDetails(details, supplement, refresh, includeMitigation: true);
        }
    }

    private static void AddInsuranceIncidentLosses(Container card, InsuranceIncident incident, bool includeMitigation, bool mitigationOnly = false)
    {
        foreach (var line in incident.Facts.Lines)
        {
            bool mitigation = IsMitigationLine(line);
            if (mitigation ? !includeMitigation : mitigationOnly) continue;
            string label = InsuranceLossLabel(line);
            if (InsuranceLossObject(line) is { } asset && asset != label) label = Loc.TrF("insurance.memo.detail", label, asset);
            card.AddChild(WorkspaceUi.Text(Loc.TrF("insurance.memo.detail", label, $"¥{line.Amount:N2}")));
        }
    }

    private void AddInsuranceIncidentDetails(Container card, InsuranceIncident incident, Action refresh, bool includeMitigation)
    {
        var facts = incident.Facts;
        AddInsuranceIncidentLosses(card, incident, includeMitigation);
        foreach (string id in incident.Policies)
        {
            var policy = _insurance.Policies[id];
            var claim = _insurance.Claims.FirstOrDefault(c => c.PolicyId == id && c.IncidentId == facts.Id);
            if (claim == null && IsMitigationOnly(incident)) continue;
            card.AddChild(WorkspaceUi.Text(Loc.TrF("insurance.claim.policy", id, InsuranceTitle(policy.Signed.Product))));
            if (claim == null)
            {
                var inflate = new CheckBox { Text = Loc.Tr("insurance.claim.fabricate") };
                card.AddChild(inflate);
                card.AddChild(WorkspaceUi.ActionButton(Loc.Tr("insurance.claim.file"), () => {
                    FileInsuranceClaim(facts.Id, id, inflate.ButtonPressed); refresh();
                }));
                continue;
            }
            string summary = Loc.TrF("insurance.claim.summary", claim.DeclaredLoss, claim.Award, claim.Paid);
            card.AddChild(WorkspaceUi.Text(Loc.TrF("insurance.claim.card", InsuranceName(claim.Status), summary,
                string.Join(" / ", claim.Reasons.Select(InsuranceName)))));
            foreach (var a in claim.Lines)
            {
                string assessment = Loc.TrF("insurance.claim.assessment", a.Enlarged, a.Eligible, a.OtherInsurance,
                    a.Deductible, a.LimitReduction, a.Award);
                var line = facts.Lines.FirstOrDefault(l => l.Id == a.LineId);
                card.AddChild(WorkspaceUi.Text(line == null ? assessment : Loc.TrF("insurance.claim.assessment_line", InsuranceLossLabel(line), assessment)));
            }
        }
    }
}
