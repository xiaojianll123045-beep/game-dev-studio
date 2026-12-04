using System;
using System.Linq;
using Godot;
using Map = Godot.Collections.Dictionary;
using Rows = Godot.Collections.Array<Godot.Collections.Dictionary>;

public partial class GameManager
{
    internal const string CorporateDlcId = "company_governance";
    private Node CorporateDlc => GetNodeOrNull<Node>("DLC_" + CorporateDlcId);
    private bool HasCorporateDlc => CorporateDlc is { } dlc && dlc.HasMethod("open_desk") &&
        dlc.Get("model").AsGodotObject() != null;

    private void CallCorporateDlc(string method, params Variant[] args)
    {
        var dlc = CorporateDlc;
        if (dlc?.HasMethod(method) == true) dlc.Call(method, args);
    }

    internal bool IsCorporateSession => HasStudioClock && HasCorporateDlc;
    internal long CorporateCashAvailable => (long)Math.Clamp(Math.Floor((double)_res.Money - StudioDue), 0, 100_000_000);
    internal Rows CorporateEmployees() => new(_empMgr.Employees.Select(employee => new Map {
        ["display_name"] = employee.DisplayName, ["matched_pay_rank"] = employee.MatchedPayRank,
        ["id"] = employee.Id, ["name"] = employee.Name
    }));

    internal VBoxContainer OpenCorporateDlcDesk(string title)
    {
        if (!IsCorporateSession) return null;
        var panel = CreateManagementPanel(title, true, new Vector2(950, 655), new Vector2(400, 270));
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        return AddCorporateContent(scroll);
    }

    private static VBoxContainer AddCorporateContent(ScrollContainer scroll)
    {
        var content = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(content);
        return content;
    }

    internal void QueueCorporateNotice(string key, string title, string text, Callable pending, Callable open) =>
        QueueStudioEvent($"corporate:{key}", () => pending.Target != null && GodotObject.IsInstanceValid(pending.Target) && pending.Call().AsBool(),
            title, text, DeskSlate, StudioOption(BusinessText("打开集团管理", "Open group management"),
                () => { if (IsCorporateSession) open.Call(); }));

    private bool ControlsCorporateStudio(AIStudio studio)
    {
        if (!studio.IsOperating) return false;
        return studio.Shareholders.Count > 0 ? studio.PlayerShares > studio.SharesOutstanding / 2
            : _victoryMgr.IsRetained(studio.Name);
    }

    internal Rows CorporateHoldings() => new(_competitor.Studios.Where(ControlsCorporateStudio).Select(studio => new Map {
        ["name"] = studio.Name, ["cash"] = (double)studio.Money, ["staff"] = studio.EmployeeCount,
        ["reserve"] = (long)studio.EmployeeCount * 12_000, ["releases"] = studio.Releases.Count,
        ["listed"] = studio.IsListed, ["quarter"] = (double)studio.LastQuarterProfit,
        ["pipeline"] = _competitor.UpcomingReleases.Where(item => item.studio == studio)
            .Select(item => item.monthsUntil).DefaultIfEmpty(0).Min()
    }));

    internal void OpenCorporateMarket(bool issuer)
    {
        if (!IsCorporateSession) return;
        if (issuer) ShowIssuerDesk();
        else ShowCompanyPanel();
    }

    internal Map QuoteCorporateWork(string job)
    {
        switch (job)
        {
            case "technical":
                var debt = _debtMgr.GetBreakdown();
                if (debt.Total >= 25 || _debtMgr.HasCrashed)
                    return new() { ["cost"] = (long)Math.Ceiling(debt.Fee), ["subject"] = "" };
                break;
            case "quality":
                var project = CorporateQaProject();
                if (project != null) return new() { ["cost"] = 0L, ["subject"] = project.Name };
                break;
            case "publishing":
                var campaign = _devMgr.CorporateMarketingProject(GameMonth);
                if (campaign != null) return new() { ["cost"] = 0L, ["subject"] = campaign.Name };
                break;
            case "personnel":
                var employee = CorporateTrainingEmployee();
                if (employee != null) return new() { ["cost"] = (long)ResourceManager.TrainingFee, ["subject"] = employee.Name, ["display_subject"] = employee.DisplayName };
                break;
        }
        return new();
    }

    private GameProject CorporateQaProject() => _devMgr.Projects.Where(project => GameDevManager.IsReleaseCandidate(project) &&
        string.IsNullOrEmpty(_devMgr.GetQAReport(project))).OrderByDescending(project => project.BugCount).FirstOrDefault();

    private Employee CorporateTrainingEmployee() => _empMgr.Employees.Where(employee => !employee.IsFounder &&
        string.IsNullOrEmpty(employee.TeamName) && employee.CanTrain(GameMonth))
        .OrderByDescending(employee => employee.Fatigue).ThenBy(employee => employee.Id).FirstOrDefault();

    internal bool ExecuteCorporateWork(string job, long cap)
    {
        if (!IsCorporateSession || cap < 0) return false;
        if (job == "technical")
        {
            var debt = _debtMgr.GetBreakdown();
            return (debt.Total >= 25 || _debtMgr.HasCrashed) && debt.Fee <= cap && debt.Fee <= CorporateCashAvailable &&
                _debtMgr.TryCommissionCleanup(debt.Fee);
        }
        if (job == "quality" && CorporateQaProject() is { } project)
            return !string.IsNullOrEmpty(_devMgr.RunQATest(project));
        if (job == "publishing" && _devMgr.CorporateMarketingProject(GameMonth) is { } campaign)
        {
            // Use the regular marketing turn, so the game cannot collect both automatic
            // promotion and a manual promotion for the same month.
            campaign.MarketingOfferedMonth = GameMonth;
            bool promoted = _devMgr.TryApplyMarketing(campaign, GameMonth, MarketingAction.Choices[2]);
            if (!promoted) campaign.MarketingOfferedMonth = -1;
            return promoted;
        }
        if (job == "personnel" && cap >= ResourceManager.TrainingFee && CorporateCashAvailable >= ResourceManager.TrainingFee &&
            CorporateTrainingEmployee() is { } employee)
            return _res.TrainEmployee(employee);
        return false;
    }

    internal long MoveCorporateCash(long amount, string company, string kind)
    {
        if (!IsCorporateSession || amount is < 1 or > 100_000_000) return 0;
        if (kind == "fund")
        {
            var studio = _competitor.Studios.Find(studio => studio.Name == company && ControlsCorporateStudio(studio));
            if (studio == null || amount > CorporateCashAvailable) return 0;
            float receiverBalance = studio.Money + amount;
            if (!float.IsFinite(receiverBalance) || (double)receiverBalance - studio.Money != amount) return 0;
            long actual = MoveCorporateCash(amount, company, "invest");
            if (actual == amount) studio.Money = receiverBalance;
            return actual;
        }
        var before = _res.Money;
        bool outgoing = kind is "invest";
        var after = outgoing ? before - amount : before + amount;
        if (!float.IsFinite(after) || Math.Abs((double)after - before) != amount || (outgoing && amount > CorporateCashAvailable))
            return 0;
        if (outgoing) return _res.SpendMoney(amount, "corporate_investment", company) ? amount : 0;
        if (kind is not ("dividend" or "recovery")) return 0;
        _res.EarnMoney(amount, kind == "dividend" ? "corporate_dividend" : "corporate_recovery", company,
            kind == "dividend" ? "cashbook.tx.subsidiary_dividend" : null);
        return amount;
    }
}

public partial class ModBridge
{
    public bool corporate_ready() => _gm?.IsCorporateSession == true;
    public long corporate_cash_available() => _gm.CorporateCashAvailable;
    public Rows corporate_employees() => _gm.CorporateEmployees();
    public Rows corporate_holdings() => _gm.CorporateHoldings();
    public VBoxContainer corporate_open(string title) => _gm.OpenCorporateDlcDesk(title);
    public void corporate_market(bool issuer) => _gm.OpenCorporateMarket(issuer);
    public Map corporate_quote(string job) => _gm.QuoteCorporateWork(job);
    public bool corporate_execute(string job, long cap) => _gm.ExecuteCorporateWork(job, cap);
    public long corporate_transfer(long amount, string company, string kind) => _gm.MoveCorporateCash(amount, company, kind);
    public void corporate_notice(string key, string title, string text, Callable pending, Callable open) =>
        _gm.QueueCorporateNotice(key, title, text, pending, open);
}
