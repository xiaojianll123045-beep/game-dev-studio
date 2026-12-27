using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private sealed partial class CompareView
    {
        private GameProject Project(bool translating)
        {
            var projects = gm.CommissionProjects().Where(x => !translating || !x.IsReleased)
                .OrderByDescending(x => x.Phase == DevPhase.Developing).ToArray();
            if (projects.Length == 0) { Line(host, C("empty")); return null; }
            var selected = projects.FirstOrDefault(x => x.ExistingDesktopId == state.Project) ?? projects.First();
            Pick(Row(host), "Project", projects, x => x.Name, selected, x => state.Project = x.ExistingDesktopId);
            Line(host, selected.Name);
            return selected;
        }

        private static string LanguageLabel(string id)
        {
            int index = Array.IndexOf(Loc.LangNames, id);
            return index >= 0 ? Loc.LangLabels[index] : id;
        }

        private void Translation()
        {
            var row = Row(host);
            var regions = RegionalMarket.Regions.ToArray();
            var region = regions.Contains(state.Region) ? state.Region : gm.HomeRegion;
            if (!regions.Contains(region)) region = regions.First();
            Pick(row, "Region", regions, CampusRegionName, region, x => state.Region = x);
            var languages = gm.GameLocalizationLanguages(region).ToArray();
            if (languages.Length == 0) { Line(host, C("empty")); return; }
            string language = languages.Contains(state.Language) ? state.Language : languages.First();
            Pick(row, "Language", languages, LanguageLabel, language, x => state.Language = x);
            Toggle(row, "Recruit", C("recruit"), state.Recruit, x => state.Recruit = x);
            if (state.Recruit) { Applicants(null, language); return; }
            var game = Project(true);
            if (game == null) return;
            foreach (var order in game.Commissions.Where(x => x.Localization != null && !x.Delivered && !x.F17Failed)) {
                var work = order.Localization;
                Line(host, LanguageLabel(work.Scope.Language) + " · " + C("hours", work.CompletedHours, work.StaffHours) +
                    " · " + gm.CommissionDate(order.Scheduled));
            }
            var switches = Row(host);
            Toggle(switches, "Voice", Loc.Tr("comp.voice_acting"), state.Voice, x => state.Voice = x);
            Toggle(switches, "Qa", C("qa"), state.Qa, x => state.Qa = x);
            Toggle(switches, "Overflow", C("overflow"), state.Overflow, x => state.Overflow = x);
            int index = 0;
            void Show(string title, TranslationOwner owner)
            {
                var scope = new GameLocalizationScope(region, language, state.Voice, state.Qa) {
                    Owner = owner, OutsourceOverflow = state.Overflow && owner?.TeamId != null };
                var q = gm.PreviewGameLocalization(game, scope);
                var card = WorkspaceUi.Card(host);
                WorkspaceUi.Heading(card, title, gm.U01CommissionTerms(q.Fee, q.Due, q.Scheduled));
                Line(card, Loc.TrF("r2.u01.volume", q.Words, q.VoiceWords, q.QaHours));
                Line(card, C("staff", q.EligibleStaff, q.StaffHours, q.OutsourcedWords) + " · " + C("internalCost", Money(q.StaffCost)));
                Line(card, C("lift", q.RegionalLift.ToString("P2"), q.EstimatedUnits,
                    q.BreakEvenUnits < 0 ? "—" : q.BreakEvenUnits.ToString("N0"), Money(q.EstimatedNet)));
                Commit(card, "Translate" + index++, C("translation"), q.DisabledReason, () => gm.OrderGameLocalization(game, q));
            }
            foreach (var team in gm._teamMgr.Teams.Where(t => t.Members.Any(e => gm.ServiceLanguages(e).Contains(language))))
                Show(Loc.Tr("eco.cost.plan.internal") + " · " + team.Name, new(TeamId: team.DesktopId));
            Show(Loc.Tr("eco.cost.plan.outsource"), null);
            foreach (var vendor in Vendors()) Show(vendor, new(Vendor: vendor));
        }

        private string[] Vendors()
        {
            const int size = 6;
            var providers = gm.CommissionMarketProviders();
            int pages = (providers.Count + size - 1) / size;
            int page = Math.Clamp(state.VendorPage, 0, Math.Max(0, pages - 1));
            if (pages > 1) Pick(Row(host), "Vendors", Enumerable.Range(0, pages).ToArray(),
                x => $"{x + 1} / {pages}", page, x => state.VendorPage = x);
            return providers.Skip(page * size).Take(size).ToArray();
        }

        private void Purchase()
        {
            var game = Project(false);
            if (game == null) return;
            var services = Enum.GetValues<CommissionService>().Where(s => s != CommissionService.Localization).ToArray();
            Pick(Row(host), "Service", services, s => Loc.Tr(CommissionKey(s)), state.Service, x => state.Service = x);
            foreach (var order in game.Commissions.Where(x => x.Service == state.Service && !x.Delivered && !x.F17Failed))
                Line(host, order.F17Vendor + " · " + gm.U01CommissionTerms(order.Fee, order.Due, order.Scheduled));
            int index = 0;
            var vendors = Vendors();
            foreach (var vendor in vendors.DefaultIfEmpty(null)) {
                var quote = gm.PreviewCommissionMarket(game, state.Service, vendor);
                var card = WorkspaceUi.Card(host);
                WorkspaceUi.Heading(card, quote.Provider ?? Loc.Tr("eco.cost.plan.outsource"),
                    gm.U01CommissionTerms(quote.Total, quote.Due, quote.Scheduled));
                Line(card, C("fees", Money(quote.ServiceFee), Money(quote.ProductionCost), Money(quote.Total)));
                if (quote.Provider != null) {
                    var perf = gm.EcoVendorPerformance(quote.Provider);
                    Line(card, C("vendor", perf.Active, perf.Delivered, Money(perf.Revenue)));
                }
                Commit(card, "Procure" + index++, C("purchase"), quote.DisabledReason, () => gm.OrderCommissionMarket(game, quote));
            }
        }

        private void Orders()
        {
            var teams = gm._teamMgr.Teams.ToArray();
            var team = teams.FirstOrDefault(x => x.DesktopId == state.TeamId) ?? teams.FirstOrDefault();
            if (team != null) Pick(Row(host), "Team", teams, x => x.Name, team, x => state.TeamId = x.DesktopId);
            int index = 0;
            if (!gm.OutsourceTaskPool.Any()) Line(host, C("empty"));
            foreach (var task in gm.OutsourceTaskPool.OrderByDescending(x => x.Accepted)) {
                var card = WorkspaceUi.Card(host);
                WorkspaceUi.Heading(card, ContractOfferTitle(task), task.F17Client);
                if (task.Accepted) {
                    Line(card, task.AssignedTeam?.Name);
                    double ratio = Math.Clamp(task.F17WorkDone / Math.Max(1d, task.Duration), 0, 1);
                    card.AddChild(WorkspaceUi.Progress(ratio));
                    Line(card, C("contract", Money(task.Reward), task.EstimatedDuration, task.MaximumDuration));
                    Line(card, C("progress", ratio.ToString("P0"), task.MonthsSpent, Money(task.F17ClientEscrow)));
                    continue;
                }
                if (team == null) { Line(card, Loc.Tr("fix.f17.unavailable")); continue; }
                var q = gm.PreviewOutsourceDelivery(team, task);
                int eta = q.DisabledReason == null ? gm.DeliveryEstimate(team, task) : q.Duration;
                int limit = gm.DeliveryLimit(task);
                Line(card, C("contract", Money(q.Payment), eta, limit));
                Commit(card, "Accept" + index++, C("accept"), q.DisabledReason,
                    () => gm.DeliveryEstimate(team, task) == eta && gm.DeliveryLimit(task) == limit && gm.SignOutsourceDelivery(team, task, q));
            }
        }
    }
}
