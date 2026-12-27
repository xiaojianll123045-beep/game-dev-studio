#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Globalization;
using ResearchPortfolio;

public partial class GameManager
{
    internal PortfolioBook CapacityBook => ReadCurrentPortfolio();
    internal long CapacityRate => EngineeringRate;
    internal object CapacityResources(string id)
    {
        var (capability, facilities) = TechnologyEngineeringResources(AppliedResearchCatalog.Find(id));
        return new { GameMonth, capability, facilities, rate = EngineeringRate, spendable = _res.ResearchSpendableCash(StudioDue) };
    }
    internal string CapacityTitle(string id) => TechnologyMarketTitle(id);
    internal double CapacityWork(string id) => TechnologyDiffusion.RequiredWork(AppliedResearchCatalog.Find(id).Info.RequiredManMonths);
    internal TechnologyEngineeringOrder CapacityOrder(string id) => DiffusionBook.Engineering.TryGetValue(id, out var o) ? o : null;
    internal FoundryCommitment[] CapacityContracts(int product) => Engineering.FoundryCommitments.Where(c => c.Product == product && c.ChipId == null).ToArray();
    internal RegionalFoundry[] CapacityVendors(IndustryHardwareProduct product) => RegionalFoundries()
        .Where(f => FoundryNodeCapacity(f, FoundryProcess(product.Blueprint)) > 0).ToArray();

    // A catalog SKU and inherited know-how are inputs only. Never insert orders, payments or work.
    internal IndustryHardwareProduct CapacitySku()
    {
        var product = new IndustryHardwareProduct { Id = Hardware.NextProductId, Name = "QA supply SKU",
            Blueprint = new() { Form = IndustryDevice.Home, Price = 300, Asic = true, Process = 1 }, LaunchMonth = GameMonth };
        Hardware.Products.Add(product);
        return product;
    }
    internal void CapacityKnowHow(string id)
    {
        if (!WorldTechnology.CanUse(PlayerTechCompany, id))
            WorldTechnology.Record(new(id, PlayerTechCompany, WorldTechEvidenceKind.Legacy, "qa_opening_stock", null, "qa-stock/" + id));
    }
}

public partial class JointCareer
{
    private async Task Probeuitech()
    {
        Check(DisplayServer.GetName() != "headless", "uitech requires a real renderer");
        await Open("gui");
        for (int i = 0; i < 16; i++) await Frame();
        if (VisibleControls().Any(c => c.Name == "DeclineTutorial")) await Click("DeclineTutorial");
        Log("uitech.viewport", new { size = GetViewport().GetVisibleRect().Size.ToString(), language = Loc.LangNames[Loc.CurrentLang] });
        async Task Clear()
        {
            game.CloseAll(); await Frame(); await Frame();
        }
        async Task Ready()
        {
            for (int i = 0; i < 6; ++i) await Frame();
        }
        Employee Hire(string name)
        {
            var rooms = game.GetNode<RoomManager>("RoomManager");
            if (rooms.FreeWorkstations == 0)
            {
                bool placed = false;
                for (int y = 0; y < rooms.GridSize.Y && !placed; y++)
                    for (int x = 0; x < rooms.GridSize.X && !placed; x++)
                        placed = rooms.PlaceFurniture(OfficeFurniture.WorkstationId, new Vector2I(x, y), 0);
                Check(placed, "suite requires a spare workstation");
            }
            var person = new Employee { Name = name, Salary = 40000, Satisfaction = 90 };
            person.Talent.PrimaryDomain = TalentDomain.Language;
            person.SetSkill(SkillType.Program, 6);
            person.SetSkill(SkillType.Network, 6);
            person.Talent.SetAbility(TalentAbility.Protocols, 60);
            person.Talent.SetAbility(TalentAbility.Compiler, 55);
            person.Talent.SetAbility(TalentAbility.LanguageDesign, 55);
            person.Talent.EvaluateRank();
            Check(game.GetNode<EmployeeManager>("EmployeeManager").HireAtPrice(person, 0) == EmployeeManager.DrawStatus.Ready, "hire failed");
            return person;
        }
        const string domain = "compilers_and_development_tools";
        const long amount = 100000;
        var developer = Hire("QA compiler");
        var team = game.GetNode<TeamManager>("TeamManager").CreateTeam("QA tools", [developer]);
        var lead = new LeadId("team", team.DesktopId);
        Check(game.B06TryStartPlayerLanguageResearch(new LanguageResearchPlan {
            Name = "Capacity Compiler", Tier = LanguageResearchTier.Lightweight, Primary = LanguageOrientation.System
        }, out var project), "production language project refused");
        string id = project.Id;
        LanguageResearchProject Project() => game.LanguageResearch.Projects.Single(p => p.Id == id);
        var initialWork = Project().CompletedPersonMonths;
        await Clear();
        await Click("app:industry"); await Click("IndustrySection_technology");
        await Click("TechnologyResearchTree"); Target("ResearchTreeOrders");
        // The underlying industry window also contains a portfolio. Reopen the tree alone for unique mouse targets.
        await Clear(); game.OpenResearchTree(); await Ready(); await Click("ResearchTreeOrders"); await Ready();
        Target("ResearchPortfolio");
        var old = game.CapacityBook.Policy;
        bool Unchanged()
        {
            var now = game.CapacityBook.Policy;
            return now with { Assignments = old.Assignments, Domains = old.Domains } == old &&
                now.Assignments.SequenceEqual(old.Assignments) && now.Domains.SequenceEqual(old.Domains);
        }
        var money = game.ResMgr.Money;
        var entries = game.ResMgr.Cashbook.Count;
        var budget = (LineEdit)Target("ResearchBudgetValue");
        await Pick((OptionButton)Target("ResearchBudgetMode"), 0);
        foreach (var share in old.Domains)
            ((LineEdit)Target("ResearchShare_" + share.DomainId)).Text = share.DomainId == domain ? "100" : "0";
        await Click("ResearchLeads_" + domain);
        string leadName = ("ResearchLead_" + domain + "_team_" + team.DesktopId).ValidateNodeName();
        var choice = (CheckBox)Target(leadName);
        if (!choice.ButtonPressed) await Click(leadName);
        ((LineEdit)choice.GetParent().FindChild("ResearchLeadTime", true, false)).Text = "75";
        budget.Text = "-1";
        await Click("ApplyResearchPlan");
        Check(VisibleControls().OfType<Label>().Any(l => l.Text == Loc.Tr("research_portfolio.invalid_plan")) &&
            Unchanged() && game.ResMgr.Money == money && game.ResMgr.Cashbook.Count == entries &&
            Project().CompletedPersonMonths == initialWork, "invalid budget was not rejected atomically");
        Log("uitech.rejected", new { id, before = money, after = game.ResMgr.Money, old.FixedBudget, entries });
        budget.Text = "100000";
        await Click("PreviewResearchPlan");
        var card = Target("ResearchOrganization_" + domain);
        Check(card.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text.Contains(project.Plan.Name)) &&
            Unchanged() && game.ResMgr.Money == money && game.ResMgr.Cashbook.Count == entries, "draft missing target or changed state");
        await Click("ApplyResearchPlan");
        var policy = game.CapacityBook.Policy;
        var assignment = policy.Assignments.Single(x => x.DomainId == domain);
        int due = game.GameMonth + 1;
        Check(policy != old && policy.FixedBudget == amount && policy.Mode == BudgetMode.Fixed && policy.EffectiveCloseMonth == due &&
            assignment.Lead == lead && assignment.TimeShare.CompareTo(new Ratio(3,4)) == 0 &&
            policy.Domains.Single(d => d.DomainId == domain).Share.CompareTo(Ratio.One) == 0 && game.ResMgr.Money == money,
            "save did not commit the requested budget, effective month and team");
        var quote = game.GetResearchOrganizationPreview().Single(x => x.DomainId == domain);
        Check(quote.Specialist is { MonthlyWork: > 0 } && quote.Specialist.Name == project.Plan.Name && quote.PortfolioPaid == amount, "specialist quote not funded");
        Log("uitech.plan", new { id, policy.EffectiveCloseMonth, policy.FixedBudget, assignment.DomainId, assignment.Lead, before = money, after = game.ResMgr.Money, quote.Specialist });
        await Clear(); await Step(due);
        var close = game.CapacityBook.Closed.Single(x => x.CloseMonth == due);
        var paid = close.Domains.Single(x => x.DomainId == domain);
        var delta = Project().CompletedPersonMonths - initialWork;
        var receipts = game.ResMgr.Cashbook.Skip(entries).Where(x => x.ReasonKey == "industry.tech.tx.lab" && x.Amount < 0).ToArray();
        decimal debit = -receipts.Sum(x => x.ExactPosting ?? (decimal)x.Amount);
        Check(delta > 0 && Project().Spent > 0 && paid.ResearchHours.Numerator.Sign > 0 && close.Leads.Any(x => x.Lead == lead && x.DomainId == domain) &&
            debit > 0 && debit == paid.PortfolioPaid && receipts.Length == 1 && paid.PortfolioPaid <= amount, "research close work/lead/debit mismatch");
        Log("uitech.research.close", new { id, due, domain, lead, delta, Project().Spent, debit, paid.PortfolioPaid, quote.Specialist, receipts = receipts.Length });
        await Clear(); game.OpenResearchTree(); await Ready(); await Click("ResearchTreeOrders"); await Ready();
        Check(((LineEdit)Target("ResearchBudgetValue")).Text == "100000" &&
            Target("ResearchForecast_" + domain).GetMeta("closed_effective_investment").AsDouble() == GameManager.ResearchNumber(paid.EffectiveInvestment), "stale portfolio after close");
        await Clear();
        await CapacityEngineering(Hire("QA network"));
        await CapacityNetwork();
        await CapacityFoundry();
    }

    private async Task CapacityEngineering(Employee engineer)
    {
        const string tech = "applied.net.lan";
        game.CapacityKnowHow("save_system"); game.CapacityKnowHow(tech);
        var opening = game.CapacityResources(tech);
        double requiredWork = game.CapacityWork(tech);
        long rate = game.CapacityRate;
        var quote = game.PreviewTechnologyDiffusion(tech);
        Check(quote is { CanOrder: true, MonthlyCost: > 0, MonthlyProgress: > 0 } && game.CapacityOrder(tech) == null, "LAN engineering prerequisite missing");
        var cash = game.ResMgr.Money;
        var entries = game.ResMgr.Cashbook.Count;
        game.OpenResearchTree(tech); for (int i = 0; i < 8; i++) await Frame();
        var uiLabels = Target("ResearchTreeDiffusion").FindChildren("*", "Label", true, false).OfType<Label>().Select(x => x.Text).ToArray();
        var uiQuote = string.Join("\n", uiLabels);
        Check(uiQuote.Contains($"¥{quote.MonthlyCost:N0}") && uiQuote.Contains(Loc.Tr("industry_model.tech.additional")) &&
            uiQuote.Contains(Loc.Tr("industry_model.tech.monthly")), "engineering quote or dynamic-cost explanation missing");
        var orderMonth = game.GameMonth;
        Log("uitech.engineering.quote", new { month = orderMonth, tech, opening, requiredWork, rate, quote, uiQuote });
        await Click("ResearchTreeEngineering");
        var order = game.CapacityOrder(tech);
        Check(order != null && order.OrderedMonth == game.GameMonth && !order.Paused && game.PreviewTechnologyDiffusion(tech).Ordered, "engineering order not committed");
        Check(!game.TrySetTechnologyEngineering(tech, true, game.GameMonth) && order == game.CapacityOrder(tech) &&
            cash == game.ResMgr.Money && entries == game.ResMgr.Cashbook.Count, "duplicate engineering order mutated state");
        Check(order.OrderedMonth == orderMonth && order.Paid == 0 && game.ResMgr.Money == cash && game.ResMgr.Cashbook.Count == entries,
            "engineering order changed cash or budget before close");
        Log("uitech.engineering.order", new { month = orderMonth, tech, engineer.Id, orderBudget = order.Paid, order, quote, before = cash, after = game.ResMgr.Money });
        game.CloseAll(); await Frame(); await Step(game.GameMonth + 1);
        var worked = game.CapacityOrder(tech);
        // The quote estimates available staff. The close bills actual delivered work at the same rate.
        var postings = game.ResMgr.Cashbook.Skip(entries).Where(x => x.ReasonKey == "industry.tech.tx.lab" &&
            x.Detail == game.CapacityTitle(tech) && x.Amount < 0).ToArray();
        decimal debit = -postings.Sum(x => x.ExactPosting ?? (decimal)x.Amount);
        double estimate = quote.MonthlyProgress * requiredWork;
        double actual = worked.Work - order.Work;
        decimal paid = worked.Paid - order.Paid;
        var next = game.PreviewTechnologyDiffusion(tech);
        var closeMonth = game.GameMonth;
        Log("uitech.engineering.close", new { orderMonth, closeMonth, tech, opening, afterClose = game.CapacityResources(tech), worked,
            quote.MonthlyCost, quote.MonthlyProgress, requiredWork, estimate, actual, rate, paid, debit,
            receipts = postings.Length, details = postings.Select(x => new { x.Detail, x.Amount, x.ExactPosting, x.Day }).ToArray(), next });
        Check(closeMonth == orderMonth + 1 && worked.LastWorkedMonth == closeMonth && actual > 0 && paid > 0 && game.CapacityRate == rate &&
            next.Ordered && Math.Abs(next.Progress - worked.Work / requiredWork) < 1e-8 &&
            postings.Length == 1 && debit == paid && paid == (long)Math.Ceiling(actual * rate) &&
            quote.MonthlyCost == (long)Math.Ceiling(estimate * rate - 1e-8) &&
            Math.Abs(paid - quote.MonthlyCost) <= (decimal)(Math.Abs(actual - estimate) * rate) + 1m,
            "engineering quote, actual hours, single cash receipt and paid amount disagree");
        for (int i = 0; i < 16 && !game.CanDeployAppliedTechnology(tech); ++i) { game.CloseAll(); await Step(game.GameMonth + 1); }
        Check(game.CanDeployAppliedTechnology(tech), "LAN qualification never completed");
        game.CloseAll(); await Frame(); await Frame();
    }

    private async Task CapacityNetwork()
    {
        string region = InternetPolicy.Regions[0];
        var order = new InternetOrder(InternetAction.BuildLocal, region);
        var q = InternetEvolution.Quote(game.InternetWorld, order, game.InternetInputs());
        Check(q.Allowed && q.Capex > 0, "network order unavailable: " + q.Block);
        var cash = game.ResMgr.Money; int entries = game.ResMgr.Cashbook.Count;
        game.OpenInternetDesk(); for (int i = 0; i < 8; i++) await Frame();
        await Click("InternetOrders"); await Click("InternetPickBuildLocal"); await Click("InternetRegion" + region); await Click("InternetScale1");
        Check(((Label)Target("InternetProjectedUpkeep")).Text.Contains($"¥{q.ProjectedInfrastructureOpex:N0}") && game.ResMgr.Money == cash &&
            InternetEvolution.GetStatus(game.InternetWorld).PlayerProject == null, "network preview changed state or price");
        await Click("InternetSubmit");
        var queued = InternetEvolution.GetStatus(game.InternetWorld).PlayerProject;
        Check(queued != null && queued.Order == order && !queued.Paid && queued.RemainingEngineerMonths == q.EngineerMonths, "network order not queued");
        Check(((BaseButton)Target("InternetSubmit")).Disabled && !game.TryInternetOrder(order, out var rejected) &&
            !rejected.Allowed && InternetEvolution.GetStatus(game.InternetWorld).PlayerProject == queued && game.ResMgr.Money == cash &&
            game.ResMgr.Cashbook.Count == entries, "busy network order charged or replaced");
        Log("uitech.network.order", new { queued, q, before = cash, after = game.ResMgr.Money });
        game.CloseAll(); await Frame(); await Step(game.GameMonth + 1);
        var posted = game.ResMgr.Cashbook.Skip(entries).Single(x => x.ReasonKey == "internet.cash.infrastructure_capex" && x.Amount < 0);
        var current = InternetEvolution.GetStatus(game.InternetWorld).PlayerProject;
        Check(-(posted.ExactPosting ?? (decimal)posted.Amount) == q.Capex && current is { Paid: true } && current.Order == order &&
            current.RemainingEngineerMonths < queued.RemainingEngineerMonths, "network capex or work mismatch");
        game.CloseAll(); await Frame(); game.OpenInternetDesk(); for (int i = 0; i < 8; i++) await Frame();
        Check(VisibleControls().OfType<Label>().Any(l => l.Text.Contains($"{current.RemainingEngineerMonths:N2}") && l.Text.Contains(region)), "network view did not refresh");
        Log("uitech.network.close", new { current, posted.ExactPosting, q.Capex });
        game.CloseAll(); await Frame(); await Frame();
    }

    private async Task CapacityFoundry()
    {
        var product = game.CapacitySku(); int id = product.Id;
        var vendors = game.CapacityVendors(product);
        int months = FoundryMarketRules.Config.Value.MaxMonths;
        int index = Array.FindIndex(vendors, f => game.PreviewFoundryCommitment(product, f, 1, months, null).UnavailableReason == null);
        Check(index >= 0, "no qualified regional vendor");
        var vendor = vendors[index];
        var quote = game.PreviewFoundryCommitment(product, vendor, 1, months, null);
        var cash = game.ResMgr.Money; int entries = game.ResMgr.Cashbook.Count;
        string exactBefore = game.ResMgr.ExactCash;
        int startMonth = game.GameMonth + 1;
        Log("uitech.silicon.quote", new { month = game.GameMonth, id, vendor = vendor.Id, quote, preview = game.PreviewSiliconSupply(product, vendor), cash, entries });
        await Click("app:industry"); await Click("IndustrySection_hardware"); await Click("engineeringSupply");
        await Pick((OptionButton)Target("SiliconVendor_" + id), index);
        var units = (SpinBox)Target("SiliconUnits_" + id);
        var preview = game.PreviewSiliconSupply(product, vendor);
        Check(((Label)Target("SiliconSupply_" + id)).Text.Contains($"¥{preview.SpotUnitPrice:N2}"), "wrong foundry spot quote");
        int excess = checked(quote.Capacity + 1);
        units.Value = excess; await Frame();
        Check(((BaseButton)Target("SiliconSign_" + id)).Disabled && !game.SignFoundryCommitment(product, vendor, excess, months, null) &&
            game.CapacityContracts(id).Length == 0 && game.ResMgr.Money == cash && game.ResMgr.ExactCash == exactBefore && game.ResMgr.Cashbook.Count == entries, "overbooked capacity changed cash/contracts");
        units.Value = 1; await Frame(); await Click("SiliconSign_" + id);
        var contract = game.CapacityContracts(id).Single();
        var receipts = game.ResMgr.Cashbook.Skip(entries).Where(x => x.Amount < 0).ToArray();
        var receipt = receipts.SingleOrDefault(x => x.ReasonKey == "industry.hardware.cash.production");
        string exactAfter = game.ResMgr.ExactCash;
        Check(receipt != null && receipt.ExactPosting.HasValue && receipt.ExactPosting.Value == -quote.Deposit &&
            decimal.TryParse(exactBefore, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var beforeDecimal) &&
            decimal.TryParse(exactAfter, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var afterDecimal) &&
            beforeDecimal - afterDecimal == quote.Deposit, "exact deposit posting or wallet delta mismatch");
        Check(receipt != null && receipts.Length == 1 && contract.Foundry == vendor.Id && contract.LockedUnitPrice == quote.UnitPrice && contract.Units == 1 &&
            contract.Start == startMonth && contract.End == startMonth + months && quote.Deposit > 0 &&
            Math.Abs((double)receipt.Amount + (double)quote.Deposit) < .02 && game.ResMgr.Money < cash,
            "foundry successful UI sign did not create one contract and one deposit receipt");
        Log("uitech.silicon", new { month = game.GameMonth, id, vendor.Id, excess, quote.Deposit, quote.UnitPrice, contract, receipt = new { receipt.Detail, receipt.Amount, receipt.ExactPosting, receipt.ExactBalance, receipt.Day }, exactBefore, exactAfter, before = cash, after = game.ResMgr.Money });
        game.CloseAll(); await Frame(); await Step(startMonth);
        var active = game.CapacityContracts(id).Single();
        Check(active.LockedUnitPrice == quote.UnitPrice && active.Start == startMonth && active.End == startMonth + months,
            "contract disappeared or repriced at first active month");
        Log("uitech.silicon.close", new { month = game.GameMonth, active, lockedPrice = active.LockedUnitPrice, quote.UnitPrice });
    }
}
#endif
