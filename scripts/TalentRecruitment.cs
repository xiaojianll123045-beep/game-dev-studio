using Godot;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    internal static string TalentT(string zh, string en) => Loc.CurrentLang == 0 ? zh : en;

    internal static string TalentRosterName(Employee employee)
    {
        string rank = Employee.TalentRankCode(employee.TalentRank);
        string name = Loc.DisplayName(employee.Name);
        return (employee.IsZeroTalent ? "✦ " : "") + (rank.Length > 0 ? $"[{rank}] {name}" : name);
    }

    private string SaveTalentDraft() => "{\"luck\":" + _empMgr.TalentLuck + ",\"candidates\":[" +
        string.Join(",", _empMgr.PendingTalent.Select(SerializeEmp)) + "]}";

    private static (int luck, Employee[] candidates) ReadTalentDraft(System.Text.Json.JsonElement root)
    {
        if (!root.TryGetProperty("talentDraft", out var draft)) return (0, System.Array.Empty<Employee>());
        int luck = draft.GetProperty("luck").GetInt32();
        var rows = draft.GetProperty("candidates");
        if (luck is < 0 or > EmployeeManager.MaxTalentLuck || rows.GetArrayLength() > 10) throw new System.Text.Json.JsonException("Invalid talent draft");
        var candidates = rows.EnumerateArray().Select(DeserializeEmp).ToArray();
        if (candidates.Any(e => e.TalentRank is < 1 or > 4 || string.IsNullOrWhiteSpace(e.Name)))
            throw new System.Text.Json.JsonException("Invalid talent candidate");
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
        Line(page, TalentT("单抽或十连后，逐人选择签约或放弃。抽取费用由公司支付，签约后按月发薪。",
            "Draw one or ten candidates, then sign or pass on each. Company cash pays the draw fee. Salaries start on signing."), 14, DeskMuted);
        var odds = Line(page, "", 15, DeskInk);
        decimal ssrStep = EmployeeManager.TalentRankPercent(3, 1) - EmployeeManager.TalentRankPercent(3, 0);
        decimal urStep = EmployeeManager.TalentRankPercent(4, 1) - EmployeeManager.TalentRankPercent(4, 0);
        Line(page, TalentT($"每放弃一人，SSR 增加 {ssrStep:0.#####} 个百分点，UR 增加 {urStep:0.#####} 个百分点。最多积累 {EmployeeManager.MaxTalentLuck} 次，签约一人后归零。",
             $"Each pass adds {ssrStep:0.#####} percentage points to SSR and {urStep:0.#####} to UR, up to {EmployeeManager.MaxTalentLuck} passes. Signing a candidate resets luck."), 14, DeskMuted);
        Line(page, TalentT("零号每抽独立出现", "Zero has an independent chance on every draw") + $"  {100m / EmployeeManager.ZeroTalentDenominator:0.###}%  (1/{EmployeeManager.ZeroTalentDenominator:N0})", 14, DeskTeal);
        Line(page, TalentT("月薪", "Monthly salary") + "   ¥10,000 – ¥25,000", 14, DeskMuted);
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
        var draw = ActionButton(actionRow, "DrawTalent", TalentT($"单抽  ·  ¥{price:N0}", $"Draw one  ·  ¥{price:N0}"), DeskTeal, 150);
        var ten = ActionButton(actionRow, "DrawTenTalent", TalentT($"十连抽  ·  ¥{10 * price:N0}", $"Draw ten  ·  ¥{10 * price:N0}"), new Color("805829"), 160);
        var notice = Line(page, "", 14, DeskMuted);
        var parent = new VBoxContainer { Name = "TalentReveal", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        page.AddChild(parent);
        bool playing = false;
        bool Alive() => GodotObject.IsInstanceValid(panel) && !panel.IsQueuedForDeletion() && panel.IsInsideTree();
        bool Active() => Alive() && IsTopManagementPanel(panel);
        void ClearReveal()
        {
            foreach (var child in parent.GetChildren()) { parent.RemoveChild(child); child.QueueFree(); }
        }
        void Refresh(string message = "")
        {
            int free = _roomMgr.TotalCapacity - _empMgr.Employees.Count;
            int luck = _empMgr.TalentLuck;
            balance.Text = TalentT($"公司资金  ¥{_res.Money:N0}     空工位  {free}/{_roomMgr.TotalCapacity}",
                $"Studio funds  ¥{_res.Money:N0}     Open seats  {free}/{_roomMgr.TotalCapacity}");
            odds.Text = TalentT($"下次抽取 · 运气 {luck}/{EmployeeManager.MaxTalentLuck}", $"Next draw · Luck {luck}/{EmployeeManager.MaxTalentLuck}") + "\n" + string.Join("    ",
                Enumerable.Range(1,4).Select(i => $"{Employee.TalentRankCode(i)}  {EmployeeManager.TalentRankPercent(i,luck):0.#####}%"));
            draw.Disabled = playing || _empMgr.TalentAvailability(1) != EmployeeManager.DrawStatus.Ready;
            ten.Disabled = playing || _empMgr.TalentAvailability(10) != EmployeeManager.DrawStatus.Ready;
            if (message.Length > 0) notice.Text = message;
            else if (playing) notice.Text = TalentT("正在揭晓候选人。关闭后可回来处理。", "Revealing candidates. You can return to review them.");
            else if (_empMgr.PendingTalent.Count > 0) notice.Text = TalentT($"待决定 {_empMgr.PendingTalent.Count} 人", $"Pending decisions: {_empMgr.PendingTalent.Count}");
            else if (free <= 0) notice.Text = TalentT("请先扩建办公室或腾出一个工位。", "Expand your office or free up a seat to draw.");
            else if (_res.Money < price) notice.Text = TalentT("公司资金不足。", "Insufficient company funds.");
            else notice.Text = "";
            notice.Visible = notice.Text.Length > 0;
        }
        void ShowDecisions(string feedback = "")
        {
            ClearReveal();
            foreach (var employee in _empMgr.PendingTalent.ToArray())
            {
                var card = new PanelContainer { Name = "Candidate_" + employee.Id, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                card.AddThemeStyleboxOverride("panel", BusinessSurface(DeskInk, 12, 9));
                parent.AddChild(card);
                var body = new VBoxContainer(); card.AddChild(body);
                Line(body, TalentRosterName(employee), 18, employee.IsZeroTalent ? DeskGold : DeskPaper);
                Line(body, TalentT($"月薪 ¥{employee.Salary:N0}", $"Monthly salary ¥{employee.Salary:N0}") + "    " + GetEmployeeTraitName(employee) + "    " +
                    string.Join("   ", employee.Skills.OrderByDescending(kv => kv.Value.Level).Where(kv => kv.Value.Level > 0).Select(kv => $"{kv.Key.Name()} Lv{kv.Value.Level}")), 14, DeskMint);
                var buttons = new HFlowContainer(); body.AddChild(buttons);
                var sign = ActionButton(buttons, "SignCandidate", TalentT("签约入职", "Sign candidate"), DeskTeal, 126);
                sign.Disabled = _empMgr.Employees.Count >= _roomMgr.TotalCapacity;
                sign.Pressed += () => {
                    if (!Active() || playing) return;
                    var status = _empMgr.SignCandidate(employee);
                    if (!Alive()) return;
                    if (status == EmployeeManager.DrawStatus.Ready)
                    {
                        RefreshRosterWindows();
                        ShowDecisions(TalentT($"已签约 {Loc.DisplayName(employee.Name)} · 运气归零", $"Signed {Loc.DisplayName(employee.Name)} · luck reset"));
                    }
                    else ShowDecisions(status == EmployeeManager.DrawStatus.Full ? TalentT("工位已满。", "All seats are occupied.") : TalentT("签约未完成。", "Signing did not complete."));
                };
                var pass = ActionButton(buttons, "PassCandidate", TalentT("放弃候选人", "Pass candidate"), DeskSlate, 122);
                pass.Pressed += () => {
                    if (Active() && !playing && _empMgr.PassCandidate(employee)) ShowDecisions(TalentT($"已放弃 {Loc.DisplayName(employee.Name)} · 运气 {_empMgr.TalentLuck}/{EmployeeManager.MaxTalentLuck}", $"Passed on {Loc.DisplayName(employee.Name)} · luck {_empMgr.TalentLuck}/{EmployeeManager.MaxTalentLuck}"));
                };
            }
            Refresh(feedback);
        }
        void StartDraw(int count)
        {
            if (playing || !Active() || _empMgr.TalentAvailability(count) != EmployeeManager.DrawStatus.Ready) return;
            playing = true;
            var state = _empMgr.DrawCandidates(count, out var candidates);
            if (!Alive()) return;
            if (state != EmployeeManager.DrawStatus.Ready) { playing = false; Refresh(); return; }
            ClearReveal(); Refresh();
            void Finish() { if (!Alive() || !playing) return; playing = false; ShowDecisions(); }
            if (count == 1) TalentReel.Play(parent, candidates[0], Finish);
            else TalentBatchReel.Play(parent, candidates, Finish);
        }
        draw.Pressed += () => StartDraw(1);
        ten.Pressed += () => StartDraw(10);
        var last = (_res.Money, _empMgr.Employees.Count, _roomMgr.TotalCapacity);
        var timer = new Timer { WaitTime = 0.25 };
        panel.AddChild(timer);
        timer.Timeout += () => {
            var now = (_res.Money, _empMgr.Employees.Count, _roomMgr.TotalCapacity);
            if (now == last || !Active()) return;
            bool seatsChanged = now.Item2 != last.Item2 || now.Item3 != last.Item3;
            last = now;
            if (!playing && seatsChanged && _empMgr.PendingTalent.Count > 0) ShowDecisions(); else Refresh();
        };
        timer.Start();
        ShowDecisions();
    }
}
