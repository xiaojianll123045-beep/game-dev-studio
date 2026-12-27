using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Godot;
using ResearchPortfolio;

public partial class GameManager
{
    private static string EditPercentage(Ratio fraction)
    {
        Ratio percent = fraction * 100;
        return percent.Denominator.IsOne ? percent.Numerator.ToString(CultureInfo.InvariantCulture) : percent.ToString();
    }
    private static Ratio ReadPortfolioPercent(string input)
    {
        string[] parts = input.Trim().Replace(CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator,".").Split('/');
        if (parts.Length is < 1 or > 2) return null;
        var value = ParseResearchDecimal(parts[0]);
        var denominator = parts.Length == 2 ? ParseResearchDecimal(parts[1]) : Ratio.One;
        return value == null || denominator == null || denominator.Numerator.IsZero ? null : value / denominator / 100;
    }
    private static string ResearchFundingNotice(ResearchClose close)
    {
        var quote = close.Quote;
        if (close.PortfolioPaid >= quote.Target && !close.NoPreviousProfit && !quote.MissingPreviousProfit) return null;
        var reasons = new List<string>();
        if (close.CashShortfall || close.PortfolioPaid < quote.Payable) reasons.Add(Loc.Tr("research_portfolio.insufficient_cash"));
        if (close.UnstaffedShares) reasons.Add(Loc.Tr("research_portfolio.no_active_lead"));
        if (close.NoPreviousProfit) reasons.Add(Loc.Tr("research_portfolio.no_positive_profit"));
        if (quote.MissingPreviousProfit) reasons.Add(Loc.Tr("research_portfolio.missing_previous_profit"));
        if (reasons.Count == 0) reasons.Add(Loc.Tr("research_portfolio.insufficient_cash"));
        return Loc.TrF("research_portfolio.funding_shortfall", string.Join(" · ", reasons), close.PortfolioPaid,
            quote.Target, quote.Target - close.PortfolioPaid);
    }

    private void BuildResearchPortfolioDesk(Container parent)
    {
        var section = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(section,Loc.Tr("research_portfolio.heading"),
            Loc.Tr("research_portfolio.allocation_help"));
        int month = GameMonth;
        var tech = IndustryTech;
        var book = ReadCurrentPortfolio();
        var plan = book.Policy;
        section.Name = "ResearchPortfolio";
        RegisterLesson(section, "research_portfolio", "tut.window.research_portfolio");
        var budget = WorkspaceUi.Actions();
        section.AddChild(budget);
        var mode = new OptionButton { Name="ResearchBudgetMode", AccessibilityName=Loc.Tr("research_portfolio.budget_mode") };
        mode.AddItem(Loc.Tr("research_portfolio.budget_fixed"));
        mode.AddItem(Loc.Tr("research_portfolio.budget_profit"));
        mode.Select(plan.Mode==BudgetMode.Fixed?0:1);
        budget.AddChild(mode);
        var amount = Edit(budget,"ResearchBudgetValue",plan.Mode==BudgetMode.Fixed?plan.FixedBudget.ToString(CultureInfo.InvariantCulture):EditPercentage(plan.ProfitShare));
        void DescribeMode() => amount.AccessibilityName=amount.PlaceholderText=mode.Selected==0
            ? Loc.Tr("research_portfolio.monthly_amount") : Loc.Tr("research_portfolio.profit_share");
        DescribeMode();
        mode.ItemSelected += _=>{ amount.Text="0"; DescribeMode(); };
        var summary = WorkspaceUi.HintText("", Loc.Tr("tut.window.research_portfolio.body")); section.AddChild(summary);
        var feedback = WorkspaceUi.Text("",13,WorkspaceUi.Warn); section.AddChild(feedback);
        var applied = WorkspaceUi.Actions(); section.AddChild(applied);
        var domainInputs = new Dictionary<string,LineEdit>(StringComparer.Ordinal);
        var leads = ResearchLeadChoices().ToDictionary(row=>row.Id,row=>row.Title);
        var leadInputs = new Dictionary<(LeadId,string),(CheckBox Selected,LineEdit Time)>();
        var projectionLabels = new Dictionary<string,Label>(StringComparer.Ordinal);
        var rival = ResearchPublicSignals();
        var openLeads = new Dictionary<string,Action>();
        var comparison = WorkspaceUi.Stack(4); section.AddChild(comparison);
        var table = WorkspaceUi.Stack(5); section.AddChild(table);
        foreach (var share in plan.Domains) {
            string domain = share.DomainId;
            var row = WorkspaceUi.Actions(); table.AddChild(row);
            string title = TopologyText("domain."+domain);
            var heading = WorkspaceUi.HintText(title, Loc.Tr("research_portfolio.allocation_help")); heading.Name = "ResearchDomain_" + domain; heading.CustomMinimumSize = new(145,0); row.AddChild(heading);
            var weight = Edit(row,"ResearchShare_"+domain,EditPercentage(share.Share));
            weight.AccessibilityName = Loc.TrF("research_portfolio.domain_share",title);
            domainInputs.Add(domain,weight);
            var picker = WorkspaceUi.Stack(); table.AddChild(picker); picker.Hide();
            picker.AddChild(WorkspaceUi.HintText(Loc.Tr("research_portfolio.leads"), Loc.Tr("tut.tooltip.research_time"), 13, WorkspaceUi.Muted));
            var pickerButton = WorkspaceUi.ActionButton(Loc.Tr("research_portfolio.leads"),()=>picker.Visible=!picker.Visible);
            pickerButton.Name = "ResearchLeads_" + domain;
            pickerButton.AccessibilityName = Loc.TrF("research_portfolio.choose_leads",title);
            row.AddChild(pickerButton);
            openLeads[domain] = () => {
                picker.Show(); pickerButton.GrabFocus();
                for (Node node = section; node != null; node = node.GetParent())
                    if (node is ScrollContainer scroller) scroller.EnsureControlVisible(pickerButton);
            };
            var estimate = WorkspaceUi.Text(""); estimate.Name = "ResearchForecast_" + domain; estimate.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill; row.AddChild(estimate);
            projectionLabels.Add(domain,estimate);
            var options = ResearchTargetCandidates(domain).DistinctBy(candidate => candidate.Id).ToArray();
            var choice = book.Targets?.GetValueOrDefault(domain);
            if (options.Length > 0 || choice != null)
            {
                var targetControls = WorkspaceUi.Stack(); table.AddChild(targetControls); targetControls.Hide();
                row.AddChild(WorkspaceUi.ActionButton(Loc.Tr("research_portfolio.priority_target"), () => targetControls.Visible = !targetControls.Visible));
                void SyncTargets()
                {
                    foreach (var node in targetControls.GetChildren()) { targetControls.RemoveChild(node); node.QueueFree(); }
                    var eligible = options.Where(o => choice?.Excluded.Contains(o.Id) != true).ToArray();
                    var priority = OpenSourcePicker(targetControls, Loc.Tr("research_portfolio.priority_target"));
                    priority.Name = "ResearchPriority_" + domain;
                    priority.AddItem(Loc.Tr("research_portfolio.automatic_target"));
                    foreach (var option in eligible) priority.AddItem(option.Name);
                    priority.Select(Array.FindIndex(eligible, option => option.Id == choice?.Priority) + 1);
                    void Update(string target, ImmutableSortedSet<string> excluded)
                    {
                        SetResearchTargets(domain, target, excluded, month, tech);
                        book = ReadCurrentPortfolio();
                        choice = book.Targets?.GetValueOrDefault(domain);
                        SyncTargets();
                        InvalidateDraft();
                        Render();
                    }
                    priority.ItemSelected += index => Update(index == 0 ? null : eligible[index - 1].Id,
                        choice?.Excluded ?? ImmutableSortedSet.Create<string>(StringComparer.Ordinal));
                    foreach (var option in options.Concat((choice?.Excluded ?? []).Where(id => !options.Any(o => o.Id == id))
                        .Select(id => (id, TechnologyMarketTitle(id)))))
                    {
                        var toggle = new CheckBox { Text = Loc.TrF("research_portfolio.exclude_target", option.Item2),
                            ButtonPressed = choice?.Excluded.Contains(option.Item1) == true };
                        targetControls.AddChild(toggle);
                        toggle.Toggled += value =>
                        {
                            var excluded = choice?.Excluded ?? ImmutableSortedSet.Create<string>(StringComparer.Ordinal);
                            Update(value && choice?.Priority == option.Item1 ? null : choice?.Priority,
                                value ? excluded.Add(option.Item1) : excluded.Remove(option.Item1));
                        };
                    }
                }
                SyncTargets();
            }
            var assigned = plan.Assignments.Where(a=>a.DomainId==domain).ToDictionary(a=>a.Lead);
            var choices = leads.Keys.Concat(assigned.Keys).Distinct().ToArray();
            if (choices.Length==0) picker.AddChild(WorkspaceUi.Text(Loc.Tr("research_portfolio.no_lead_choices")));
            foreach (var id in choices) {
                var holder = WorkspaceUi.Actions(); picker.AddChild(holder);
                assigned.TryGetValue(id,out var entry);
                var chosen = new CheckBox { Text = leads.GetValueOrDefault(id,Loc.Tr("research_portfolio.unavailable_lead")), ButtonPressed=entry!=null };
                chosen.Name = ("ResearchLead_" + domain + "_" + id.Kind + "_" + id.Id).ValidateNodeName();
                holder.AddChild(chosen);
                var time = Edit(holder,"ResearchLeadTime",entry==null?"100":EditPercentage(entry.TimeShare));
                time.Editable=entry!=null;
                time.TooltipText = Loc.Tr("tut.tooltip.research_time");
                time.AccessibilityName=Loc.TrF("research_portfolio.lead_time_share",chosen.Text);
                chosen.Toggled += on=>time.Editable=on;
                leadInputs.Add((id,domain),(chosen,time));
            }
        }
        void Render()
        {
            var (_, preview, organization) = ProjectResearchPortfolio(null);
            if (preview == null) return;
            summary.Text = Loc.TrF("research_portfolio.next_close",preview.Quote.Target,preview.PortfolioPaid);
            if (preview.Quote.MissingPreviousProfit) summary.Text += "\n" + Loc.Tr("research_portfolio.missing_previous_profit");
            if (book.Closed.LastOrDefault() is {} last) summary.Text += "\n" +
                (ResearchFundingNotice(last) ?? Loc.TrF("research_portfolio.last_close_paid",last.PortfolioPaid));
            foreach (var d in preview.Domains) {
                var specialist = organization.FirstOrDefault(r => r.DomainId == d.DomainId)?.Specialist;
                string projection = d.HasActiveLead ? DescribeResearchForecast(d, specialist) : Loc.Tr("research_portfolio.no_active_lead");
                string other = rival.GetValueOrDefault(d.DomainId,Loc.Tr("research_portfolio.no_public_estimate"));
                projectionLabels[d.DomainId].SetMeta("effective_investment", ResearchNumber(d.EffectiveInvestment));
                var closed = book.Closed.LastOrDefault(c => c.CloseMonth == GameMonth)?.Domains.FirstOrDefault(row => row.DomainId == d.DomainId);
                projectionLabels[d.DomainId].SetMeta("closed_effective_investment", closed == null ? 0d : ResearchNumber(closed.EffectiveInvestment));
                projectionLabels[d.DomainId].Text = Loc.TrF("research_portfolio.domain_forecast",
                    d.PortfolioPaid,ResearchNumber(d.GrantPaid),ResearchNumber(d.EffectiveInvestment),projection,other);
            }
        }
        void InvalidateDraft() { WorkspaceUi.Clear(comparison); feedback.Text = ""; }
        mode.ItemSelected += _ => InvalidateDraft();
        amount.TextChanged += _ => InvalidateDraft();
        foreach (var field in domainInputs.Values) field.TextChanged += _ => InvalidateDraft();
        foreach (var pair in leadInputs.Values) {
            pair.Selected.Toggled += _ => InvalidateDraft();
            pair.Time.TextChanged += _ => InvalidateDraft();
        }
        void Evaluate(bool commit)
        {
            InvalidateDraft();
            if (!section.IsInsideTree() || GameMonth!=month || !ReferenceEquals(IndustryTech,tech)) {
                feedback.Text=Loc.Tr("research_portfolio.period_or_save_changed"); return;
            }
            var shares = ImmutableArray.CreateBuilder<DomainShare>();
            var assignments = ImmutableArray.CreateBuilder<LeadAssignment>();
            foreach (var pair in domainInputs) shares.Add(new(pair.Key,ReadPortfolioPercent(pair.Value.Text)));
            foreach (var pair in leadInputs.Where(p=>p.Value.Selected.ButtonPressed))
                assignments.Add(new(pair.Key.Item1,pair.Key.Item2,ReadPortfolioPercent(pair.Value.Time.Text)));
            long fixedBudget=0;
            Ratio profit=Ratio.Zero;
            bool good = mode.Selected==0 ? long.TryParse(amount.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out fixedBudget)
                : (profit=ReadPortfolioPercent(amount.Text))!=null;
            var draft = plan with { Mode=mode.Selected==0?BudgetMode.Fixed:BudgetMode.ProfitShare,FixedBudget=fixedBudget,
                ProfitShare=profit,Domains=shares.ToImmutable(),Assignments=assignments.ToImmutable() };
            if (!good || !TryCheckResearchPlan(draft, month, out var unstaffed)) {
                feedback.Text=Loc.Tr("research_portfolio.invalid_plan"); return;
            }
            if (!commit) {
                var (_, projected, organization) = ProjectResearchPortfolio(draft);
                if (projected == null) { feedback.Text = Loc.Tr("research_portfolio.invalid_plan"); return; }
                WorkspaceUi.Heading(comparison, Loc.Tr("industry_model.tech.preview"),
                    Loc.TrF("research_portfolio.next_close", projected.Quote.Target, projected.PortfolioPaid));
                if (ReadCurrentPortfolio().Labor != null) comparison.AddChild(WorkspaceUi.Text(Loc.Tr("industry_model.tech.locked")));
                if (ResearchFundingNotice(projected) is {} notice) comparison.AddChild(WorkspaceUi.Text(notice, color: WorkspaceUi.Warn));
                DrawOrganizationPreview(comparison, organization, domain => {
                    if (openLeads.TryGetValue(domain, out var show)) show();
                });
                return;
            }
            void Commit()
            {
                if (!section.IsInsideTree()) return;
                if (!ReferenceEquals(IndustryTech, tech) || !TrySetResearchPortfolio(draft, month)) {
                    feedback.Text = Loc.Tr("research_portfolio.period_or_save_changed"); return;
                }
                book = ReadCurrentPortfolio();
                Render();
                feedback.Text = book.Labor == null ? Loc.Tr("research_portfolio.plan_saved") :
                    Loc.Tr("research_portfolio.budget_saved_locked_staffing");
            }
            // Partial staffing still invests the available budget, so only confirm a wholly unfunded assignment.
            if (unstaffed.Length == 0) Commit();
            else
            {
                var dialog = new ConfirmationDialog { Name = "ResearchUnstaffedPlanConfirm", Title = Loc.Tr("research_portfolio.no_active_lead"),
                    DialogText = UnstaffedNotice(unstaffed), OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel") };
                section.AddChild(dialog);
                dialog.Confirmed += () => { Commit(); dialog.QueueFree(); };
                dialog.Canceled += dialog.QueueFree;
                dialog.PopupCentered();
            }
        }
        var previewButton = WorkspaceUi.ActionButton(Loc.Tr("industry_model.tech.preview"), () => Evaluate(false));
        previewButton.Name = "PreviewResearchPlan"; applied.AddChild(previewButton);
        var save = WorkspaceUi.ActionButton(Loc.Tr("research_portfolio.save_plan"), () => Evaluate(true));
        save.Name = "ApplyResearchPlan"; applied.AddChild(save);
        Render();
        ShowLoadedResearchPlanNotice();
        static LineEdit Edit(Container row,string name,string value)
        {
            var edit=new LineEdit { Name=name,Text=value,CustomMinimumSize=new(82,0),SelectAllOnFocus=true };
            row.AddChild(edit);
            return edit;
        }
    }

    private static string UnstaffedNotice(string[] domains) => Loc.TrF("research_portfolio.unstaffed_plan",
        string.Join(" · ", domains.Select(domain => TopologyText("domain." + domain))));

    private void ShowLoadedResearchPlanNotice()
    {
        if (_teamMgr == null || _empMgr == null || Industry.Portfolio is not { UnstaffedPlanNoticeShown: false } book) return;
        if (!TryCheckResearchPlan(book.Policy, GameMonth, out var unstaffed)) return;
        Industry.Portfolio = book with { UnstaffedPlanNoticeShown = true };
        if (unstaffed.Length > 0)
            ShowToast(Loc.Tr("research_portfolio.heading"), UnstaffedNotice(unstaffed), DeskGold);
    }

    private string DescribeResearchForecast(DomainClose row, ResearchSpecialistForecast specialist = null)
    {
        if (specialist != null) return ResearchEta(specialist.Name, specialist.Months) + " · " + CapacityLabel("specialist_only");
        double monthly = ResearchNumber(row.EffectiveInvestment);
        var tech=IndustryTech;
        if (TechRoadmap.Route(tech.ActiveRouteId) is {} active && PortfolioRouteDomain(active)==row.DomainId &&
            !HasCurrentResearchPriority(row.DomainId)) {
            double eta=tech.RoutePortfolioWork is double work ? (monthly>0 ? work/monthly : double.PositiveInfinity) : tech.RemainingRouteMonths;
            return ResearchEta(TechText("route."+active.Id),eta);
        }
        if (Engineering.ResearchDue>=0 && PortfolioOsDomain(Engineering.ResearchId)==row.DomainId)
            return ResearchEta(OsText("node."+Engineering.ResearchId),Engineering.ResearchDue-GameMonth);
        if (row.DomainId == PortfolioOs && !PortfolioOsCandidates().Any())
        {
            bool noArch2 = QualifiedHardwareGeneration < 2 || !EngineeringDevices().Any(d => !d.Archived && d.Board != null &&
                d.Board.Architecture >= 2 && OsHardwareReady(d.Board));
            return OsText(noArch2 ? "researchLocked" : "noCandidateOnly");
        }
        if (monthly<=0) return Loc.Tr("research_portfolio.zero_investment");
        string activeDomain = tech.RoutePortfolioWork.HasValue && TechRoadmap.Route(tech.ActiveRouteId) is {} route &&
            !HasCurrentResearchPriority(PortfolioRouteDomain(route)) ? PortfolioRouteDomain(route) : null;
        if (PortfolioOsTargets(activeDomain).TryGetValue(row.DomainId,out var os)) {
            var credit = Industry.Portfolio?.OsCredits?.GetValueOrDefault(os.Node.Id,Ratio.Zero) ?? Ratio.Zero;
            double gap = Math.Max(0,HardwareEngineeringBalance.Get("osResearchCost")-ResearchNumber(credit));
            return ResearchEta(OsText("node."+os.Node.Id),gap/monthly + OsBalance.Value.Features[os.Node.Id].Months + Engineering.AbiDepth/OsBalance.Value.LayersPerDelay);
        }
        // Do not fall through to the generic studio tech list for OS: its console_os entry would
        // silently masquerade as a kernel target when no eligible OS kernel candidate exists.
        if (row.DomainId == PortfolioOs) return Loc.Tr("research_portfolio.no_forecast_project");
        if (!PrioritizeCooling(row.DomainId) && _techMgr.NextPortfolioStudioResearch(row.DomainId) is {} target)
        {
            double work = monthly / TechRoadmap.Balance.BudgetUnit;
            if (AppliedResearchCatalog.Find(target.Id) != null) work = Math.Min(work, ResearchNumber(row.Capacity));
            double remaining = Math.Max(0, target.RequiredManMonths - _techMgr.ResearchProgress.GetValueOrDefault(target.Id));
            return ResearchEta(target.Name, work > 0 ? remaining / (work * SuccessionResearchSpeed) : double.PositiveInfinity);
        }
        if (!PrioritizeCooling(row.DomainId) && NextPortfolioSoftware(row.DomainId) is {} software)
            return ResearchEta(TechnologyMarketTitle(software), PortfolioSoftwareRemaining(software) / monthly);
        if (row.DomainId == ClimateResearchDomain && NextPlayerClimateResearch() is {} cooling)
            return ResearchEta(OpenSourceTechName(cooling.Tech), Math.Max(0, cooling.ResearchCost - PlayerCoolingResearchCredit(cooling.Tech)) / monthly);
        var proposal=tech.Proposals().FirstOrDefault(p=>p.Routes.Any(r=>PortfolioRouteDomain(r)==row.DomainId));
        if (proposal!=null) return Loc.TrF("research_portfolio.route_available",TechText("proposal."+proposal.Id));
        if (row.DomainId == PortfolioArchitecture && TechRoadmap.Walls.FirstOrDefault(w => w.Id == tech.NextWallId) is {} wall) {
            double effort = Math.Pow(1 + monthly / TechRoadmap.Balance.BudgetUnit, TechRoadmap.Balance.BudgetExponent) - 1;
            double delta = tech.ArchitectureGain(effort, tech.LastSettledMonth + 1);
            if (delta > 0) return ResearchEta(TechText("proposal." + wall.Id),
                (wall.Threshold * tech.PerformanceCeiling - tech.ArchitecturePerformance) / delta);
        }
        return Loc.Tr("research_portfolio.no_forecast_project");
    }
    private static string ResearchEta(string title,double months) => double.IsFinite(months)
        ? Loc.TrF("research_portfolio.eta_months",title,Math.Max(1,Math.Ceiling(months)))
        : Loc.TrF("research_portfolio.eta_unavailable",title);
    private Dictionary<string,string> ResearchPublicSignals()
    {
        var best=new Dictionary<string,(string Name, CompetitorResearchObservation Signal)>(StringComparer.Ordinal);
        var rivals = MarketRivals.Firms.Where(IndependentRival).Select(f => f.Name)
            .Concat((_competitor?.OperatingStudios ?? []).Where(s => !ControlsCorporateStudio(s)).Select(s => s.Name))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        foreach (string rival in rivals) {
            if (ObserveCompetitorIntelligence(RivalPlayer, rival)?.Research is not {} research || research.Direction.Length == 0) continue;
            string subject=research.Direction;
            var def=WorldTechCatalog.BuiltIn.Find(subject) ?? WorldTechCatalog.BuiltIn.Find("frontier.wall."+subject) ??
                WorldTechCatalog.BuiltIn.Find("industry.wall."+subject);
            string domain=def?.Domain ?? (RivalReportedRoute(subject) is {} route ? PortfolioRouteDomain(route) : null) ?? (subject switch { "generation" or "research" => PortfolioArchitecture, "sdk" => PortfolioTools, "fab" => PortfolioProcess, _=>null });
            if (domain==null || best.TryGetValue(domain,out var old) && old.Signal.Month>=research.Month) continue;
            best[domain] = (rival, research);
        }
        return best.ToDictionary(p=>p.Key,p=>{
            var (name,s)=p.Value;
            string source=Loc.TrF("research_portfolio.rival_observation",name,TargetDate(s.Month),s.DirectionConfidence);
            source += DescribeRivalResearchProgress(s);
            return s.Funding is {} funding ? source + Loc.TrF("research_portfolio.rival_funding", funding.Minimum, funding.Maximum) : source;
        },StringComparer.Ordinal);
    }
}
