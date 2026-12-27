using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static readonly Lazy<IndustryCompetitorRules> CompetitorConfig = new(() => IndustryCompetitorRules.Read(
        IndustryCompetitorSpec.Section("policy")));

    // Execute commitments from earlier closes. The standalone entry point also supports direct simulation fixtures.
    internal void TickIndustryCompetitorMonth()
    {
        if (!HasIndustryCampaign || _competitor == null) return;
        var state = Industry.Competitors;
        if (GameMonth <= state.Month) return;
        RegisterIndustryCompanies();
        if (KernelPhase == null) PlanCompetitorGovernanceAtClose();
        ObserveRivalProcessStaff();
        var rules = CompetitorConfig.Value;
        var firms = MarketRivals.Firms.Where(IndependentRival).OrderBy(f => CompetitorCompanyId(f.Name)).ToArray();
        bool closedQuarter = state.Month < 0 || GameMonth / 3 != state.Month / 3;
        var desks = state.Firms.ToDictionary(d => d.Name, StringComparer.Ordinal);
        var retentionDevices = new System.Collections.Generic.Dictionary<string, GameDeviceCohort[]>(StringComparer.Ordinal);
        var retentionCatalog = new SoftwareQuoteCatalog(this, GameMonth);
        // Payroll and delivery use current money and ownership, independently of the strategic review phase.
#if DEBUG
        long reviewBytes=0, retentionBytes=0, cutBytes=0;
        _retainStaff=_retainPreview=_retainPublication=_retainCost=0;
        _quoteLang=_quoteSdk=_quoteBuild=_quoteCheck=0;
        using (new RivalCloseMeasurement("Competitors.Payroll", GameMonth))
#endif
        foreach (var f in firms)
        {
            if (!desks.TryGetValue(f.Name, out var d))
            {
                d = new IndustryCompetitorDesk { Name = f.Name };
                desks.Add(f.Name, d);
                state.Firms.Add(d);
                if (f.Move.Length > 0) d.Project = new(f.Move, f.Target, GameMonth, Math.Max(GameMonth, f.Due * 3), 0, 0, 0, false, true);
            }
            if (state.Month >= 0 && GameMonth > state.Month + 1 && d.Project is { Legacy: false } interrupted && interrupted.SignedMonth <= state.Month)
            {
                // Checkpoint jumps have no sales or monthly funding instructions. Resume at the same production stage.
                int gap = GameMonth - state.Month - 1;
                d.Project = interrupted with { Start = interrupted.Start + gap, Due = interrupted.Due + gap };
                f.Due = d.Project.Due / 3;
                if (interrupted.Move == "flagship" && BoardFor(CompetitorCompanyId(f.Name)) is {} boardBeforeGap && boardBeforeGap.RebootMonth >= interrupted.Start)
                    boardBeforeGap.RebootMonth += gap;
            }
            ApplyCompetitorWallOrder(f);
            var studio = RivalStudio(f.Name);
            if (PopulationCompany(f.Name) is {} company && company.Divisions.Find(d => d.Kind == EmpireKind.AdvancedPackaging)?.PackageStudy is {} study && study.Started == GameMonth && study.Paid > 0)
                RecordCompanyResearchDebit(company.Id, "packaging_and_integration", "packaging", study.Started - 1, study.Paid);
            FundCompetitorPayroll(studio,f);
            if (closedQuarter && d.Close != null) {
                int before = studio.EmployeeCount;
                double margin = CompetitorPayrollMargin(f,studio);
                double retain = margin > Math.Max(0,IndustryCompetitorOperations.HardwareContribution(f,RivalQuarter))
                    ? CompetitorInvestmentCash(studio) : 0;
                var layoffs = EmpireLegalRules.For(IndustryYear, StudioOfficeRegion(studio), before);
#if DEBUG
                long beginReview = GC.GetAllocatedBytesForCurrentThread();
#endif
                IndustryCompetitorOperations.ReviewQuarter(studio, margin, rules.Reserve(before), rules.RecoveryMonths, retain, layoffs,
                    (retained, severancePerSeat) => {
#if DEBUG
                        long mark = GC.GetAllocatedBytesForCurrentThread();
#endif
                        int result = RetainFirstGameTeam(f, d, studio, retained, severancePerSeat, retentionDevices, retentionCatalog);
#if DEBUG
                        retentionBytes += GC.GetAllocatedBytesForCurrentThread()-mark;
#endif
                        return result;
                    });
#if DEBUG
                long endReview = GC.GetAllocatedBytesForCurrentThread();
                reviewBytes += endReview-beginReview;
#endif
                RecordPopulationPayrollCut(f,studio,before);
#if DEBUG
                cutBytes += GC.GetAllocatedBytesForCurrentThread()-endReview;
#endif
            }
        }
#if DEBUG
        if (RivalCloseSample != null && closedQuarter) Godot.GD.Print($"PAYROLL review={reviewBytes} retentionWithinReview={retentionBytes} cuts={cutBytes}");
        if (RivalCloseSample != null && closedQuarter) Godot.GD.Print($"RETAIN staff={_retainStaff} preview={_retainPreview} publication={_retainPublication} costInside={_retainCost}");
        if (RivalCloseSample != null && closedQuarter) Godot.GD.Print($"QUOTES lang={_quoteLang} sdk={_quoteSdk} build={_quoteBuild} check={_quoteCheck}");
#endif
        var climateOrders = TakeRivalClimateResearchOrders();
#if DEBUG
        using (new RivalCloseMeasurement("Competitors.Projects", GameMonth))
#endif
        // Settle simultaneous deals by funded price and stable identity, before the target can deliver work.
        foreach (var f in firms.OrderByDescending(f => desks[f.Name].Project is { Move: "acquire" } p && p.Due <= GameMonth ? p.Bid : 0))
        {
            var d = desks[f.Name];
            if (!IndependentRival(f)) { d.Project = null; continue; }
            if (HardwareVenturePreparing(f.Name)) continue;
            var studio = RivalStudio(f.Name);
            if (d.Project is not {} p) {
                if (climateOrders.TryGetValue(CompetitorCompanyId(f.Name), out var climateOrder))
                    CloseRivalClimateResearch(f, studio, climateOrder);
                continue;
            }
            if (p.FundFromNextMonth && GameMonth <= p.SignedMonth) continue;
            if (!PopulationProjectAllowed(f,p.Move,p.Target)) { EndCompetitorProject(f,d,false); continue; }
            if (p.OpeningPlan is {} openingPlan) {
                if (p.SignedMonth != GameMonth - 1 || BoardFor(CompetitorCompanyId(f.Name)) is not {} planningBoard ||
                    p.Move == "research" && (IndustryWallBroken(openingPlan.Wall) || planningBoard.WallPhase == 2)) {
                    EndCompetitorProject(f,d,false);
                    continue;
                }
                ApplyGovernedProjectPlan(planningBoard,p.Move,openingPlan);
                d.Project = p = p with { OpeningPlan = null };
            }
            ActivateCompetitorProject(f,p);
            if (!p.Legacy && !PassCompetitorProductionGate(f, d, p)) continue;
            double payable = IndustryCompetitorInstallment(p, GameMonth);
            if (p.FundByPortfolio) {
                CloseCompanyPortfolioTranche(f,d,studio,p,payable);
                continue;
            }
            if (payable > CompetitorOperatingWallet(f,studio)) { EndCompetitorProject(f,d,false); continue; }
            float openingCash = studio.Money;
            PayCompanyProject(studio, p, payable);
            double researchDebit = p.Move == "research" && payable > 0 ? (double)openingCash - studio.Money : 0;
            d.Project = p with { Spent = p.Spent + payable, PaidResearchCash = p.PaidResearchCash + researchDebit,
                PaidResearchMonths = p.PaidResearchMonths + (researchDebit > 0 ? 1 : 0) };
            if (GameMonth >= p.Due) CompleteCompetitorProject(f,d,studio);
        }
        // Stock ownership may have changed during settlement. Publish only the final common close.
        var active = firms.Where(IndependentRival).ToArray();
        var names = active.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        state.Firms.RemoveAll(d => !names.Contains(d.Name));
        state.Leases.RemoveAll(l => l.Until < GameMonth || !names.Contains(l.Buyer) || !names.Contains(l.Seller));
        if (KernelPhase == null) SettleCompetitorChannels();
        state.Month = GameMonth;
    }

    // A newly admitted company closes its incorporation this month and begins planning the following month.
    private bool IndustryDecisionRosterIncludes(string company)
    {
        if (KernelPhase == null) return true;
        if (KernelPhase == IndustryKernelPhase.Rivals && _rivalDecisionStudios.TryGetValue(company, out var closed)) return closed.Eligible;
        return PopulationCompany(company) is not {} legal || legal.Founded < GameMonth;
    }

    // Gather the Step 1–5 close before board or channel planners write their next opening orders.
    internal void PlanCompetitorGovernanceAtClose()
    {
        if (!HasIndustryCampaign || _competitor == null) return;
        var state = Industry.Competitors;
        if (state.DecisionMonth >= GameMonth) return;
        if (KernelPhase == null) RegisterIndustryCompanies();
        if (KernelPhase == IndustryKernelPhase.Rivals) PlanRivalClimateResearch();
        var rules = CompetitorConfig.Value;
        var active = MarketRivals.Firms.Where(IndependentRival).OrderBy(f => CompetitorCompanyId(f.Name)).ToArray();
        var actors = new List<IndustryRivalFirm>(active.Length);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var firm in active) {
            names.Add(firm.Name);
            if (!HardwareVenturePreparing(firm.Name) && IndustryDecisionRosterIncludes(firm.Name)) actors.Add(firm);
        }
        bool closedQuarter = state.DecisionMonth < 0 || GameMonth / 3 != state.DecisionMonth / 3;
        var desks = KernelPhase == IndustryKernelPhase.Rivals
            ? new Dictionary<string, IndustryCompetitorDesk>(_rivalDecisionDesks, StringComparer.Ordinal)
            : state.Firms.ToDictionary(d => d.Name, StringComparer.Ordinal);
        var acquire = rules.Actions.FirstOrDefault(a => a.Move == "acquire");
        var pool = new IndustryCompetitorChoice[rules.Actions.Length];
        var allowedMoves = new string[rules.Actions.Length];
        var utilities = new double[pool.Length + 1];
        double leader = 0;
        // Public benchmarks exclude prototypes that have not been shown or dismantled.
        foreach (var firm in active)
            if (ReadPublicCompetitorBenchmark(CompetitorCompanyId(firm.Name)) is double performance)
                leader = Math.Max(leader, performance);
        if (ReadPublicCompetitorBenchmark(0) is double playerPerformance)
            leader = Math.Max(leader, playerPerformance);
        bool war = MarketRivals.Crisis == "pricewar" || ObservedPlayerHardwareDiscount(rules.WarPriceRatio);
        var market = ReadCompetitorChannelClose();
        bool leaseMarket = MarketPeriodAt(GameMonth).HasValue;
        var leased = state.Leases.Select(l => l.Seller).ToHashSet(StringComparer.Ordinal);
        // Each publisher sees its own negotiable titles. This set is never used to rank another publisher.
        var rights = _competitor.UpcomingReleases.Where(x => x.game.Distribution?.Exclusive != true).Select(x => x.studio).ToHashSet();
        var racers = Industry.Frontiers.Races.Where(r => !r.Beaten).Select(r => r.Studio).ToHashSet(StringComparer.Ordinal);
        bool regulatoryChallenge = IndustryEndlessRuleEnabled("antitrust") &&
            (market.PlayerShare > rules.Dominance || MarketRivals.Commission > rules.CommissionLimit);
        AcquisitionClose acquisitionClose = null;
        var playerDisclosures = actors.ToDictionary(firm => firm.Name,
            firm => ReadPlayerPlanningDisclosure(CompetitorCompanyId(firm.Name)), StringComparer.Ordinal);
        var store = CommerceTrial("store") is { Proven: >= 0 } provenStore ? provenStore : null;
        var storeConcept = store == null ? null : IndustryCommerceConcept.All.First(concept => concept.Id == "store");
        foreach (var f in actors)
        {
            var studio = RivalStudio(f.Name);
            if (!desks.TryGetValue(f.Name, out var d)) {
                d = new() { Name = f.Name };
                if (KernelPhase == null) state.Firms.Add(d);
                if (f.Move.Length > 0) d.Project = new(f.Move,f.Target,GameMonth,Math.Max(GameMonth,f.Due * 3),0,0,0,false,true);
            } else if (KernelPhase != null) d = d.DraftDecision(closedQuarter);
            desks[f.Name] = d;
            double contribution = closedQuarter ? IndustryCompetitorOperations.HardwareContribution(f,MarketRivals.Quarter) : d.Close?.RealizedContribution ?? 0;
            if (closedQuarter) IndustryCompetitorPolicy.Learn(d, RivalQuarter, f.MarketShare, contribution, rules);
            bool uncommitted = d.Project == null;
            int id = CompetitorCompanyId(f.Name);
            var board = BoardFor(id);
            double wallet = market.Owners.TryGetValue(f.Name, out var owner) ? owner.Wallet : CompetitorOperatingWallet(f,studio);
            // Ranking cannot use an acquisition in a recovery month, at zero species bias, or outside this board's review slot.
            bool canAcquire = uncommitted && GameMonth % 3 == id % 3 && acquire != null &&
                acquire.Bias[board?.Species ?? RivalSpecies(f)] > 0 && wallet > 0 && wallet >= acquire.Cost &&
                studio.Money >= rules.Reserve(studio.EmployeeCount) && (f.Price <= 0 || f.Price >= f.LastUnitCost);
            var deal = canAcquire ? CompetitorTarget(f, acquisitionClose ??= ReadAcquisitionClose(active), wallet) : default;
            var permissions = ReadPopulationProjectPermissions(f,id);
            int moveCount = 0;
            foreach (var action in rules.Actions)
                if (permissions.Allows(action.Move,"")) allowedMoves[moveCount++] = action.Move;
            var architectureChoice = default(IndustryCompetitorChoice);
            bool architectureProposal = uncommitted && board is { WallPhase: 0, PilotWall.Length: 0 } &&
                permissions.Allows("research", "") && TryQuoteRivalArchitectureResearch(f, studio, wallet, ref architectureChoice);
            bool canPrice = uncommitted && permissions.Has(EmpireKind.Hardware);
            double sustainable = canPrice ? RivalSustainablePrice(f) : f.Price;
            bool challenge = GameMonth - f.LastCounter * 3 >= rules.RecoveryMonths && (MarketRivals.Complainant == f.Name || regulatoryChallenge);
            var retail = f.Manufacturing?.RecentRetail.LastOrDefault();
            long? units = retail?.Month == GameMonth ? retail.Products.Sum(receipt => (long)receipt.Units) : null;
            int decline = units is long current && d.Close?.LatestMonthlyUnits is long prior && current < prior
                ? Math.Min(12, d.Close.OrderDeclineMonths + 1) : 0;
            d.Close = new(studio.Money, studio.EmployeeCount, f.Price, f.LastUnitCost, f.Sdk, f.MarketShare, f.LastOrders,
                Math.Max(0, GameMonth - f.ModelQuarter * 3), leader / Math.Max(1, f.Performance), f.LastGain,
                architectureProposal || board?.WallPhase == 1 || f.Stage == 0 &&
                    (racers.Contains(f.Name) || !string.IsNullOrEmpty(playerDisclosures[f.Name]?.SuspectedRoute)),
                war || playerDisclosures[f.Name]?.Accounts?.Cash < IntelConfig.Value.DistressCash, challenge, "", 0, deal.Name ?? "", deal.Ask, deal.Hostile, deal.Fit,
                leaseMarket && !leased.Contains(f.Name), rights.Contains(studio),
                f.ShippedModels.ContainsKey(f.ModelQuarter), contribution, canPrice && RivalReducedPrice(f, "slim", sustainable) < f.Price, canPrice && RivalReducedPrice(f, "discount", sustainable) < f.Price, deal.Limit) {
                    Unlisted = f.Price == 0 && f.ShippedModels.Count == 0 &&
                        (f.Manufacturing == null || f.Manufacturing.Models is { Count: 0 }),
                    OperatingWallet = wallet,
                    LatestMonthlyUnits = units,
                    OrderDeclineMonths = decline,
                    ArchitectureResearchCost = architectureProposal ? architectureChoice.Cost : null,
                    SoftwareProfit = studio.LastQuarterProfit,
                    AllowedMoves = allowedMoves.AsSpan(0, moveCount).ToArray(),
                    StoreSwitchCost = store != null && store.Pioneer != f.Name && !store.Adopters.ContainsKey(f.Name) ? CommerceRivalSwitchCost(storeConcept,studio,f) : null
                };
        }
        // Project and channel choices can use this month's local board vote without changing the closed board.
        var reviews = new Dictionary<int, IndustryCompetitorGovernance>();
        var projectClose = new CompetitorProjectClose();
        foreach (var firm in actors) {
            int id = CompetitorCompanyId(firm.Name);
            if (KernelPhase != null && id % 3 != GameMonth % 3) continue;
            var studio = RivalStudio(firm.Name);
            if (PlanCompetitorBoardReview(studio, firm, desks[firm.Name], market, projectClose, playerDisclosures[firm.Name]?.SuspectedRoute ?? "") is {} review) reviews.Add(review.CompanyId, review);
        }
        foreach (var company in Industry.Population.Active) {
            if (company.Id <= 0 || company.Id % 3 != GameMonth % 3 || !company.OrganizationBound || !IndustryDecisionRosterIncludes(company.Name) ||
                OpeningPopulationFounder(company.Id) || names.Contains(company.Name) || RivalStudio(company.Name) is not {} specialist || ControlsCorporateStudio(specialist)) continue;
            if (PlanCompetitorBoardReview(specialist, null, null, market) is {} review) reviews.Add(review.CompanyId, review);
        }
        var signed = new List<(IndustryRivalFirm Firm, IndustryCompetitorProject Project)>();
        foreach (var f in actors) {
            var d = desks[f.Name];
            int id = CompetitorCompanyId(f.Name);
            var board = reviews.GetValueOrDefault(id) ?? BoardFor(id);
            if (board == null) continue;
            if (d.Project != null || HeatBook.PendingRivalResearch.ContainsKey(id) ||
                !market.Owners.TryGetValue(f.Name,out var owner)) continue;
            ChannelOffer? innovation = null;
            foreach (var offer in owner.Offers) {
                if (!offer.Proven) continue;
                if (offer.Idea == board.ApprovedPivot) {
                    innovation = offer;
                    break;
                }
                if (!offer.BoardVote && (innovation is not {} prior || string.CompareOrdinal(offer.Idea, prior.Idea) < 0))
                    innovation = offer;
            }
            d.Close = d.Close with { Innovation = innovation?.Idea ?? "", SwitchCost = innovation?.SwitchCost ?? 0 };
            var studio = RivalStudio(f.Name);
            if (RankBoardProjects(d,board,pool,utilities,out var generation, f) == 0) continue;
            var choice = pool[0];
            if (!ReadGovernedProjectPlan(board,f,studio,ref choice,owner.Wallet - owner.Pending,out var plan,generation, projectClose, playerDisclosures[f.Name]?.SuspectedRoute ?? "")) continue;
            int due = GameMonth + choice.Months;
            string pilotRoute = choice.Move == "research" ? ReadCompetitorPilotRoute(id, plan, due) : null;
            if (KernelPhase == null) {
                ApplyGovernedProjectPlan(board,choice.Move,plan);
                plan = null;
            }
            var project = new IndustryCompetitorProject(choice.Move, choice.Target, GameMonth, due, choice.Cost, 0, choice.Bid, choice.Hostile) {
                FundFromNextMonth = true, OpeningPlan = plan, SignedPilotRoute = pilotRoute
            };
            signed.Add((f, QuoteCompanyPortfolioProject((float)d.Close.Cash,project)));
        }
        foreach (var (f,p) in signed) desks[f.Name].Project = p;
        SignCompetitorChannels(market, desks, reviews);
        if (KernelPhase != null)
            foreach (var firm in actors) state.PendingDecisions.Add(desks[firm.Name]);
        state.DecisionMonth = GameMonth;
    }

    private void ApplyCompetitorDeskDecisions()
    {
        var state = Industry.Competitors;
        if (state.PendingDecisions.Count == 0 || state.DecisionMonth >= GameMonth) return;
        if (state.DecisionMonth == GameMonth - 1) {
            var positions = new Dictionary<string, int>(state.Firms.Count, StringComparer.Ordinal);
            for (int i = 0; i < state.Firms.Count; i++) positions.Add(state.Firms[i].Name, i);
            foreach (var draft in state.PendingDecisions) {
                if (RivalStudio(draft.Name) == null) continue;
                if (positions.TryGetValue(draft.Name, out int index)) state.Firms[index] = draft;
                else state.Firms.Add(draft);
            }
        }
        state.PendingDecisions.Clear();
    }

    private static void ValidateCompetitorProjectPlans(IndustryCampaignData state)
    {
        foreach (var desk in state.Competitors.Firms.Concat(state.Competitors.PendingDecisions)) {
            if (desk.Project is not {} project) continue;
            if (!double.IsFinite(project.PortfolioEffectiveInvestment) || project.PortfolioEffectiveInvestment < 0 ||
                (!project.FundByPortfolio || project.Spent == 0) && project.PortfolioEffectiveInvestment != 0 ||
                project.FundByPortfolio && (project.Legacy || !project.FundFromNextMonth || project.Budget <= 0 ||
                    project.Budget != Math.Truncate(project.Budget) || ProjectResearchDomain(project) == null))
                throw new System.Text.Json.JsonException("Invalid signed portfolio research project");
            if (!double.IsFinite(project.PaidResearchCash) || project.PaidResearchCash < 0 ||
                (project.PaidResearchCash > 0) != (project.PaidResearchMonths > 0) || project.PaidResearchMonths < 0 || project.PaidResearchMonths > 0 &&
                (project.Move != "research" || project.Legacy || project.PaidResearchMonths > project.Due - project.Start || project.Spent <= 0))
                throw new System.Text.Json.JsonException("Invalid funded frontier research duration");
            if (project.Move == "generation" && project.Target.StartsWith("process.", StringComparison.Ordinal) &&
                (project.Legacy || !project.FundFromNextMonth || WorldTechCatalog.BuiltIn.Find(project.Target)?.Domain != ProcessDomain ||
                project.OpeningPlan is {} trial && (trial.Mask == null || trial.Research is not { Reused: false } || ProcessTechnology(trial.Mask) != project.Target)))
                throw new System.Text.Json.JsonException("Invalid signed process research target");
            if (project.Target?.StartsWith(RivalArchitectureTargetPrefix, StringComparison.Ordinal) == true &&
                (RivalArchitectureRoute(project) == null || project.Legacy || !project.FundFromNextMonth ||
                    project.OpeningPlan != null || project.SignedPilotRoute != null))
                throw new System.Text.Json.JsonException("Invalid signed architecture research project");
            if (project.SignedPilotRoute is {} route && (project.Move != "research" || project.Legacy ||
                string.IsNullOrEmpty(route) || project.OpeningPlan is {} pilot &&
                    (string.IsNullOrEmpty(pilot.ParallelRoute) || route != pilot.Route && route != pilot.ParallelRoute)))
                throw new System.Text.Json.JsonException("Invalid signed research pilot route");
            if (project.OpeningPlan is not {} plan) continue;
            bool validDesign = project.Move switch {
                "generation" => plan.Mask != null,
                "flagship" => plan.RebootMonth == -1 || plan.RebootMonth >= project.Start && plan.RebootMonth <= project.Due,
                "research" => !string.IsNullOrEmpty(plan.Wall) && plan.Wall == project.Target &&
                    !string.IsNullOrEmpty(plan.Route) && plan.ParallelRoute != null,
                _ => false
            };
            if (!validDesign || project.Legacy || !project.FundFromNextMonth || project.SignedMonth != state.LastMonth ||
                project.SignedMonth != project.Start || project.Spent != 0)
                throw new System.Text.Json.JsonException("Invalid queued competitor project design");
        }
    }

    private void ActivateCompetitorProject(IndustryRivalFirm firm, IndustryCompetitorProject project)
    {
        if (!project.FundFromNextMonth || (firm.Move == project.Move && firm.Target == project.Target)) return;
        firm.Move = project.Move;
        firm.Target = project.Target;
        firm.Due = project.Due / 3;
        string channel = project.Move switch {
            "generation" or "research" or "fab" => "patent",
            "flagship" or "sdk" or "acquire" => "jobs",
            _ => "trade"
        };
        RivalReport(RivalQuarter, firm.Name, channel, firm.Move, firm.Due, project.EvidenceKey());
        if (project.Move == "generation") RivalReport(RivalQuarter, firm.Name, "expo", firm.Move, firm.Due, project.EvidenceKey());
    }

    internal static double IndustryCompetitorInstallment(IndustryCompetitorProject p, int month)
    {
        if (p.Legacy || p.Budget == 0) return 0;
        // Fund equal monthly tranches. The final production month takes any rounding remainder.
        int duration = p.Due - p.Start;
        double dueToDate = p.Budget * Math.Clamp(month - p.Start + (p.FundFromNextMonth ? 0 : 1), 0, duration) / duration;
        return Math.Max(0, dueToDate - p.Spent);
    }

    private void EndCompetitorProject(IndustryRivalFirm f, IndustryCompetitorDesk d, bool success)
    {
        if (success && d.Project.Move == "generation") ConfirmRivalProcessTrial(f, d.Project);
        if (success && d.Close is {} c)
        {
            double? baseline = c.RealizedContribution;
            if (!baseline.HasValue && !c.Unlisted && c.Price is > 0 and < double.PositiveInfinity)
                baseline = c.Orders * (c.Price - c.Cost);
            if (baseline is double contribution)
                d.AwaitingSales.Add(new(d.Project.Move, RivalQuarter, c.Share, contribution));
        }
        RivalReport(RivalQuarter, f.Name, "result", success ? d.Project.Move : "defer", RivalQuarter, d.Project.EvidenceKey());
        d.Project = null; f.Move = ""; f.Target = "";
    }

    private void CompleteCompetitorProject(IndustryRivalFirm f, IndustryCompetitorDesk d, AIStudio studio)
    {
        var p = d.Project;
        f.Move = p.Move; f.Target = p.Target;
        // Quarter-format saves committed to the old delivery price, with no prepaid installments.
        var concept = p.Move == "copy" ? IndustryCommerceConcept.All.FirstOrDefault(c => c.Id == p.Target) : null;
        double charge = p.Legacy ? p.Move switch {
            "generation" or "research" or "sdk" => LegacyDesignCharge(p.Move), "fab" => 125000,
            "flagship" or "launcher" => 65000, "slim" => 22000,
            "copy" when concept != null => CommerceRivalSwitchCost(concept, studio, f), _ => 0
        } : 0;
        if (charge > 0 && studio.Money - charge < (p.Move == "copy" ? 0 : Math.Max(10000, studio.EmployeeCount * 4000d)))
        {
            EndCompetitorProject(f, d, false);
            return;
        }
        if (!p.Legacy && CompleteGovernedEngineering(f, d, studio)) return;
        bool success;
        switch (p.Move)
        {
            case "acquire":
                if (p.Legacy && MarketRivals.Firms.Find(t => t.Name == p.Target) is {} seller && RivalStudio(p.Target) is {} target)
                    p = p with { Bid = RivalAcquisitionEstimate(seller, target, false, f.Name) };
                success = SettleCompetitorBid(f.Name, p);
                break;
            case "lease": case "sellrights": success = SellCompetitorAsset(f,d,studio,p.Move); break;
            case "flagship": success = QueueCompetitorFlagship(f,studio,p.Spent + charge);
                if (success && !p.Legacy) ApplyCompetitorDesignBucket(f, studio);
                break;
            case "copy":
                success = concept != null && !f.Adopted.Contains(p.Target) && Industry.Commerce.Trials.TryGetValue(p.Target, out var trial) &&
                    trial.Proven >= 0 && trial.Failed < 0 && trial.Pioneer != f.Name && !trial.Adopters.ContainsKey(f.Name);
                if (success)
                {
                    BeginRivalTransition(p.Target, studio);
                    f.Adopted.Add(p.Target);
                    f.Sdk = Math.Min(1, f.Sdk + (p.Legacy ? .04 : CompetitorConfig.Value.FeedbackWeight * CompetitorConfig.Value.SafeMargin));
                    ApplyRivalAdoption(f);
                }
                break;
            case "sdk" when p.Target == "eda":
                success = p.Budget > 0 && p.Spent >= p.Budget;
                if (success)
                {
                    string company = RivalTechCompany(f.Name);
                    WorldTechnology.Record(new("eda", company, WorldTechEvidenceKind.Actual, "ai_research", GameMonth,
                        FormattableString.Invariant($"eda/{company}/{p.Start}")));
                    f.MaskToolMaturity = NextEdaMaturity(f);
                }
                break;
            default: success = ResolveRivalMove(f, p.Move, RivalQuarter); break;
        }
        if (success && charge > 0) PayCompanyProject(studio, p, charge);
        EndCompetitorProject(f, d, success);
    }
}
