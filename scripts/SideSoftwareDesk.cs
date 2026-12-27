using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    private enum SideKind { Original, Sequel, Update }
    private sealed class SideJob
    {
        public SideKind Kind { get; set; }
        public int Size { get; set; }
        public string Name { get; set; }
        public string Origin { get; set; }
        public int Genre { get; set; }
        public bool Paid { get; set; } // V1 work orders stored only the buyout choice.
        public SoftwareMode? Mode { get; set; }
        public int? MaterialsPaid { get; set; }
        public bool Paused { get; set; }
        public double Done { get; set; }
        public double SkillWork { get; set; }
        public Dictionary<int, int> Allocation { get; set; } = new();
        public SoftwareProject ProductPlan { get; set; }
        public double? PersonDays { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public double Target => PersonDays ?? Targets[(int)Kind, Size];
    }
    private sealed class SideOffice
    {
        public List<SideJob> Jobs { get; set; } = new();
        public List<SoftwareProject> Shelf { get; set; } = new();
    }
    private static int SideMaterials(SideKind kind, int size) => kind switch { SideKind.Update => 0, SideKind.Sequel => 1350 * (1 + size), _ => 2025 * (1 + size) };
    private static readonly int[,] Targets = { { 11, 19, 33 }, { 13, 22, 37 }, { 7, 11, 16 } };
    private SideOffice _side = new();
    private static bool SameTitle(string a, string b) => string.Equals(a, b?.Trim(), StringComparison.OrdinalIgnoreCase);
    private bool SideSoftwareNameReserved(string name) => _side.Jobs.Any(j => j.Kind != SideKind.Update && SameTitle(j.Name, name)) || _side.Shelf.Any(p => SameTitle(p.Name, name));
    private bool SidePatchReserved(SoftwareRelease r) => _side.Jobs.Any(j => j.Kind == SideKind.Update && SameTitle(j.Origin, r.Plan.Name));
    // Work orders store the founder in allocation slot 0; the payroll roster uses employee ID 1.
    private static int SidePersonId(Employee employee) => employee.IsFounder ? 0 : employee.Id;
    private int SideOrderHours(int person, SideJob except = null) => _side.Jobs.Where(j => !j.Paused && j != except).Sum(j => j.Allocation.GetValueOrDefault(person)) + FixF10PortHours(person);
    private int SideReserved(int person, SideJob except = null) => LeadershipReservedHours(person) + SideOrderHours(person, except);
    private double SideOrderShare(int person) => SideOrderHours(person) / 100d;
    private static SideOffice ReadSide(string json)
    {
        if (string.IsNullOrEmpty(json)) return new();
        var office = JsonSerializer.Deserialize<SideOffice>(json);
        if (office?.Jobs == null || office.Shelf == null || office.Jobs.Count > 6 || office.Jobs.Any(j =>
            j == null || !Enum.IsDefined(j.Kind) || j.Size is < 0 or > 2 || string.IsNullOrWhiteSpace(j.Name) ||
            j.Genre is < 0 or >= SoftwareProductLine.CategoryCount || (j.Mode.HasValue && !Enum.IsDefined(j.Mode.Value)) || j.MaterialsPaid < 0 || j.Done < 0 || j.Done > j.Target || j.SkillWork < 0 || j.Allocation == null ||
            j.Allocation.Any(a => a.Key < 0 || a.Value is < 0 or > 100 || a.Value % 25 != 0))) throw new JsonException("Invalid parallel jobs");
        if (office.Jobs.Where(j => !j.Paused).SelectMany(j => j.Allocation).GroupBy(a => a.Key).Any(g => g.Sum(a => a.Value) > 100)) throw new JsonException("Overallocated work");
        foreach (var job in office.Jobs.Where(job => job.ProductPlan != null))
        {
            if (job.PersonDays is not > 0 || !double.IsFinite(job.PersonDays.Value) ||
                job.ProductPlan.LaunchDay != 0 || job.ProductPlan.ProductLine == null) throw new JsonException("Invalid software work order plan");
            ValidateSoftware(JsonSerializer.Serialize(new SoftwareState { Current = job.ProductPlan }));
        }
        foreach (var p in office.Shelf)
        {
            if (p == null || p.Progress != 100 || p.LaunchDay != 0) throw new JsonException("Invalid staged software");
            ValidateSoftware(JsonSerializer.Serialize(new SoftwareState { Current = p }));
        }
        return office;
    }

    private void StageBusinessSoftware(SoftwareProject plan)
    {
        if (plan != _software.Current || plan.Progress != 100 || plan.LaunchDay != 0 ||
            plan.F09CustomOrder?.Status == SoftwareCustomStatus.InProgress) return;
        _side.Shelf.Add(plan);
        _software.Current = null;
        ShowSideSoftwareDesk();
    }
    private void SideAdvanceDay()
    {
        // Even when a person moves to an active game team, payroll belongs to the base game.
        if (_side.Jobs.Count == 0) return;
        var staff = _empMgr.Employees.Where(SoftwareStaffAvailable).ToDictionary(SidePersonId, e => {
            int booked = SideOrderHours(SidePersonId(e));
            double bookedDelivery = LeadershipDeliveryShare(e) * LeadershipParallelFraction(e);
            return (Skill: 10d * e.GetSkillLevel(SkillType.Program), DeliveryPerHour: booked > 0 ? bookedDelivery / booked : 0);
        });
        foreach (var job in _side.Jobs.ToArray())
        {
            if (job.Paused) continue;
            if (HasIndustryCampaign && job.Kind != SideKind.Update && job.ProductPlan == null && !FixF10RestoreTeamRoute(job)) continue;
            foreach (var (id, share) in job.Allocation)
            {
                if (!staff.TryGetValue(id, out var employee)) continue;
                double skill = employee.Skill;
                double work = Math.Min(job.Target - job.Done, (.65 + skill / 125) * share * employee.DeliveryPerHour);
                job.Done += work;
                job.SkillWork += work * skill;
            }
            if (job.Done < job.Target) continue;
            if (job.Kind == SideKind.Update)
            {
                var release = _software.Library.Find(r => SameTitle(r.Plan.Name, job.Origin));
                if (release != null && release.MaintenanceDue == 0 && CanScheduleTechSoftwareUpdate(release, SoftwareUpdate.Content))
                {
                    release.Maintenance = SoftwareUpdate.Content;
                    SoftwareFinishUpdate(release);
                }
            }
            else
            {
                int rating = Math.Clamp((int)Math.Round(32 + .46 * job.SkillWork / job.Target + 7 * job.Size), 28, 94);
                var product = job.ProductPlan ?? new SoftwareProject { DesktopId = IndustryReplay.Id("software").ToString("N"), Name = job.Name, Genre = job.Genre, Year = SoftwareYear, Scope = job.Size,
                    Progress = 100, MaterialsPaid = job.MaterialsPaid ?? SideMaterials(job.Kind, job.Size), Defects = Math.Max(1, 9 - rating / 12), Metrics = Enumerable.Repeat((double)rating, 4).ToArray(),
                    Mode = job.Mode ?? (job.Paid ? SoftwareMode.Buyout : SoftwareMode.Free), Overseas = job.Paid };
                product.Progress = 100;
                product.Defects = Math.Max(1, 9 - rating / 12);
                product.Metrics = Enumerable.Repeat((double)rating, 4).ToArray();
                _side.Shelf.Add(product);
            }
            _side.Jobs.Remove(job);
            ShowToast(BusinessText("团队已交付", "Team delivery"), job.Name, DeskTeal);
        }
    }
    private void ShowSideSoftwareDesk()
    {
        if (!EnterStudioPack("software")) return;
        var page = BusinessPage("并行软件项目", "Team software projects");
        RegisterSoftwarePageGuide(page, "side_projects");
        BusinessButton(page, "新建团队工单", "New team work order", ShowSideOrder);
        foreach (var project in _side.Shelf)
            BusinessButton(page, $"待发行 · {project.Name}", Loc.InlineFormat($"Release shelf · {project.Name}"), () => ShowSoftwareLaunch(project));
        foreach (var j in _side.Jobs)
        {
            var button = BusinessButton(page, j.Name, () => ShowSideJob(j));
            void Status() => button.Text = $"{j.Name}   ·   {(int)(100 * j.Done / j.Target)}%   ·   " + (j.Paused ? BusinessText("暂停中", "Paused") : BusinessText("分配工时", "Assign hours"));
            Status(); BusinessDaily(Status);
        }
        if (_side.Shelf.Count + _side.Jobs.Count == 0) BusinessLabel(page, "这里可以同时安排最多六个原创软件、续作或免费更新项目。", "Schedule up to six original software titles, sequels or free updates here.");
        int count = _side.Shelf.Count + _side.Jobs.Count;
        int active = _side.Jobs.Count;
        BusinessDaily(() => { if (count != _side.Shelf.Count + _side.Jobs.Count || active != _side.Jobs.Count) ShowSideSoftwareDesk(); });
    }
    private void ShowSideOrder() => ShowSideOrder(null);
    private void ShowSideOrder(SoftwareRelease predecessor)
    {
        var page = BusinessPage("团队工单", "Team work order");
        RegisterSoftwarePageGuide(page, "work_order");
        var name = new LineEdit { MaxLength = SoftwareProject.MaxTitleLength, PlaceholderText = BusinessText("软件名称", "Product name") };
        page.AddChild(name);
        var kind = VoiceOption(page, new[] { BusinessText("原创软件", "Original software"), BusinessText("续作", "Sequel"), BusinessText("免费更新", "Free update") });
        var source = VoiceOption(page, _software.Library.Select(r => r.Plan.Name));
        if (predecessor != null && _software.Library.Contains(predecessor))
        {
            kind.Select((int)SideKind.Sequel); source.Select(_software.Library.IndexOf(predecessor));
            name.Text = SoftwareProject.SequelTitle(predecessor.Plan.Name);
        }
        var genre = VoiceOption(page, HasIndustryCampaign
            ? Enum.GetValues<SoftwareCategory>().Select(category => Loc.Tr(SoftwareProductLine.CategoryKey(category)))
            : SoftwareGenres.Select(SoftwareName));
        var size = VoiceOption(page, new[] { BusinessText("精简", "Lean"), BusinessText("标准", "Standard"), BusinessText("精品", "Premium") });
        var modes = Enum.GetValues<SoftwareMode>().Where(EraSoftwareMode).ToArray();
        var model = VoiceOption(page, modes.Select(m => SoftwareName(SoftwareModes[(int)m])));
        var status = BusinessLabel(page, "", "");
        int Cost() => SideMaterials((SideKind)kind.Selected, size.Selected);
        SoftwareProject Draft() => DraftSoftwareTeamOrder(name.Text.Trim(), genre.Selected, size.Selected, modes[model.Selected],
            (SideKind)kind.Selected == SideKind.Sequel && source.Selected >= 0 ? _software.Library[source.Selected] : null);
        var submit = BusinessButton(page, "安排工单", "Schedule work order", () => {
            if (!CanSubmit()) return;
            var origin = source.Selected >= 0 ? _software.Library[source.Selected] : null;
            SideKind k = (SideKind)kind.Selected;
            if (k != SideKind.Update)
            {
                var draft = Draft();
                if (HasIndustryCampaign) { U04TeamRoutes(draft, k == SideKind.Sequel ? origin : null); return; }
                var scheduled = StartF10SoftwareTeamOrder(draft, k == SideKind.Sequel ? origin : null, FixF10DefaultTeamRoutes(draft));
                if (scheduled != null) ShowSideJob(scheduled);
                return;
            }
            int materials = Cost();
            if (materials > 0 && !_res.SpendMoney(materials, "software_production", name.Text.Trim())) return;
            var job = new SideJob { Kind = k, Size = size.Selected, MaterialsPaid = materials, Name = k == SideKind.Update ? origin.Plan.Name : name.Text.Trim(),
                Origin = k == SideKind.Original ? null : origin.Plan.Name, Genre = k == SideKind.Original ? genre.Selected : origin.Plan.Genre, Mode = modes[model.Selected], Paid = modes[model.Selected] == SoftwareMode.Buyout };
            int free = 100 - SideReserved(0);
            if (free > 0 && _empMgr.Employees.Any(e => e.IsFounder)) job.Allocation[0] = free;
            _side.Jobs.Add(job);
            ShowSideJob(job);
        });
        bool CanSubmit()
        {
            var k = (SideKind)kind.Selected;
            if (_side.Jobs.Count >= 6 || _res.Money < Cost() || k != SideKind.Original && source.Selected < 0) return false;
            if (k == SideKind.Update) { var r = _software.Library[source.Selected]; return !IndustryServiceLifeSoftwareEnded(r.Plan.DesktopId) && r.ProductLine?.Retired != true && !SoftwareUpdateReserved(r) && CanScheduleTechSoftwareUpdate(r, SoftwareUpdate.Content); }
            var draft = Draft();
            if (HasIndustryCampaign) return SoftwareProject.ValidTitle(draft.Name);
            return PreviewSoftwareTeamOrder(draft, k == SideKind.Sequel ? _software.Library[source.Selected] : null,
                FixF10DefaultTeamRoutes(draft)).BlockReason == null;
        }
        void Refresh()
        {
            var k = (SideKind)kind.Selected;
            source.Visible = k != SideKind.Original; genre.Visible = k == SideKind.Original;
            name.Visible = model.Visible = k != SideKind.Update;
            status.Text = BusinessText($"预付物料 ¥{Cost():N0}   ·   工作量 {Targets[(int)k, size.Selected]} 人日", Loc.InlineFormat($"Materials ¥{Cost():N0}   ·   {Targets[(int)k, size.Selected]} person-days"));
            if (k != SideKind.Original && source.Selected < 0) status.Text += "\n" + BusinessText("先发行一款软件才能为它安排续作或更新。", "Release a title before scheduling its sequel or update.");
            if (k != SideKind.Update && (k != SideKind.Sequel || source.Selected >= 0))
            {
                var draft = Draft();
                var quote = PreviewSoftwareTeamOrder(draft, k == SideKind.Sequel ? _software.Library[source.Selected] : null,
                    FixF10DefaultTeamRoutes(draft));
                if (quote.BlockReason != null) status.Text += "\n" + quote.BlockReason;
                else status.Text = BusinessText($"预付物料 ¥{quote.Materials:N0}   ·   工作量 {quote.PersonDays:F1} 人日",
                    Loc.InlineFormat($"Materials ¥{quote.Materials:N0}   ·   {quote.PersonDays:F1} person-days"));
                if (quote.B05TechnologyCost > 0) status.Text += " · " + Loc.TrF("r2.b05.technology_cost", quote.B05TechnologyCost);
            }
            submit.Disabled = !CanSubmit();
        }
        foreach (var option in new[] { kind, source, genre, size, model }) option.ItemSelected += _ => Refresh();
        name.TextChanged += _ => Refresh(); BusinessDaily(Refresh); Refresh();
    }
    private void ShowSideJob(SideJob job)
    {
        if (!EnterStudioPack("software")) return;
        if (!_side.Jobs.Contains(job)) { ShowSideSoftwareDesk(); return; }
        var page = BusinessPage(job.Name, job.Name);
        RegisterSoftwarePageGuide(page, "order_progress");
        var status = BusinessLabel(page, "", "");
        void Status() => status.Text = BusinessText($"工作量 {job.Done:F1} / {job.Target} 人日", Loc.InlineFormat($"Work {job.Done:F1} / {job.Target} person-days"));
        Status();
        U04PortProgress(page, job.ProductPlan);
        var allocationChoices = new List<(int PersonId, OptionButton Picker)>();
        (int Id, string Name)[] shownStaff = Array.Empty<(int, string)>();
        void RefreshAllocation(int personId, OptionButton picker)
        {
            int free = job.Paused ? 100 : 100 - SideReserved(personId, job);
            for (int i = 1; i < picker.ItemCount; i++)
            {
                bool disabled = i * 25 > free;
                if (picker.IsItemDisabled(i) != disabled) picker.SetItemDisabled(i, disabled);
            }
        }
        BusinessButton(page, job.Paused ? "恢复开发" : "暂停并释放工时", job.Paused ? "Resume development" : "Pause and free allocations", () => {
            if (job.Paused && (job.Allocation.Any(a => SideReserved(a.Key, job) + a.Value > 100) ||
                job.ProductPlan?.ProductLine?.IndependentPorts.Any(port => port.Workers.Any(id => SideReserved(id, job) > 0)) == true)) { status.Text = BusinessText("工时已改派，请先降低占用。", "Hours have been reassigned. Reduce the allocations first."); return; }
            job.Paused = !job.Paused; ShowSideJob(job);
        });
        var staffRows = WorkspaceUi.Stack();
        page.AddChild(staffRows);
        void RefreshStaff()
        {
            var staff = _empMgr.Employees.OrderByDescending(e => e.IsFounder)
                .Select(e => (Id: SidePersonId(e), Name: e.IsFounder ? BusinessText("创始人", "Founder") : e.DisplayName)).ToArray();
            if (staff.SequenceEqual(shownStaff)) return;
            shownStaff = staff;
            WorkspaceUi.Clear(staffRows);
            allocationChoices.Clear();
            foreach (var (id, name) in staff)
            {
                BusinessLabel(staffRows, name);
                var choice = VoiceOption(staffRows, new[] { "0%", "25%", "50%", "75%", "100%" }, job.Allocation.GetValueOrDefault(id) / 25);
                allocationChoices.Add((id, choice));
                RefreshAllocation(id, choice);
                choice.ItemSelected += n =>
                {
                    if (!_side.Jobs.Contains(job) || !_empMgr.Employees.Any(e => SidePersonId(e) == id)) return;
                    int amount = (int)n * 25;
                    if (job.Paused || SideReserved(id, job) + amount <= 100) job.Allocation[id] = amount;
                    else choice.Select(job.Allocation.GetValueOrDefault(id) / 25);
                    RefreshAllocation(id, choice);
                };
            }
        }
        RefreshStaff();
        BusinessDaily(() =>
        {
            if (!_side.Jobs.Contains(job)) { ShowSideSoftwareDesk(); return; }
            Status();
            RefreshStaff();
            foreach (var (personId, picker) in allocationChoices) RefreshAllocation(personId, picker);
        });
        var staffWatch = new Timer { WaitTime = .35, Autostart = true };
        page.AddChild(staffWatch);
        var panel = _businessPanel;
        staffWatch.Timeout += () => { if (IsTopManagementPanel(panel)) RefreshStaff(); };
        BusinessButton(page, "取消工单（不退物料费）", "Cancel order (materials are non-refundable)", () => { _side.Jobs.Remove(job); ShowSideSoftwareDesk(); });
        BusinessButton(page, "返回并行项目", "Back to team projects", ShowSideSoftwareDesk);
    }
}
