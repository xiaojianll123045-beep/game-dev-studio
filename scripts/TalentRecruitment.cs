using Godot;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    private const int TalentPageSize = 20;

    internal static int CandidateScore(Employee employee) => employee.Skills.Values.Sum(skill => skill.Level);

    internal static string TalentT(string zh, string en) => Loc.UiText(zh, en);

    internal static string TalentRosterName(Employee employee) => TalentRosterName(employee, true);

    private static string TalentRosterName(Employee employee, bool includePayBand)
    {
        string rank = Employee.TalentRankCode(employee.CurrentTalentRank);
        string name = includePayBand ? employee.DisplayName : Loc.DisplayName(employee.Name);
        return (employee.IsZeroTalent ? "✦ " : "") + (rank.Length > 0 ? $"[{rank}] {name}" : name);
    }

    internal const string PayBadgeArt = "res://assets/icons/matched-pay.svg";
    private static Label AddPayBadge(VBoxContainer parent, string text, bool dark)
    {
        var row = new HBoxContainer { Name = "MatchedPayBadge" };
        row.AddThemeConstantOverride("separation", 7);
        parent.AddChild(row);
        row.AddChild(new TextureRect { Texture = GD.Load<Texture2D>(PayBadgeArt),
            CustomMinimumSize = new(30, 30), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore });
        var label = WorkspaceUi.Text(text, 14, dark ? DeskGold : DeskInk);
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(label);
        return label;
    }

    private string SaveTalentDraft() => "{\"luck\":" + _empMgr.TalentLuck + ",\"candidates\":[" +
        string.Join(",", _empMgr.PendingTalent.Select(SerializeEmp)) + "]}";

    private static (int luck, Employee[] candidates) ReadTalentDraft(System.Text.Json.JsonElement root)
    {
        if (!root.TryGetProperty("talentDraft", out var draft)) return (0, System.Array.Empty<Employee>());
        int luck = draft.GetProperty("luck").GetInt32();
        var rows = draft.GetProperty("candidates");
        if (luck is < 0 or > EmployeeManager.MaxTalentLuck || rows.GetArrayLength() > EmployeeManager.BulkTalentDrawCount) throw new System.Text.Json.JsonException("Invalid talent draft");
        var candidates = rows.EnumerateArray().Select(DeserializeEmp).ToArray();
        if (candidates.Any(e => e.TalentRank is < 1 or > 4 || string.IsNullOrWhiteSpace(e.Name)))
            throw new System.Text.Json.JsonException("Invalid talent candidate");
        foreach (var employee in candidates.Where(e => e.ImportedFiveLevelSkills))
        {
            var job = employee.Profession;
            int top = employee.IsZeroTalent ? 10 : Employee.SpecialtyRange(employee.TalentRank).Max;
            foreach (var skill in Employee.CareerSkills)
                employee.SetSkill(skill, skill == job ? top : System.Math.Min(employee.GetSkillLevel(skill), top - 2));
        }
        return (luck, candidates);
    }

    internal Button MakeTalentEntryButton()
    {
        var button = MkPButton(TalentT("员工抽卡", "Talent draw"), 140, 32);
        button.Name = "OpenTalentDraw";
        button.Pressed += ShowRecruitPanel;
        return button;
    }

    private void ShowRecruitPanel()
    {
        var panel = MakePanel(TalentT("员工抽卡", "Talent draw"));
        SetupEmpSelectAllKeys(panel, null);
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var page = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        page.AddThemeConstantOverride("separation", 9);
        scroll.AddChild(page);
        AddWindowGuide(page, "recruit");

        Label Line(VBoxContainer host, string text, int size, Color color)
        {
            var label = MkPLabel(text, size, color);
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            host.AddChild(label);
            return label;
        }

        int price = EmployeeManager.TalentDrawPrice;
        Line(page, TalentT("人才招募", "Talent recruitment"), 21, DeskInk);
        Line(page, TalentT("抽取后按技能总等级从高到低排列。可以逐人签约、放弃，或一键拒绝剩余候选人。抽取使用公司资金，签约后每月发薪。",
            "Candidates are ranked by total skill levels. Sign or pass individually, or reject everyone still pending. The studio pays for draws and pays salaries after signing."), 14, DeskMuted);
        var odds = Line(page, "", 15, DeskInk);
        decimal ssrStep = EmployeeManager.TalentRankPercent(3, 1) - EmployeeManager.TalentRankPercent(3, 0);
        decimal urStep = EmployeeManager.TalentRankPercent(4, 1) - EmployeeManager.TalentRankPercent(4, 0);
        Line(page, TalentT($"每放弃一人，SSR 增加 {ssrStep:0.#####} 个百分点，UR 增加 {urStep:0.#####} 个百分点。最多积累 {EmployeeManager.MaxTalentLuck} 次，签约一人后归零。",
             Loc.InlineFormat($"Each pass adds {ssrStep:0.#####} percentage points to SSR and {urStep:0.#####} to UR, up to {EmployeeManager.MaxTalentLuck} passes. Signing a candidate resets luck.")), 14, DeskMuted);
        Line(page, TalentT("零号每抽独立出现", "Zero has an independent chance on every draw") + $"  {100m / EmployeeManager.ZeroTalentDenominator:0.###}%  (1/{EmployeeManager.ZeroTalentDenominator:N0})", 14, DeskTeal);
        Line(page, TalentT("月薪", "Monthly salary") + "   ¥10,000 – ¥25,000", 14, DeskMuted);
        AddPayBadge(page, Loc.Tr("recruit.pay_odds"), false);
        var balance = Line(page, "", 15, DeskInk);
        var actionRow = new HFlowContainer();
        page.AddChild(actionRow);
        Button ActionButton(Control host, string name, string text, Color bg, int width)
        {
            var b = MkPButton(text, width, 37);
            b.Name = name;
            BusinessButtonColors(b, bg, Colors.White);
            b.AddThemeStyleboxOverride("disabled", BusinessSurface(new Color("e2e5df"), 9, 5));
            b.AddThemeColorOverride("font_disabled_color", DeskMuted);
            host.AddChild(b);
            return b;
        }
        var draw = ActionButton(actionRow, "DrawTalent", TalentT($"单抽  ·  ¥{price:N0}", Loc.InlineFormat($"Draw one  ·  ¥{price:N0}")), DeskTeal, 150);
        var ten = ActionButton(actionRow, "DrawTenTalent", TalentT($"十连抽  ·  ¥{10 * price:N0}", Loc.InlineFormat($"Draw ten  ·  ¥{10 * price:N0}")), new Color("805829"), 160);
        int bulkCount = EmployeeManager.BulkTalentDrawCount;
        var bulk = ActionButton(actionRow, "DrawBulkTalent", TalentT($"{bulkCount} 连抽  ·  ¥{bulkCount * price:N0}",
            Loc.InlineFormat($"Draw {bulkCount:N0}  ·  ¥{bulkCount * price:N0}")), new Color("805829"), 196);
        bulk.TooltipText = TalentT("抽取后按评分排序，可以分页查看或一键拒绝。", "Review candidates by score, one page at a time, or reject the entire remaining batch.");
        var buildSeat = ActionButton(actionRow, "BuildWorkstation", TalentT("去摆工位", "Place a workstation"), DeskTeal, 148);
        buildSeat.Pressed += OpenOfficeBuilder;
        var notice = Line(page, "", 14, DeskMuted);
        var decisionActions = new HFlowContainer { Name = "TalentDecisionActions" };
        page.AddChild(decisionActions);
        var reject = ActionButton(decisionActions, "RejectAllCandidates", TalentT("一键拒绝", "Reject all"), DeskSlate, 132);
        reject.TooltipText = TalentT("拒绝所有未决定的候选人，抽取费用不退还。", "Reject all pending candidates without refunding draw fees.");
        var previous = ActionButton(decisionActions, "TalentPreviousPage", TalentT("上一页", "Previous"), DeskTeal, 92);
        var pageLabel = MkPLabel("", 14, DeskInk);
        pageLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        decisionActions.AddChild(pageLabel);
        var next = ActionButton(decisionActions, "TalentNextPage", TalentT("下一页", "Next"), DeskTeal, 92);
        var skillSort = new OptionButton { Name = "CareerSkillSort", FitToLongestItem = true };
        StyleBusinessPicker(skillSort); skillSort.AddItem(Loc.Tr("career.total"), 0);
        foreach (var skill in Employee.CareerSkills) skillSort.AddItem(skill.Name(), (int)skill + 1);
        decisionActions.AddChild(skillSort);
        int pageIndex = 0;
        var parent = new VBoxContainer { Name = "TalentReveal", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        page.AddChild(parent);
        bool playing = false;
        string decisionFeedback = "";
        bool Alive() => GodotObject.IsInstanceValid(panel) && !panel.IsQueuedForDeletion() && panel.IsInsideTree();
        bool Active() => Alive() && IsTopManagementPanel(panel);
        void ClearReveal()
        {
            foreach (var child in parent.GetChildren()) { parent.RemoveChild(child); child.QueueFree(); }
        }
        void Refresh()
        {
            int free = _roomMgr.FreeWorkstations;
            buildSeat.Visible = free == 0 && !playing;
            int luck = _empMgr.TalentLuck;
            balance.Text = TalentT($"公司资金  ¥{_res.Money:N0}     空工位  {free}/{_roomMgr.TotalCapacity}",
                Loc.InlineFormat($"Studio funds  ¥{_res.Money:N0}     Open seats  {free}/{_roomMgr.TotalCapacity}"));
            odds.Text = TalentT($"下次抽取 · 运气 {luck}/{EmployeeManager.MaxTalentLuck}", Loc.InlineFormat($"Next draw · Luck {luck}/{EmployeeManager.MaxTalentLuck}")) + "\n" + string.Join("    ",
                Enumerable.Range(1,4).Select(i => $"{Employee.TalentRankCode(i)}  {EmployeeManager.TalentRankPercent(i,luck):0.#####}%"));
            draw.Disabled = playing || _empMgr.TalentAvailability(1) != EmployeeManager.DrawStatus.Ready;
            ten.Disabled = playing || _empMgr.TalentAvailability(10) != EmployeeManager.DrawStatus.Ready;
            bulk.Disabled = playing || _empMgr.TalentAvailability(bulkCount) != EmployeeManager.DrawStatus.Ready;
            decisionActions.Visible = !playing && _empMgr.PendingTalent.Count > 0;
            if (decisionFeedback.Length > 0) notice.Text = decisionFeedback;
            else if (playing) notice.Text = TalentT("正在揭晓候选人。关闭后可回来处理。", "Revealing candidates. You can return to review them.");
            else if (_empMgr.PendingTalent.Count > 0) notice.Text = TalentT($"待决定 {_empMgr.PendingTalent.Count} 人", Loc.InlineFormat($"Pending decisions: {_empMgr.PendingTalent.Count}"));
            else if (_res.Money < price) notice.Text = TalentT("公司资金不足。", "Insufficient company funds.");
            else notice.Text = "";
            if (free == 0 && !playing)
                notice.Text += (notice.Text.Length == 0 ? "" : "\n") + Loc.Tr("office.seats_full");
            notice.Visible = notice.Text.Length > 0;
        }
        void ShowDecisions(string feedback = "")
        {
            decisionFeedback = feedback;
            ClearReveal();
            var candidates = _empMgr.PendingTalent.Select(employee => (Employee: employee, Score: CandidateScore(employee)))
                .OrderByDescending(candidate => skillSort.Selected == 0 ? candidate.Score : candidate.Employee.GetSkillLevel((SkillType)(skillSort.GetSelectedId() - 1)))
                .ThenByDescending(candidate => candidate.Score)
                .ThenByDescending(candidate => candidate.Employee.IsZeroTalent)
                .ThenByDescending(candidate => candidate.Employee.TalentRank)
                .ThenBy(candidate => candidate.Employee.Id).ToArray();
            int pages = System.Math.Max(1, (candidates.Length + TalentPageSize - 1) / TalentPageSize);
            pageIndex = System.Math.Clamp(pageIndex, 0, pages - 1);
            previous.Visible = next.Visible = pageLabel.Visible = pages > 1;
            previous.Disabled = pageIndex == 0;
            next.Disabled = pageIndex == pages - 1;
            pageLabel.Text = $"{pageIndex + 1} / {pages}";
            foreach (var (employee, score) in candidates.Skip(pageIndex * TalentPageSize).Take(TalentPageSize))
            {
                var card = new PanelContainer { Name = "Candidate_" + employee.Id, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                card.AddThemeStyleboxOverride("panel", BusinessSurface(DeskInk, 12, 9));
                parent.AddChild(card);
                var body = new VBoxContainer(); card.AddChild(body);
                Line(body, TalentRosterName(employee, false), 18, employee.IsZeroTalent ? DeskGold : DeskPaper);
                var rating = Line(body, TalentT($"评分 {score}", Loc.InlineFormat($"Score {score}")), 14, DeskMint);
                rating.Name = "CandidateScore";
                rating.TooltipText = TalentT("评分等于该候选人的技能等级总和。", "Score is the sum of this candidate's skill levels.");
                Line(body, CareerAgeLine(employee, GameMonth), 14, DeskMint);
                Line(body, $"{employee.JobTitle}   ·   {GetEmployeeTraitName(employee)}", 15, DeskPaper);
                Line(body, TalentT($"月薪 ¥{employee.Salary:N0}", Loc.InlineFormat($"Monthly salary ¥{employee.Salary:N0}")), 14, DeskMint);
                if (employee.MatchedPayRank > 0) AddPayBadge(body, Employee.MatchedPayLabel(employee.MatchedPayRank), true);
                SkillTiles(body, employee, dark: true);
                var buttons = new HFlowContainer(); body.AddChild(buttons);
                var sign = ActionButton(buttons, "SignCandidate", TalentT("签约入职", "Sign candidate"), DeskTeal, 126);
                sign.Disabled = _roomMgr.FreeWorkstations == 0;
                sign.Pressed += () => {
                    if (!Active() || playing) return;
                    var status = _empMgr.SignCandidate(employee);
                    if (!Alive()) return;
                    if (status == EmployeeManager.DrawStatus.Ready)
                    {
                        RefreshRosterWindows();
                        ShowDecisions(TalentT($"已签约 {employee.DisplayName} · 运气归零", Loc.InlineFormat($"Signed {employee.DisplayName} · luck reset")));
                    }
                    else ShowDecisions(status == EmployeeManager.DrawStatus.Full ? Loc.Tr("office.seats_full") : TalentT("签约未完成。", "Signing did not complete."));
                };
                var pass = ActionButton(buttons, "PassCandidate", TalentT("放弃候选人", "Pass candidate"), DeskSlate, 122);
                pass.Pressed += () => {
                    if (Active() && !playing && _empMgr.PassCandidate(employee)) ShowDecisions(TalentT($"已放弃 {employee.DisplayName} · 运气 {_empMgr.TalentLuck}/{EmployeeManager.MaxTalentLuck}", Loc.InlineFormat($"Passed on {employee.DisplayName} · luck {_empMgr.TalentLuck}/{EmployeeManager.MaxTalentLuck}")));
                };
            }
            Refresh();
        }
        void StartDraw(int count)
        {
            if (playing || !Active() || _empMgr.TalentAvailability(count) != EmployeeManager.DrawStatus.Ready) return;
            playing = true;
            var state = _empMgr.DrawCandidates(count, out var candidates);
            if (!Alive()) return;
            if (state != EmployeeManager.DrawStatus.Ready) { playing = false; Refresh(); return; }
            pageIndex = 0;
            decisionFeedback = "";
            ClearReveal(); Refresh();
            void Finish()
            {
                if (!Alive() || !playing) return;
                playing = false;
                ShowDecisions();
                if (decisionActions.Visible) scroll.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, decisionActions);
            }
            if (count == 1) TalentReel.Play(parent, candidates[0], Finish);
            else TalentBatchReel.Play(parent, candidates, Finish);
        }
        skillSort.ItemSelected += _ => { pageIndex = 0; ShowDecisions(); };
        draw.Pressed += () => StartDraw(1);
        ten.Pressed += () => StartDraw(10);
        bulk.Pressed += () => StartDraw(bulkCount);
        reject.Pressed += () => {
            if (!Active() || playing) return;
            int count = _empMgr.PassAllCandidates();
            if (count == 0) return;
            ShowDecisions(TalentT($"已拒绝 {count:N0} 位候选人 · 运气 {_empMgr.TalentLuck}/{EmployeeManager.MaxTalentLuck}",
                Loc.InlineFormat($"Rejected {count:N0} candidates · luck {_empMgr.TalentLuck}/{EmployeeManager.MaxTalentLuck}")));
        };
        previous.Pressed += () => { if (Active() && !playing) { pageIndex--; ShowDecisions(); } };
        next.Pressed += () => { if (Active() && !playing) { pageIndex++; ShowDecisions(); } };
        panel.PresentationChanged += () => {
            if (!playing || panel.IsMinimized || !Alive()) return;
            playing = false;
            ShowDecisions();
            if (decisionActions.Visible) scroll.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, decisionActions);
        };
        var last = (_res.Money, _empMgr.Employees.Count, _roomMgr.TotalCapacity, _empMgr.PendingTalent.Count);
        var timer = new Timer { WaitTime = 0.25 };
        panel.AddChild(timer);
        timer.Timeout += () => {
            var now = (_res.Money, _empMgr.Employees.Count, _roomMgr.TotalCapacity, _empMgr.PendingTalent.Count);
            if (now == last || !Active()) return;
            bool reviewChanged = now.Item4 != last.Item4 || now.Item4 > 0 && (now.Item2 != last.Item2 || now.Item3 != last.Item3);
            last = now;
            if (!playing && reviewChanged) ShowDecisions(decisionFeedback); else Refresh();
        };
        timer.Start();
        ShowDecisions();
    }
}
