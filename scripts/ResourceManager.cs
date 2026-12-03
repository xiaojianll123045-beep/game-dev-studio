using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// 四维资源管理器：资金、灵感、技术债务、人力时间
/// </summary>
public partial class ResourceManager : Node
{
    // ===== 资金 =====
    public float Money { get; set; } = 500000f;          // 资金¥
    public float MonthlyIncome { get; set; }              // 本月收入
    public float MonthlyExpense { get; set; }             // 本月支出
    public float TotalRevenue { get; set; }               // 累计总收入

    public double PackRevenue { get; set; }

    // ===== 灵感 =====
    internal const float MonthlyInspirationPerOfficePoint = 0.1f;
    public float Inspiration { get; set; } = 30f;         // 当前灵感
    public float MaxInspiration { get; set; } = 100f;     // 灵感上限

    // ===== 技术债务 =====
    public float TechDebt { get; set; }                   // 技术债务 0~100
    public float MaxTechDebt { get; set; } = 100f;

    // ===== 人力相关（在GameManager中计算） =====
    public int TotalEmployees { get; set; }               // 总员工数

    // ===== 开销明细 =====
    public float SalaryExpense { get; set; }              // 工资
    public float RentExpense { get; set; }                // 场地租金
    public float MarketingExpense { get; set; }           // 宣发（一次性）
    public float OutsourceExpense { get; set; }           // 外包支出
    public float MonthlyMarketingBudget { get; set; }     // 月度营销投放预算（玩家可调）
    public bool HasLegalInsurance { get; set; }           // 法务顾问（5万/年）
    public bool HasCyberInsurance { get; set; }           // 网络安全（3万/年）
    public int InsuranceExpiryMonth { get; set; }         // 保险到期月份

    // ===== 引擎收入（汇总记账用，由 TechManager.CompetitorAI 设置主引擎引擎属性） =====
    public float EngineIncome { get; set; }               // 引擎授权累计收入

    // ===== 月结算系统 =====
    internal bool MonthlyLedgerClosed { get; set; }
    // 现金总额包含资本流动；经营利润图只取经营部分。
    internal float MonthlyCapitalInflow { get; set; }
    internal float MonthlyCapitalOutflow { get; set; }
    internal float OperatingCashFlow => (MonthlyIncome - MonthlyCapitalInflow) - (MonthlyExpense - MonthlyCapitalOutflow);
    internal const int CashbookLimit = 500;
    internal sealed record CashEntry(int Day, float Amount, float Balance, string Category, string Detail, string ReasonKey = null);
    private readonly List<CashEntry> _cashbook = new();
    internal IReadOnlyList<CashEntry> Cashbook => _cashbook;
    internal int CashbookRevision { get; private set; }
    private GameManager _gm;

    internal void RestoreCashbook(IEnumerable<CashEntry> entries)
    {
        _cashbook.Clear();
        if (entries != null)
            _cashbook.AddRange(entries.Where(entry => entry != null && entry.Day > 0 && entry.Amount != 0 &&
                float.IsFinite(entry.Amount) && float.IsFinite(entry.Balance)).TakeLast(CashbookLimit));
        CashbookRevision++;
    }

    public override void _Ready()
    {
        _gm = GetNode<GameManager>("..");
        if (GlobalSettings.NewGame)
        {
            Money = GlobalSettings.StartingMoney;
            Inspiration = GlobalSettings.StartingInspiration;
            MaxInspiration = GlobalSettings.MaxInspiration;
        }
    }

    internal void SetCashDuringPlay(float value, string category = "cash_adjustment", string detail = null)
    {
        if (!float.IsFinite(value)) return;
        // These operating receipts arrive as absolute balance updates (with optional IP detail).
        if (category is "venue" or "merch_sales" or "adaptation" or "award_prize" && value > Money)
        {
            OpenMonthlyLedger();
            MonthlyIncome += value - Money;
            TotalRevenue += value - Money;
        }
        RecordCashChange(value, category, detail);
    }

    private void RecordCashChange(float value, string category, string detail = null, string reasonKey = null)
    {
        var achievements = _gm?.GetNodeOrNull<AchievementManager>("AchievementManager");
        if (Money < 1000) achievements?.OnMoneyChanged(Money);
        float delta = value - Money;
        Money = value;
        if (delta != 0 && float.IsFinite(delta) && float.IsFinite(value))
        {
            _cashbook.Add(new CashEntry(_gm?.BusinessDay ?? 1, delta, value, category, detail, reasonKey));
            if (_cashbook.Count > CashbookLimit) _cashbook.RemoveAt(0);
            CashbookRevision++;
        }
        achievements?.OnMoneyChanged(value);
    }

    public bool SpendMoney(float amount, string category) => SpendMoney(amount, category, null);

    internal bool SpendMoney(float amount, string category, string detail) => SpendMoney(amount, category, detail, null);

    internal bool SpendMoney(float amount, string category, string detail, string reasonKey)
    {
        if (!float.IsFinite(amount) || amount < 0) return false;
        if (category == "loan_payoff" && _gm != null)
        {
            if (!_gm.Loan.HasActiveLoan || amount != _gm.Loan.GetEarlyPayoff() || Money - amount < _gm.SeniorDue) return false;
            _gm.PaySeniorBills();
        }
        if (Money >= amount)
        {
            OpenMonthlyLedger();
            RecordCashChange(Money - amount, category, detail, reasonKey);
            MonthlyExpense += amount;
            switch (category)
            {
                case "buy_stock":
                case "corporate_investment":
                case "dividend":
                    MonthlyCapitalOutflow += amount;
                    break;
                case "loan_payoff":
                    MonthlyCapitalOutflow += _gm.Loan.Principal;
                    break;
                case "loan_payment" when _gm != null:
                    MonthlyCapitalOutflow += _gm.Loan.CapitalInPayment(amount);
                    break;
                case "salary": SalaryExpense += amount; break;
                case "office_move":
                case "office_room":
                case "rent": RentExpense += amount; break;
                case "project_marketing":
                case "marketing": MarketingExpense += amount; break;
                case "ongoing_marketing": MarketingExpense += amount; break;
                case "stage_planning":
                case "outsource": OutsourceExpense += amount; break;
            }
            return true;
        }
        return false;
    }

    /// <summary>
    /// 获得资金
    /// </summary>
    public void EarnMoney(float amount, string source) => EarnMoney(amount, source, null);

    internal void EarnMoney(float amount, string source, string detail) => EarnMoney(amount, source, detail, null);

    internal void EarnMoney(float amount, string source, string detail, string reasonKey)
    {
        if (!float.IsFinite(amount) || !float.IsFinite(Money + amount)) return;
        if (amount < 0) { SpendMoney(-amount, source, detail, reasonKey); return; }
        OpenMonthlyLedger();
        RecordCashChange(Money + amount, source, detail, reasonKey);
        MonthlyIncome += amount;
        // Only receipts for work, sales, or licensing count toward expansion packs.
        if (amount > 0 && source is ("game_sales" or "outsource" or "engine" or "engine_license" or
            "software" or "voice_license" or "server_hosting" or "liveops" or "skin_dlc" or "publishing_royalty" or
            "bundle" or "collab" or "collector" or "deluxe" or "education" or "mod_workshop" or "movie_rights" or
            "ost" or "strategy_guide" or "subscription" or "textbook" or "emergency_contract"))
            PackRevenue += amount;
        if (source is not ("loan" or "ipo" or "acquisition" or "stock" or "office_resale" or "corporate_dividend" or "corporate_recovery")) TotalRevenue += amount;

        switch (source)
        {
            case "loan":
            case "ipo":
            case "acquisition":
            case "stock":
            case "office_resale":
            case "corporate_dividend":
            case "corporate_recovery":
                MonthlyCapitalInflow += amount;
                break;
            case "engine": EngineIncome += amount; break;
        }
    }

    internal void EarnEngineRevenue(GameEngine engine, float amount)
    {
        if (amount <= 0) return;
        EarnMoney(amount, "engine", engine.Name);
        engine.MonthlyRevenue += amount;
        engine.TotalRevenue += amount;
    }

    // 保留刚结算的统计供财务面板读取；下一笔收支（或下次月结）再翻页。
    internal void CloseMonthlyLedger() => MonthlyLedgerClosed = true;

    internal void OpenMonthlyLedger()
    {
        if (!MonthlyLedgerClosed) return;
        MonthlyIncome = MonthlyExpense = 0;
        MonthlyCapitalInflow = MonthlyCapitalOutflow = 0;
        SalaryExpense = RentExpense = MarketingExpense = OutsourceExpense = 0;
        MonthlyLedgerClosed = false;
    }

    /// <summary>
    /// 消耗灵感
    /// </summary>
    public bool SpendInspiration(float amount)
    {
        if (Inspiration >= amount)
        {
            Inspiration -= amount;
            return true;
        }
        return false;
    }

    /// <summary>
    /// 获得灵感（上限100）
    /// </summary>
    public void GainInspiration(float amount)
    {
        Inspiration = Mathf.Min(MaxInspiration, Inspiration + amount);
    }

    /// <summary>
    /// 增加技术债务
    /// </summary>
    public void AddTechDebt(float amount)
    {
        TechDebt = Mathf.Min(MaxTechDebt, TechDebt + amount);
    }

    /// <summary>
    /// 减少技术债务
    /// </summary>
    public void ReduceTechDebt(float amount)
    {
        TechDebt = Mathf.Max(0, TechDebt - amount);
    }

    /// <summary>
    /// 月度结算
    /// </summary>
    public void MonthEndSettle()
    {
        // Once per company month, regardless of the number of teams or open windows.
        int inspirationPoints = Services.RoomManager.FurniturePoints(OfficeEffect.Inspiration);
        if (inspirationPoints > 0) GainInspiration(inspirationPoints * MonthlyInspirationPerOfficePoint);

        // ── 月度营销投放：每¥1万 ≈ 获取玩家选择的粉丝量 ──
        if (MonthlyMarketingBudget > 0 && SpendMoney(MonthlyMarketingBudget, "ongoing_marketing"))
        {
            var fanMgr = _gm.GetNodeOrNull<FanManager>("FanManager");
            var devMgr = _gm.GetNodeOrNull<GameDevManager>("GameDevManager");
            if (fanMgr != null)
            {
                // ── 边际效应递减：粉丝越多，获取新粉成本越高 ──
                float costPerFan = 500f * (1f + fanMgr.TotalFans / 500000f);
                int fansGained = (int)(MonthlyMarketingBudget / costPerFan);
                fanMgr.ChangeFans(casual: fansGained);
            }
            if (devMgr != null)
            {
                // 老游戏年轻化最多延长12个月
                foreach (var project in devMgr.Projects) project.ApplyOngoingMarketing();
            }
        }

        // ── 保险到期前1个月Toast提醒 ──
        if (InsuranceExpiryMonth > 0)
        {
            int monthsLeft = InsuranceExpiryMonth - _gm.GameMonth;
            if (monthsLeft == 1 && (HasLegalInsurance || HasCyberInsurance))
            {
                string coverage = HasLegalInsurance && HasCyberInsurance ? Loc.Tr("interface.insurance.both") :
                    HasLegalInsurance ? Loc.Tr("interface.insurance.legal") : Loc.Tr("interface.insurance.cyber");
                _gm.ShowToast(Loc.Tr("interface.insurance.warning"), Loc.TrF("interface.insurance.renew", coverage), new Color(0.9f, 0.6f, 0.2f), 4f);
            }
        }

        // ── 保险续费检查 ──
        if (_gm.GameMonth > InsuranceExpiryMonth)
        {
            if (HasLegalInsurance || HasCyberInsurance)
                _gm.ShowToast(Loc.Tr("interface.insurance.expired"), Loc.Tr("interface.insurance.lapsed"), new Color(0.9f, 0.3f, 0.2f), 5f);
            HasLegalInsurance = false;
            HasCyberInsurance = false;
        }
    }

    // ══════════════════ 保险订阅 ══════════════════
    public bool BuyLegalInsurance()
    {
        if (HasLegalInsurance) return false;
        if (SpendMoney(50000, "insurance")) { HasLegalInsurance = true; InsuranceExpiryMonth = _gm.GameMonth + 12; return true; }
        return false;
    }
    public bool BuyCyberInsurance()
    {
        if (HasCyberInsurance) return false;
        if (SpendMoney(30000, "insurance")) { HasCyberInsurance = true; InsuranceExpiryMonth = _gm.GameMonth + 12; return true; }
        return false;
    }

    // ══════════════════ 引擎生态投资 ══════════════════
    public bool HostTechSummit(GameEngine engine)
    {
        if (!SpendMoney(200000, "engine_eco")) return false;
        engine.Reputation = Mathf.Min(100, engine.Reputation + 12);
        // 吸引 AI 工作室购买
        var compAI = _gm.GetNodeOrNull<CompetitorAI>("CompetitorAI");
        if (compAI != null)
        {
            int newLicenses = 5 + Random.Shared.Next(6);
            engine.LicenseCount += newLicenses;
            Services.AchievementManager?.TrackLicense(engine, newLicenses);
            _gm.ShowToast(Loc.Tr("interface.investment.summit"), Loc.TrF("interface.investment.summit_result", newLicenses), new Color(0.3f, 0.6f, 0.9f));
        }
        return true;
    }

    public bool FundIndieGame(GameEngine engine)
    {
        if (!SpendMoney(100000, "engine_eco")) return false;
        var compAI = _gm.GetNodeOrNull<CompetitorAI>("CompetitorAI");
        if (compAI != null)
        {
            var pool = compAI.Studios.Where(s => !s.IsAcquired).ToList();
            if (pool.Count > 0)
            {
                var studio = pool[Random.Shared.Next(pool.Count)];
                studio.Money += 500000; // 注资
                studio.FundedByPlayer = true;
                studio.FundedMonth = _gm.GameMonth;
                engine.LicenseCount++;
                Services.AchievementManager?.TrackLicense(engine, 1);
                _gm.ShowToast(Loc.Tr("interface.investment.fund"), Loc.TrF("interface.investment.grant", studio.Name, 500000), new Color(0.5f, 0.7f, 0.3f));
            }
        }
        return true;
    }

    // ══════════════════ 员工培训团建 ══════════════════
    public const int TrainingFee = 30000;

    public bool TrainEmployee(Employee emp, bool allSkills = false)
    {
        if (emp == null || !emp.CanTrain(_gm.GameMonth) || !Services.EmployeeManager.Employees.Contains(emp) ||
            !SpendMoney(TrainingFee, "training")) return false;
        if (allSkills)
        {
            foreach (var skill in emp.Skills.Keys.ToArray()) emp.AddExp(skill, 30, true);
        }
        else if (emp.Skills.Count > 0)
        {
            var topSkill = emp.Skills.OrderByDescending(kv => kv.Value.Level).First();
            emp.AddExp(topSkill.Key, 30, true);
        }
        emp.Fatigue = Mathf.Max(0, emp.Fatigue - 10);
        emp.Satisfaction = Mathf.Min(100, emp.Satisfaction + 5);
        emp.TrainingLeaveMonths = 1;
        emp.TrainingReturnDay = _gm.NextTrainingReturnDay();
        emp.TrainingRoll = (int)GD.Randi();
        emp.LastTrainAbsoluteMonth = _gm.GameMonth + _gm.GameYear * 12;
        return true;
    }

    public bool TeamBuilding(Team team)
    {
        if (!SpendMoney(20000, "teambuilding")) return false;
        foreach (var emp in team.Members)
        {
            emp.Fatigue = Mathf.Max(0, emp.Fatigue - 20);
            emp.Satisfaction = Mathf.Min(100, emp.Satisfaction + 10);
        }
        return true;
    }

    // ══════════════════ 生态投资反馈 ══════════════════
    public void ShowEcoSuccess(string studioName, string gameName, float score)
    {
        var engine = _gm.Engines.Count > 0 ? _gm.Engines[0] : null;
        if (engine != null)
        {
            engine.Reputation = Mathf.Min(100, engine.Reputation + 5);
            engine.LicenseCount += 3;
            Services.AchievementManager?.TrackLicense(engine, 3);
        }
        _gm.ShowToast(Loc.Tr("interface.investment.hit"), Loc.TrF("interface.investment.hit_result", studioName, gameName, score), new Color(0.3f, 0.8f, 0.5f), 6f);
    }
    public void ShowEcoFailure(string studioName)
    {
        var engine = _gm.Engines.Count > 0 ? _gm.Engines[0] : null;
        if (engine != null) engine.Reputation = Mathf.Max(10, engine.Reputation - 2);
        _gm.ShowToast(Loc.Tr("interface.investment.loss"), Loc.TrF("interface.investment.loss_result", studioName), new Color(0.8f, 0.4f, 0.3f), 5f);
    }
}
