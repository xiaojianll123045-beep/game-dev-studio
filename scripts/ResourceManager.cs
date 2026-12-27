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
    private float _money = 500000f;
    private OpeningAmount? _wallet;
    internal string ExactCash { get; private set; }
    internal string DisplayCash => ExactCash == null ? Money.ToString("N0") : GroupExactCash(ExactCash);
    // Exact wallets keep every decimal place; group the digits the same way as the N0 view.
    private static string GroupExactCash(string exact)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        if (!decimal.TryParse(exact, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint, invariant, out var value))
            return exact;
        int dot = exact.IndexOf('.');
        int places = dot < 0 ? 0 : exact.Length - dot - 1;
        return value.ToString("N" + places);
    }
    public float Money {
        get => _money;
        set { _money = value; if (_wallet.HasValue) RestoreOpeningWallet(OpeningAmount.FromFloat(value)); }
    }
    internal void RestoreOpeningWallet(OpeningAmount? amount)
    {
        _wallet = amount;
        ExactCash = amount?.ToString();
        if (amount.HasValue) _money = amount.Value.Projection;
    }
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
    internal int LegalInsuranceExpiryMonth { get; set; }
    internal int CyberInsuranceExpiryMonth { get; set; }
    public int InsuranceExpiryMonth
    {
        get => Math.Max(LegalInsuranceExpiryMonth, CyberInsuranceExpiryMonth);
        set => LegalInsuranceExpiryMonth = CyberInsuranceExpiryMonth = value;
    }

    // ===== 引擎收入（汇总记账用，由 TechManager.CompetitorAI 设置主引擎引擎属性） =====
    public float EngineIncome { get; set; }               // 引擎授权累计收入

    // ===== 月结算系统 =====
    internal bool MonthlyLedgerClosed { get; set; }
    // 现金总额包含资本流动；经营利润图只取经营部分。
    internal float MonthlyCapitalInflow { get; set; }
    internal float MonthlyCapitalOutflow { get; set; }
    internal float OperatingCashFlow => (MonthlyIncome - MonthlyCapitalInflow) - (MonthlyExpense - MonthlyCapitalOutflow);
    internal const int CashbookLimit = 500;
    internal sealed record CashEntry(int Day, float Amount, float Balance, string Category, string Detail, string ReasonKey = null, int? AccountingMonth = null, string ExactBalance = null)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public LoanSystem.Installment BankPayment { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public decimal? ExactPosting { get; init; }
        internal double EnjoinableShare { get; init; }
        internal double OperatingShare { get; init; } = 1;
    }
    private readonly List<CashEntry> _cashbook = new();
    internal IReadOnlyList<CashEntry> Cashbook => _cashbook;
    internal int CashbookRevision { get; private set; }
    private GameManager _gm;

    internal void RestoreCashbook(IEnumerable<CashEntry> entries)
    {
        _cashbook.Clear();
        RestoreAnnualCash(null);
        if (entries != null)
            _cashbook.AddRange(entries.Where(entry => entry != null && entry.Day > 0 && (entry.Amount != 0 || IsResearchFundingMemo(entry)) &&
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

    internal void AddCashDuringPlay(float amount, string category = "cash_adjustment", string detail = null)
    {
        if (!float.IsFinite(amount)) return;
        if (!_wallet.HasValue) { SetCashDuringPlay(Money + amount, category, detail); return; }
        if (amount > 0 && category is ("venue" or "merch_sales" or "adaptation" or "award_prize")) {
            OpenMonthlyLedger(); MonthlyIncome += amount; TotalRevenue += amount;
        }
        RecordCashChange(Money + amount, category, detail, posting: amount);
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

    private void RecordCashChange(float value, string category, string detail = null, string reasonKey = null, float? posting = null, LoanSystem.Installment bankPayment = null,
        OpeningAmount? exactDebit = null, double enjoinableShare = 0, double operatingShare = 1, decimal? exactPosting = null)
    {
        var achievements = _gm?.GetNodeOrNull<AchievementManager>("AchievementManager");
        if (Money < 1000) achievements?.OnMoneyChanged(Money);
        float previous = Money;
        float delta = posting ?? (value - previous);
        if (bankPayment != null) {
            var opening = _wallet ?? OpeningAmount.FromFloat(previous);
            RestoreOpeningWallet(opening.Plus(BankAmount(-bankPayment.Total)));
            value = Money;
        } else if (_wallet is { } wallet && posting is float change) {
            RestoreOpeningWallet(wallet.Plus(exactPosting.HasValue ? BankAmount(exactPosting.Value) : exactDebit?.Negated() ?? OpeningAmount.FromFloat(change)));
            value = Money;
        } else Money = value;
        if (delta != 0 && float.IsFinite(delta) && float.IsFinite(value))
        {
            var entry = new CashEntry(_gm?.BusinessDay ?? 1, delta, value, category, detail, reasonKey, _gm?.ClosingPostingMonth, ExactCash) {
                BankPayment = bankPayment, ExactPosting = exactPosting, EnjoinableShare = enjoinableShare, OperatingShare = operatingShare
            };
            RecordAnnualPosting(entry, previous);
            if (delta < 0) _gm?.RecordIndustryOperatingInvestment(category, -delta);
            else _gm?.RecordFrontierReceipt(category, reasonKey, entry.ExactBalance == null ? (double)value - previous : delta);
            _cashbook.Add(entry);
            if (_cashbook.Count > CashbookLimit) _cashbook.RemoveAt(0);
            CashbookRevision++;
        }
        achievements?.OnMoneyChanged(value);
        if (delta < 0) _gm?.CheckIndustryRescue();
    }

    internal bool CanSpendExactMoney(double amount)
    {
        if (!double.IsFinite(amount) || amount < 0 || amount > Money) return false;
        float charge = (float)amount;
        float balance = Money - charge;
        return (double)charge == amount && (_wallet is { } wallet
            ? wallet.CompareTo(OpeningAmount.FromFloat(charge)) >= 0 : (double)Money - balance == amount);
    }

    internal bool CanAffordRecruitment(long fee) => fee > 0 && (_wallet.HasValue || float.IsFinite(Money)) &&
        (_wallet ?? OpeningAmount.FromFloat(Money)).CompareTo(BankAmount(fee)) >= 0;

    internal bool SpendRecruitment(long fee)
    {
        if (!CanAffordRecruitment(fee)) return false;
        if (!_wallet.HasValue) RestoreOpeningWallet(OpeningAmount.FromFloat(Money));
        SpendOperatingMoney(fee, "recruitment", null, null, BankAmount(fee));
        return true;
    }

    internal bool SpendPatentSettlement(decimal amount)
    {
        if (amount <= 0 || AvailableForBank(amount) < amount) return false;
        if (!_wallet.HasValue) RestoreOpeningWallet(OpeningAmount.FromFloat(Money));
        SpendOperatingMoney((float)amount, "software", null, null, BankAmount(amount));
        return true;
    }

    private static OpeningAmount BankAmount(decimal value)
    {
        if (!OpeningAmount.TryRead(value.ToString(System.Globalization.CultureInfo.InvariantCulture), out var amount, true))
            throw new InvalidOperationException("Invalid bank amount");
        return amount;
    }

    internal bool PostExactCorporateCash(decimal amount, string category, string reasonKey = null, bool operatingIncome = false, string detail = null)
    {
        if (amount == 0) return true;
        if (amount < 0 && AvailableForBank(-amount) < -amount) return false;
        if (!_wallet.HasValue) RestoreOpeningWallet(OpeningAmount.FromFloat(Money));
        OpenMonthlyLedger();
        float posting = (float)amount;
        RecordCashChange(Money + posting, category, detail: detail, reasonKey: reasonKey, posting: posting, exactPosting: amount);
        if (amount < 0) MonthlyExpense -= posting;
        else if (operatingIncome)
        {
            MonthlyIncome += posting;
            TotalRevenue += posting;
            PackRevenue += posting;
        }
        else if (category is "stock" or "company_bond_draw") { MonthlyIncome += posting; MonthlyCapitalInflow += posting; }
        else MonthlyExpense -= posting;
        return true;
    }

    internal decimal AvailableForBank(decimal maximum)
    {
        var wallet = _wallet ?? OpeningAmount.FromFloat(Money);
        if (wallet.CompareTo(default) <= 0) return 0;
        if (wallet.CompareTo(BankAmount(maximum)) >= 0) return maximum;
        decimal available = decimal.Parse(wallet.ToString(), System.Globalization.CultureInfo.InvariantCulture);
        if (wallet.CompareTo(BankAmount(available)) < 0) {
            // A custom opening wallet can have more fractional digits than a decimal installment.
            byte scale = (byte)(decimal.GetBits(available)[3] >> 16);
            available -= new decimal(1, 0, 0, false, scale);
        }
        return available;
    }

    internal bool SpendBankPayment(LoanSystem.Installment payment, string category)
    {
        if (payment.Total <= 0 || AvailableForBank(payment.Total) < payment.Total) return false;
        OpenMonthlyLedger();
        float amount = (float)payment.Total;
        RecordCashChange(Money - amount, category, posting: -amount, bankPayment: payment);
        MonthlyExpense += amount;
        MonthlyCapitalOutflow += (float)payment.Capital;
        return true;
    }

    public bool SpendMoney(float amount, string category) => SpendMoney(amount, category, null);

    internal bool SpendMoney(float amount, string category, string detail) => SpendMoney(amount, category, detail, null);

    internal bool SpendMoney(float amount, string category, string detail, string reasonKey)
    {
        if (!float.IsFinite(amount) || amount < 0) return false;
        if (category == "loan_payoff" && _gm != null)
        {
            if (!_gm.Loan.HasActiveLoan || amount != _gm.Loan.GetEarlyPayoff()) return false;
            decimal required = _gm.Loan.Payoff + (decimal)(double)_gm.SeniorDue;
            if (AvailableForBank(required) < required) return false;
            _gm.PaySeniorBills();
            return SpendBankPayment(new(_gm.Loan.ExactPrincipal, _gm.Loan.Payoff - _gm.Loan.ExactPrincipal), category);
        }
        if (category == "loan_payment" && _gm != null) {
            var payment = _gm.Loan.QuoteDebitedPayment(amount);
            return payment.Total > 0 && (float)payment.Total == amount && SpendBankPayment(payment, category);
        }
        if (_wallet is { } wallet ? wallet.CompareTo(OpeningAmount.FromFloat(amount)) >= 0 : Money >= amount)
        {
            if (amount == 0) return true;
            float balance = Money - amount;
            // A rounded-away debit cannot fund a purchase or create an expense.
            if (!_wallet.HasValue && balance == Money) return false;
            SpendOperatingMoney(amount, category, detail, reasonKey);
            return true;
        }
        return false;
    }

    private void SpendOperatingMoney(float amount, string category, string detail, string reasonKey, OpeningAmount? exactDebit = null)
    {
        OpenMonthlyLedger();
        RecordCashChange(Money - amount, category, detail, reasonKey, _wallet.HasValue ? -amount : null, exactDebit: exactDebit);
        MonthlyExpense += amount;
        switch (category)
        {
            case "buy_stock":
            case "corporate_investment":
            case "dividend":
                MonthlyCapitalOutflow += amount;
                break;
            case "project_development": _gm?.RecordIndustryInvestment("product", amount); break;
            case "salary": SalaryExpense += amount; break;
            case "office_move":
            case "office_room":
            case "rent": RentExpense += amount; break;
            case "project_marketing":
            case "marketing": MarketingExpense += amount; break;
            case "ongoing_marketing": MarketingExpense += amount; break;
            case "stage_planning":
            case "playtest_rework":
            case "module_outsourcing":
            case "outsource": OutsourceExpense += amount; break;
        }
    }

    /// <summary>
    /// 获得资金
    /// </summary>
    public void EarnMoney(float amount, string source) => EarnMoney(amount, source, null);

    internal void EarnMoney(float amount, string source, string detail) => EarnMoney(amount, source, detail, null);

    internal void EarnMoney(float amount, string source, string detail, string reasonKey, double enjoinableShare = 0, double operatingShare = 1)
    {
        if (amount == 0 || !float.IsFinite(amount) || (!_wallet.HasValue && !float.IsFinite(Money + amount))) return;
        if (amount < 0) { SpendMoney(-amount, source, detail, reasonKey); return; }
        if (source == "loan" && !_wallet.HasValue) RestoreOpeningWallet(OpeningAmount.FromFloat(Money));
        OpenMonthlyLedger();
        RecordCashChange(Money + amount, source, detail, reasonKey, _wallet.HasValue ? amount : null, enjoinableShare: enjoinableShare, operatingShare: operatingShare);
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

        int month = _gm.GameMonth;
        bool legalWarning = HasLegalInsurance && LegalInsuranceExpiryMonth == month + 1;
        bool cyberWarning = HasCyberInsurance && CyberInsuranceExpiryMonth == month + 1;
        if (legalWarning || cyberWarning)
        {
            string coverage = Loc.Tr(legalWarning && cyberWarning ? "interface.insurance.both" :
                legalWarning ? "interface.insurance.legal" : "interface.insurance.cyber");
            _gm.ShowToast(Loc.Tr("interface.insurance.warning"), Loc.TrF("interface.insurance.renew", coverage), new Color(0.9f, 0.6f, 0.2f), 4f);
        }

        bool legalExpired = HasLegalInsurance && month > LegalInsuranceExpiryMonth;
        bool cyberExpired = HasCyberInsurance && month > CyberInsuranceExpiryMonth;
        if (legalExpired) HasLegalInsurance = false;
        if (cyberExpired) HasCyberInsurance = false;
        if (legalExpired || cyberExpired)
            _gm.ShowToast(Loc.Tr("interface.insurance.expired"), Loc.Tr("interface.insurance.lapsed"), new Color(0.9f, 0.3f, 0.2f), 5f);
    }

    // ══════════════════ 保险订阅 ══════════════════
    public bool BuyLegalInsurance()
    {
        if (HasLegalInsurance) return false;
        if (SpendMoney(50000, "insurance")) { HasLegalInsurance = true; LegalInsuranceExpiryMonth = _gm.GameMonth + 12; return true; }
        return false;
    }
    public bool BuyCyberInsurance()
    {
        if (HasCyberInsurance) return false;
        if (SpendMoney(30000, "insurance")) { HasCyberInsurance = true; CyberInsuranceExpiryMonth = _gm.GameMonth + 12; return true; }
        return false;
    }

    // ══════════════════ 引擎生态投资 ══════════════════
    public bool HostTechSummit(GameEngine engine)
    {
        if (engine == null || !_gm.Engines.Contains(engine) || !engine.AvailableForNewProjects ||
            !SpendMoney(200000, "engine_eco")) return false;
        engine.Reputation = Mathf.Min(100, engine.Reputation + 12);
        return true;
    }

    public bool FundIndieGame(GameEngine engine)
    {
        if (_gm.HasIndustryCampaign)
            return _gm.TryFundIndustryIndie(engine, Services.GameDevManager.OfferSponsoredPublishing);
        const int grant = 100000;
        var pool = _gm.GetNodeOrNull<CompetitorAI>("CompetitorAI")?.Studios.Where(s => s.IsOperating).ToList();
        if (pool == null || pool.Count == 0 || !SpendMoney(grant, "engine_eco")) return false;
        var studio = pool[IndustryReplay.For("resources").Next(pool.Count)];
        studio.PostCash(grant, StudioCashKind.Grant, "player-indie-fund");
        studio.FundedByPlayer = true;
        studio.FundedMonth = _gm.GameMonth;
        _gm.GetNodeOrNull<CompetitorAI>("CompetitorAI")?.SignEngineLicense(studio, _gm.Engines.IndexOf(engine), _gm.GameMonth);
        _gm.ShowToast(Loc.Tr("interface.investment.fund"), Loc.TrF("interface.investment.grant", studio.Name, grant), new Color(0.5f, 0.7f, 0.3f));
        return true;
    }

    // ══════════════════ 员工培训团建 ══════════════════
    public const int TrainingFee = 30000;

    public bool TrainEmployee(Employee emp, bool allSkills = false) =>
        emp != null && TrainEmployee(emp, OwnTrainingAbility(emp), serviceAgreement: false);

    internal bool TrainEmployee(Employee emp, TalentAbility specialty, bool serviceAgreement)
    {
        var quote = PreviewTraining(emp, specialty, serviceAgreement);
        if (!quote.Available || !SpendMoney(quote.Fee, "training")) return false;
        emp.SelectedTrainingSkill = null;
        emp.Hr.TrainingAbility = (int)specialty;
        emp.TrainingWithService = serviceAgreement && !emp.IsFounder;
        if (emp.TrainingWithService)
        {
            emp.TrainingRepaymentAmount = TrainingFee;
            emp.TrainingServiceUntilMonth = _gm.GameMonth + 1 + StaffPolicy.Current.TrainingServiceMonths;
        }
        emp.Fatigue = Mathf.Max(0, emp.Fatigue - 10);
        emp.Satisfaction = Mathf.Min(100, emp.Satisfaction + 5);
        emp.TrainingLeaveMonths = 1;
        emp.TrainingReturnDay = _gm.NextTrainingReturnDay();
        emp.TrainingRoll = IndustryReplay.For("training").Next(int.MinValue, int.MaxValue);
        emp.LastTrainAbsoluteMonth = _gm.GameMonth + _gm.GameYear * 12;
        return true;
    }

    internal const int TeamBuildingCost = 20000;

    internal Employee[] EligibleTeamBuildingStaff(Team team)
    {
        int month = _gm.GameMonth;
        int cooldown = StaffPolicy.Current.TeamBuildingCooldownMonths;
        if (team is { LastTeamBuildingMonth: >= 0 } && month < team.LastTeamBuildingMonth + cooldown) return [];
        var active = Services.EmployeeManager.Employees;
        return (team?.Members ?? active).Where(e => active.Contains(e) &&
            (e.LastTeamBuildingMonth < 0 || month >= e.LastTeamBuildingMonth + cooldown)).Distinct().ToArray();
    }

    internal long QuoteTeamBuilding(Team team) => (long)StaffPolicy.Current.TeamBuildingPricePerEmployee * EligibleTeamBuildingStaff(team).Length;

    public bool TeamBuilding(Team team)
    {
        Employee[] participants = EligibleTeamBuildingStaff(team);
        long cost = (long)StaffPolicy.Current.TeamBuildingPricePerEmployee * participants.Length;
        if (cost == 0 || !SpendMoney(cost, "teambuilding")) return false;
        foreach (var member in participants) member.LastTeamBuildingMonth = _gm.GameMonth;
        if (team != null) team.LastTeamBuildingMonth = _gm.GameMonth;
        ApplyTeamBuildingEffects(participants);
        return true;
    }

    private static void ApplyTeamBuildingEffects(IEnumerable<Employee> participants)
    {
        foreach (var emp in participants)
        {
            emp.Fatigue = Mathf.Max(0, emp.Fatigue - 20);
            emp.Satisfaction = Mathf.Min(100, emp.Satisfaction + 10);
        }
    }

    // ══════════════════ 生态投资反馈 ══════════════════
    public void ShowEcoSuccess(string studioName, string gameName, float score)
    {
        var engine = _gm.Engines.Count > 0 ? _gm.Engines[0] : null;
        if (engine != null)
        {
            engine.Reputation = Mathf.Min(100, engine.Reputation + 5);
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
